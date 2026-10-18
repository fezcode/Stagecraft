using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;
using Stagecraft.Runner.Resolution;
using Stagecraft.Runner.Safety;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Xunit;

namespace Stagecraft.Runner.Tests;

/// <summary>Regressions from the phase 1 recovery audit: safety, cleanup and pre-t0 timeouts.</summary>
public class RunSafetyRecoveryTests
{
    static Plan PlanOf(string script)
    {
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = script });
        var check = StageChecker.Check(StageParser.Parse(script, "demo.stage"), fs);
        Assert.False(check.HasErrors, string.Join("\n", check.Diagnostics.Select(d => d.Format())));
        return Planner.Build(check);
    }

    static (RunOrchestrator Orchestrator, FakeClock Clock, FakeInputDriver Input, FakeConditionProbe Probe) Orchestrator(ICaptureSource? capture = null)
    {
        var clock = new FakeClock();
        var input = new FakeInputDriver(clock);
        var probe = new FakeConditionProbe();
        var orchestrator = new RunOrchestrator(clock, input, new FakeTargetResolver(), new FakeWindowController(), probe, new FakeShellRunner(), capture);
        return (orchestrator, clock, input, probe);
    }

    static readonly RunOptions NoFiles = new() { WriteTakeFiles = false, LeadInSeconds = 0 };

    [Fact]
    public async Task Fake_clock_behaves_like_the_real_clock_before_start()
    {
        var clock = new FakeClock();
        await clock.DelayAsync(1.5);
        Assert.Equal(0, clock.Now);
        Assert.Equal(1.5, clock.Elapsed, 9);
        clock.Start();
        await clock.DelayAsync(0.25);
        Assert.Equal(0.25, clock.Now, 9);
        Assert.Equal(1.75, clock.Elapsed, 9);
    }

    [Fact]
    public void Real_clock_elapsed_runs_before_start()
    {
        var clock = new QpcTakeClock();
        Thread.Sleep(30);
        Assert.Equal(0, clock.Now);
        Assert.True(clock.Elapsed > 0.02);
    }

    [Fact]
    public async Task Ready_when_times_out_before_t0()
    {
        var (orchestrator, _, _, probe) = Orchestrator();
        probe.Predicate = (_, _) => false;
        var plan = PlanOf("target \"app\" {\n attach\n ready when ui:\"Never\" visible timeout 0.5s\n}\nscene \"s\" { wait 1s }");

        var result = await orchestrator.RunAsync(plan, "x", NoFiles).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(TakeStatus.Failed, result.Status);
        Assert.Contains("not ready within 0.5s", result.FailureMessage);
    }

    [Fact]
    public async Task Ready_when_resolves_inside_the_target_window()
    {
        var (orchestrator, _, _, probe) = Orchestrator();
        ResolveContext? seen = null;
        probe.Predicate = (_, ctx) => { seen = ctx; return true; };
        var plan = PlanOf("target \"app\" {\n attach\n ready when ui:\"Go\" visible\n}\nscene \"s\" { wait 1s }");

        await orchestrator.RunAsync(plan, "x", NoFiles);

        Assert.NotNull(seen);
        Assert.NotEqual(0, seen!.WindowHwnd);
        Assert.Equal("app", seen.TargetDeclaration?.Name);
    }

    [Fact]
    public void In_memory_uia_has_no_window_for_handle_zero_like_flaui()
    {
        var uia = new InMemoryUiaBackend();
        uia.SetWindowRoot(42, new UiaElementNode("root", null, "Window", null, new PixelRect(0, 0, 100, 100)));
        Assert.Null(uia.GetWindowRoot(0));
        Assert.NotNull(uia.GetWindowRoot(42));
    }

    [Fact]
    public async Task A_failing_together_child_cancels_its_siblings_and_releases_keys()
    {
        var (orchestrator, clock, input, _) = Orchestrator();
        var plan = PlanOf("target \"app\" { attach }\nscene \"s\" {\n together {\n  hold-key shift for 10s\n  sequence {\n   wait 0.2s\n   fail \"boom\"\n  }\n }\n}");

        var result = await orchestrator.RunAsync(plan, "x", NoFiles).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(TakeStatus.Failed, result.Status);
        Assert.True(clock.Now < 1.0, $"siblings ran on until {clock.Now:0.00}s");
        Assert.Contains(input.Events, e => e.Kind == InjectedInputKind.KeyUp && e.Key == "shift");
    }

    [Fact]
    public async Task A_failing_sequence_cancels_its_async_children()
    {
        var (orchestrator, clock, _, _) = Orchestrator();
        var plan = PlanOf("target \"app\" { attach }\nscene \"s\" {\n hold-key ctrl for 10s async\n wait 0.2s\n fail \"boom\"\n}");

        var result = await orchestrator.RunAsync(plan, "x", NoFiles).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(TakeStatus.Failed, result.Status);
        Assert.True(clock.Now < 1.0, $"async child ran on until {clock.Now:0.00}s");
    }

    [Fact]
    public async Task A_failing_tracker_stop_does_not_skip_cleanup()
    {
        var clock = new FakeClock();
        clock.Start();
        var check = StageChecker.Check(StageParser.Parse("target \"a\" { attach }", "demo.stage"), new InMemoryFileSystem(new Dictionary<string, string>()));
        using var ctx = new RunnerExecutionContext(check.Script, clock, new FakeInputDriver(clock), new FakeTargetResolver(),
            new FakeWindowController(), new FakeConditionProbe(), new FakeShellRunner());
        ctx.RegisterTracker(new CancellationTokenSource(), Task.FromException(new RunnerException("STG2101", "element vanished")), "take");

        await ctx.StopTrackersAsync();

        Assert.Contains(ctx.Events, e => e is WarningEvent w && w.Message.Contains("element vanished", StringComparison.Ordinal));
    }

    sealed class ThrowingStopCapture : ICaptureSource
    {
        public PixelRect CaptureBounds => new(0, 0, 800, 600);
        public Task<CapturedFrame> StartAndWaitFirstFrameAsync(CancellationToken ct = default) => Task.FromResult(new CapturedFrame(1_000_000_000, 800, 600));
        public Task StopAsync(CancellationToken ct = default) => throw new IOException("encoder died: pipe is being closed");
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task A_capture_failure_on_stop_fails_the_take_and_still_releases_inputs()
    {
        var (orchestrator, _, input, _) = Orchestrator(new ThrowingStopCapture());
        var plan = PlanOf("target \"app\" { attach }\nscene \"s\" {\n press (10, 10)\n wait 0.1s\n}");

        var result = await orchestrator.RunAsync(plan, "x", NoFiles);

        Assert.Equal(TakeStatus.Failed, result.Status);
        Assert.Contains("encoder died", result.FailureMessage);
        Assert.Contains(input.Events, e => e.Kind == InjectedInputKind.MouseUp);
    }

    [Fact]
    public async Task Safety_is_attached_for_the_run_and_detached_afterwards()
    {
        var clock = new FakeClock();
        var input = new FakeInputDriver(clock);
        var shell = new FakeShellRunner();
        var orchestrator = new RunOrchestrator(clock, input, new FakeTargetResolver(), new FakeWindowController(), new FakeConditionProbe(), shell);
        SafetyMonitor? attached = null;
        var detached = false;
        var options = NoFiles with
        {
            AttachSafety = monitor =>
            {
                attached = monitor;
                return new Detach(() => detached = true);
            },
        };
        // The user presses the panic key while a command runs mid-script.
        shell.Handler = cmd => { attached!.TriggerPanic(); return new ShellCommandResult(0, "", ""); };
        var plan = PlanOf("target \"app\" { attach }\nscene \"s\" {\n press (10, 10)\n run \"panic\" wait\n wait 5s\n}");

        var result = await orchestrator.RunAsync(plan, "x", options).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(TakeStatus.Aborted, result.Status);
        Assert.True(detached);
        Assert.Contains(input.Events, e => e.Kind == InjectedInputKind.MouseUp);
    }

    sealed class ScriptedCapture : ICaptureSource
    {
        public List<string> Calls { get; } = [];
        public Exception? FaultToRaise { get; set; }
        public Exception? Fault { get; private set; }
        public PixelRect CaptureBounds => new(0, 0, 800, 600);

        public CaptureInfo? Describe() => new("monitor", null, null, null, [0, 0, 800, 600], new MonitorInfo(2, @"\\.\DISPLAY2", [1920, 0, 2560, 1440], 144));

        public Task<string?> CapturePreflightAsync(CancellationToken ct = default)
        {
            Calls.Add("preflight");
            return Task.FromResult<string?>("preflight.png");
        }

        public Task<CapturedFrame> StartAndWaitFirstFrameAsync(CancellationToken ct = default)
        {
            Calls.Add("start");
            Fault = FaultToRaise;
            return Task.FromResult(new CapturedFrame(1_000_000_000, 800, 600));
        }

        public Task StopAsync(CancellationToken ct = default)
        {
            Calls.Add("stop");
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Preflight_is_confirmed_before_recording_starts()
    {
        var capture = new ScriptedCapture();
        var (orchestrator, _, _, _) = Orchestrator(capture);
        var plan = PlanOf("target \"app\" { attach }\nscene \"s\" { wait 0.1s }");

        var result = await orchestrator.RunAsync(plan, "x", NoFiles with { ConfirmPreflight = path => { capture.Calls.Add("confirm"); return true; } });

        Assert.Equal(TakeStatus.Complete, result.Status);
        Assert.Equal(["preflight", "confirm", "start", "stop"], capture.Calls);
    }

    [Fact]
    public async Task Declining_the_preflight_never_starts_recording()
    {
        var capture = new ScriptedCapture();
        var (orchestrator, _, input, _) = Orchestrator(capture);
        var plan = PlanOf("target \"app\" { attach }\nscene \"s\" { click (5, 5) }");

        var result = await orchestrator.RunAsync(plan, "x", NoFiles with { ConfirmPreflight = _ => false });

        Assert.Equal(TakeStatus.Aborted, result.Status);
        Assert.DoesNotContain("start", capture.Calls);
        Assert.Empty(input.Events);
    }

    [Fact]
    public async Task A_capture_fault_mid_run_stops_the_run_and_fails_the_take()
    {
        var capture = new ScriptedCapture { FaultToRaise = new IOException("ffmpeg exited: Error while opening encoder") };
        var (orchestrator, clock, _, _) = Orchestrator(capture);
        var plan = PlanOf("target \"app\" { attach }\nscene \"s\" {\n wait 1s\n wait 1s\n wait 1s\n}");

        var result = await orchestrator.RunAsync(plan, "x", NoFiles).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(TakeStatus.Failed, result.Status);
        Assert.Contains("Error while opening encoder", result.FailureMessage);
    }

    [Fact]
    public async Task Take_manifest_records_what_the_capture_source_describes()
    {
        var (orchestrator, _, _, _) = Orchestrator(new ScriptedCapture());
        var plan = PlanOf("target \"app\" { attach }\nscene \"s\" { wait 0.1s }");

        var result = await orchestrator.RunAsync(plan, "x", NoFiles);

        Assert.Equal("monitor", result.Manifest.Capture!.Kind);
        Assert.Equal(@"\\.\DISPLAY2", result.Manifest.Capture.Monitor!.Device);
        Assert.Equal(144, result.Manifest.Capture.Monitor.Dpi);
    }

    sealed class Detach(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }
}
