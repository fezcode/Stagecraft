using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;
using Stagecraft.Runner.Safety;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Xunit;

namespace Stagecraft.Runner.Tests;

/// <summary>Orchestrator and scheduler regressions from the phase 1 recovery audit.</summary>
public class OrchestratorAuditTests
{
    static Plan PlanOf(string script)
    {
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = script });
        var check = StageChecker.Check(StageParser.Parse(script, "demo.stage"), fs);
        Assert.False(check.HasErrors, string.Join("\n", check.Diagnostics.Select(d => d.Format())));
        return Planner.Build(check);
    }

    sealed record Rig(RunOrchestrator Orchestrator, FakeClock Clock, FakeInputDriver Input, FakeTargetResolver Resolver,
        FakeWindowController Window, FakeConditionProbe Probe);

    static Rig Create(ICaptureSource? capture = null)
    {
        var clock = new FakeClock();
        var input = new FakeInputDriver(clock);
        var resolver = new FakeTargetResolver();
        var window = new FakeWindowController();
        var probe = new FakeConditionProbe();
        return new Rig(new RunOrchestrator(clock, input, resolver, window, probe, new FakeShellRunner(), capture), clock, input, resolver, window, probe);
    }

    static readonly RunOptions NoFiles = new() { WriteTakeFiles = false, LeadInSeconds = 0 };

    static Task<RunResult> Run(Rig rig, string script, RunOptions? options = null, CancellationToken ct = default) =>
        rig.Orchestrator.RunAsync(PlanOf(script), script, options ?? NoFiles, ct).WaitAsync(TimeSpan.FromSeconds(10));

    [Fact]
    public async Task Resolver_errors_carry_the_statement_source_span()
    {
        var rig = Create();
        rig.Resolver.RegisterDynamic("ui:\"Missing\"", () => throw new RunnerException("STG2101", "ui:\"Missing\" not found"));

        var result = await Run(rig, "target \"app\" { attach }\nscene \"s\" {\n  wait 0.1s\n  click ui:\"Missing\"\n}\n");

        Assert.Equal("STG2101", result.FailureCode);
        Assert.Equal(4, result.FailureSpan?.Start.Line);
        Assert.Equal(3, result.FailureSpan?.Start.Column);
        Assert.Equal("4:3", Assert.Single(result.Events.OfType<ErrorEvent>()).Src);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_recorded_window_is_brought_to_the_front_before_t0_as_a_best_effort(bool refused)
    {
        var rig = Create();
        rig.Window.RefuseFocus = refused;

        var result = await Run(rig, "target \"app\" { attach }\ncapture window \"app\"\nscene \"s\" {\n  wait 0.1s\n}\n");

        Assert.Equal(TakeStatus.Complete, result.Status); // a refusal is logged, not fatal: presses check again
        Assert.Contains("focus:app", rig.Window.Operations);
    }

    [Fact]
    public async Task Wait_until_timeout_has_its_own_code_not_the_ambiguity_code()
    {
        var rig = Create();
        rig.Probe.Predicate = (_, _) => false;

        var result = await Run(rig, "target \"app\" { attach }\nscene \"s\" {\n  wait until ui:\"Done\" visible timeout 0.3s\n}\n");

        Assert.Equal(TakeStatus.Failed, result.Status);
        Assert.Equal("STG2108", result.FailureCode);
    }

    [Fact]
    public async Task Idle_without_capture_warns_that_it_falls_back_to_a_plain_wait()
    {
        var rig = Create();

        var result = await Run(rig, "target \"app\" { attach }\nscene \"s\" {\n  wait until idle 0.5s\n}\n");

        Assert.Equal(TakeStatus.Complete, result.Status);
        Assert.Contains(result.Events.OfType<WarningEvent>(), w => w.Code == "STG2107");
    }

    sealed class RepaintingCapture : ICaptureSource
    {
        public PixelRect CaptureBounds => new(0, 0, 800, 600);
        public long? LastContentChangeQpc => 1_000_000_000 + 2_000_000; // 0.2 s after t0 (FakeClock: 10 MHz)
        public Task<CapturedFrame> StartAndWaitFirstFrameAsync(CancellationToken ct = default) => Task.FromResult(new CapturedFrame(1_000_000_000, 800, 600));
        public Task StopAsync(CancellationToken ct = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Idle_sees_the_capture_time_since_the_last_content_change()
    {
        var rig = Create(new RepaintingCapture());
        double? seen = null;
        rig.Probe.Predicate = (_, ctx) => { seen = ctx.SecondsSinceContentChange?.Invoke(); return true; };

        var result = await Run(rig, "target \"app\" { attach }\nscene \"s\" {\n  wait 1s\n  wait until idle 0.5s\n}\n");

        Assert.Equal(TakeStatus.Complete, result.Status);
        Assert.Equal(0.8, seen!.Value, 3);
        Assert.DoesNotContain(result.Events.OfType<WarningEvent>(), w => w.Code == "STG2107");
    }

    [Fact]
    public async Task An_unknown_from_checkpoint_is_an_error_not_a_silent_skip()
    {
        var rig = Create();

        var result = await Run(rig, "target \"app\" { attach }\nscene \"s\" {\n  checkpoint \"a\"\n  click (1, 1)\n}\n",
            NoFiles with { FromCheckpoint = "nope" });

        Assert.Equal(TakeStatus.Failed, result.Status);
        Assert.Equal("STG2201", result.FailureCode);
        Assert.Contains("\"a\"", result.FailureMessage);
        Assert.Empty(rig.Input.Events);
    }

    [Fact]
    public void Checkpoint_names_are_listed_from_the_plan()
    {
        var plan = PlanOf("scene \"s\" {\n  checkpoint \"a\"\n  together {\n    sequence { checkpoint \"b\" }\n  }\n}\n");

        Assert.Equal(["a", "b"], Scheduler.CheckpointNames(plan));
    }

    [Fact]
    public async Task Pins_before_the_checkpoint_do_not_wait_while_skipping()
    {
        var rig = Create();

        var result = await Run(rig, "target \"app\" { attach }\nscene \"s\" {\n  at 20s wait 1s\n  checkpoint \"c\"\n  wait 1s\n}\n",
            NoFiles with { FromCheckpoint = "c" });

        Assert.Equal(TakeStatus.Complete, result.Status);
        Assert.True(result.Manifest.Duration < 2, $"took {result.Manifest.Duration}s");
    }

    [Fact]
    public async Task A_panic_logs_key_up_and_pointer_up_for_the_inputs_it_released()
    {
        var rig = Create();
        SafetyMonitor? monitor = null;
        rig.Input.OnInjected = e =>
        {
            if (e.Kind == InjectedInputKind.KeyDown && e.Key == "shift") monitor!.TriggerPanic();
        };
        var options = NoFiles with { AttachSafety = m => { monitor = m; return new Noop(); } };

        var result = await Run(rig, "target \"app\" { attach }\nscene \"s\" {\n  press (5, 5)\n  hold-key shift for 5s\n}\n", options);

        Assert.Equal(TakeStatus.Aborted, result.Status);
        Assert.Contains("panic", result.FailureMessage);
        Assert.Contains(result.Events.OfType<KeyUpEvent>(), k => k.Key == "shift");
        Assert.Contains(result.Events.OfType<PointerUpEvent>(), p => p.Button == "left");
    }

    [Fact]
    public async Task A_cancelled_run_reports_why_instead_of_a_task_was_canceled()
    {
        var rig = Create();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var result = await Run(rig, "target \"app\" { attach }\nscene \"s\" { wait 5s }\n", NoFiles, cts.Token);

        Assert.Equal(TakeStatus.Aborted, result.Status);
        Assert.DoesNotContain("was canceled", result.FailureMessage);
        Assert.Contains("cancelled", result.FailureMessage);
    }

    [Fact]
    public async Task An_abort_request_names_its_reason()
    {
        var rig = Create();
        SafetyMonitor? monitor = null;
        rig.Input.OnInjected = _ => monitor!.Abort(AbortReason.UserCancelled, "aborted from the Studio");
        var options = NoFiles with { AttachSafety = m => { monitor = m; return new Noop(); } };

        var result = await Run(rig, "target \"app\" { attach }\nscene \"s\" {\n  click (5, 5)\n  wait 5s\n}\n", options);

        Assert.Equal(TakeStatus.Aborted, result.Status);
        Assert.Equal("aborted from the Studio", result.FailureMessage);
        Assert.Equal(AbortReason.UserCancelled, monitor!.AbortReason);
    }

    [Fact]
    public async Task Resolved_records_use_the_documented_element_fields()
    {
        var rig = Create();
        rig.Resolver.Register("ui:\"Go\"", new PixelPoint(50, 60), element: new ElementMetadata("Go", "goBtn", "Button", "Btn", "42.7"));

        var result = await Run(rig, "target \"app\" { attach }\nscene \"s\" { click ui:\"Go\" }\n");

        var element = Assert.Single(result.ResolvedTargets).Element!;
        Assert.Equal(("Go", "goBtn", "Button", "Btn", "42.7"), (element.Name, element.AutomationId, element.ControlType, element.ClassName, element.RuntimeId));
        var json = Timeline.Serialization.TakeIo.SerializeResolved(result.ResolvedTargets);
        Assert.Contains("\"automationId\": \"goBtn\"", json);
        Assert.Contains("\"controlType\": \"Button\"", json);
        Assert.Contains("\"className\": \"Btn\"", json);
    }

    [Fact]
    public async Task Take_targets_record_title_class_rect_and_dpi()
    {
        var rig = Create();

        var result = await Run(rig, "target \"app\" { attach }\nscene \"s\" { wait 0.1s }\n");

        var target = Assert.Single(result.Manifest.Targets);
        Assert.Equal("app", target.Title);
        Assert.Equal("FakeWindow", target.Class);
        Assert.Equal([0, 0, 1600, 960], target.Rect);
        Assert.Equal(96, target.Dpi);
    }

    [Fact]
    public async Task Events_start_with_take_begin_even_when_the_run_fails_before_t0()
    {
        var rig = Create();
        rig.Probe.Predicate = (_, _) => false;

        var result = await Run(rig, "target \"app\" {\n attach\n ready when ui:\"Never\" visible timeout 0.2s\n}\nscene \"s\" { wait 1s }");

        Assert.IsType<TakeBeginEvent>(result.Events[0]);
        Assert.IsType<TakeEndEvent>(result.Events[^1]);
        Assert.All(result.Events, e => Assert.Equal(0, e.T));
    }

    [Fact]
    public async Task Events_before_t0_go_to_the_run_log_and_observer_but_not_the_timeline()
    {
        var clock = new FakeClock();
        var check = StageChecker.Check(StageParser.Parse("target \"a\" { attach }", "demo.stage"), new InMemoryFileSystem(new Dictionary<string, string>()));
        var written = new List<TakeEvent>();
        var observed = new List<TakeEvent>();
        using var ctx = new RunnerExecutionContext(check.Script, clock, new FakeInputDriver(clock), new FakeTargetResolver(),
            new FakeWindowController(), new FakeConditionProbe(), new FakeShellRunner(), onEventEmitted: written.Add)
        { OnEventObserved = observed.Add, DeferEventsUntilTimeline = true };

        ctx.Emit(new WarningEvent { T = 0, Code = "STG2106", Message = "early" });
        clock.Start();
        ctx.BeginTimeline(new TakeBeginEvent { T = 0, Canvas = [800, 600], Fps = 60 });
        ctx.Emit(new LogEvent { T = 0, Message = "after" });

        Assert.Equal(["take.begin", "log"], written.Select(e => e.EventType));
        Assert.Equal(["warning", "take.begin", "log"], observed.Select(e => e.EventType));
        Assert.Contains(ctx.RunLog, l => l.Contains("early", StringComparison.Ordinal) && l.Contains("pre-t0", StringComparison.Ordinal));
    }

    [Fact]
    public void Events_are_strictly_ordered_by_time()
    {
        var clock = new FakeClock();
        clock.Start();
        var check = StageChecker.Check(StageParser.Parse("target \"a\" { attach }", "demo.stage"), new InMemoryFileSystem(new Dictionary<string, string>()));
        var written = new List<TakeEvent>();
        using var ctx = new RunnerExecutionContext(check.Script, clock, new FakeInputDriver(clock), new FakeTargetResolver(),
            new FakeWindowController(), new FakeConditionProbe(), new FakeShellRunner(), onEventEmitted: written.Add);
        ctx.BeginTimeline(new TakeBeginEvent { T = 0, Canvas = [800, 600], Fps = 60 });

        ctx.Emit(new LogEvent { T = 1.0, Message = "a" });
        ctx.Emit(new LogEvent { T = 0.999, Message = "b (stamped earlier on another task)" });

        var times = written.Select(e => e.T).ToList();
        Assert.Equal(times.Order(), times);
        Assert.Equal(times, ctx.Events.Select(e => e.T));
    }

    sealed class PausingInput(FakeInputDriver inner, Func<SafetyMonitor> monitor, int pauseAtMove) : IInputDriver
    {
        int moves;
        public double DoubleClickIntervalSeconds => inner.DoubleClickIntervalSeconds;
        public PixelPoint GetCursorPosition() => inner.GetCursorPosition();
        public void MouseButton(MouseButton button, bool down, PixelPoint p) => inner.MouseButton(button, down, p);
        public void MouseWheel(int dx, int dy, PixelPoint p) => inner.MouseWheel(dx, dy, p);
        public void Key(string k, ushort vk, bool down) => inner.Key(k, vk, down);
        public void UnicodeChar(char ch, bool down) => inner.UnicodeChar(ch, down);

        public void MoveCursor(PixelPoint p)
        {
            inner.MoveCursor(p);
            if (++moves == pauseAtMove) monitor().ReportPhysicalKey("x");
        }
    }

    [Fact]
    public async Task Resuming_after_a_pause_mid_glide_continues_at_the_normal_pace()
    {
        var clock = new FakeClock();
        var fake = new FakeInputDriver(clock);
        SafetyMonitor? monitor = null;
        var input = new PausingInput(fake, () => monitor!, pauseAtMove: 20);
        var orchestrator = new RunOrchestrator(clock, input, new FakeTargetResolver(), new FakeWindowController(), new FakeConditionProbe(), new FakeShellRunner());
        var options = NoFiles with
        {
            AttachSafety = m =>
            {
                monitor = m;
                m.OnPausePrompt = async _ => { await clock.DelayAsync(2.0); return true; };
                return new Noop();
            },
        };
        const string script = "target \"app\" { attach }\nscene \"s\" {\n  move to (900, 500) 0.5s path straight\n}\n";

        var result = await orchestrator.RunAsync(PlanOf(script), script, options).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(TakeStatus.Complete, result.Status);
        var moves = fake.Events.Where(e => e.Kind == InjectedInputKind.Move).Select(e => e.Time).ToList();
        var after = moves.Skip(20).ToList();
        Assert.True(after.Count > 10);
        var gaps = after.Zip(after.Skip(1), (a, b) => b - a).ToList();
        Assert.All(gaps, g => Assert.True(g > 0.001, $"burst: two samples {g:0.0000}s apart"));
    }

    sealed class Noop : IDisposable
    {
        public void Dispose() { }
    }
}
