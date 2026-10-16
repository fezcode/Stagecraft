using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Stagecraft.Timeline.Queries;
using Stagecraft.Timeline.Serialization;
using Xunit;

namespace Stagecraft.Runner.Tests;

public class SchedulerAndOrchestratorTests
{
    [Fact]
    public async Task Together_runs_hold_key_and_drag_concurrently_on_the_same_clock()
    {
        var script = """
            target "app" { attach }
            scene "Parallel" {
              together {
                hold-key shift for 0.6s
                drag from (100, 100) to (300, 100) 0.3s pause-before 0.1s pause-after 0.1s
              }
            }
            """;
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = script });
        var check = StageChecker.Check(StageParser.Parse(script, "demo.stage"), fs);
        var plan = Planner.Build(check);

        var clock = new FakeClock();
        clock.Start();
        var input = new FakeInputDriver(clock);
        var ctx = new RunnerExecutionContext(check.Script, clock, input, new FakeTargetResolver(),
            new FakeWindowController(), new FakeConditionProbe(), new FakeShellRunner(),
            captureBounds: new PixelRect(0, 0, 1600, 960));

        await new Scheduler(ctx).RunPlanAsync(plan, CancellationToken.None);

        Assert.True(clock.Now >= 0.6);
        var shiftDown = input.Events.First(e => e.Kind == InjectedInputKind.KeyDown && e.Key == "shift");
        var shiftUp = input.Events.First(e => e.Kind == InjectedInputKind.KeyUp && e.Key == "shift");
        var mouseDown = input.Events.First(e => e.Kind == InjectedInputKind.MouseDown);
        var mouseUp = input.Events.First(e => e.Kind == InjectedInputKind.MouseUp);

        Assert.True(shiftDown.Time <= mouseDown.Time);
        Assert.Equal(0.6, shiftUp.Time - shiftDown.Time, 3);
    }

    [Fact]
    public async Task At_pins_wait_when_early_and_emit_late_warning_when_late()
    {
        var script = """
            target "app" { attach }
            scene "Pins" {
              at 0.5s wait 0.4s
              at 0.7s wait 0.1s
            }
            """;
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = script });
        var check = StageChecker.Check(StageParser.Parse(script, "demo.stage"), fs);
        var plan = Planner.Build(check);

        var clock = new FakeClock();
        clock.Start();
        var ctx = new RunnerExecutionContext(check.Script, clock, new FakeInputDriver(clock), new FakeTargetResolver(),
            new FakeWindowController(), new FakeConditionProbe(), new FakeShellRunner(),
            captureBounds: new PixelRect(0, 0, 1600, 960));

        await new Scheduler(ctx).RunPlanAsync(plan, CancellationToken.None);

        // First wait starts at 0.5s, ends at 0.9s. Second wait pinned at 0.7s is 0.2s late -> runs 0.9..1.0s.
        Assert.Equal(1.0, clock.Now, 3);
        var warn = Assert.Single(ctx.Events.OfType<WarningEvent>());
        Assert.Equal("STG0301", warn.Code);
        var stepEnds = ctx.Events.OfType<StepEndEvent>().ToList();
        Assert.Contains(stepEnds, s => s.Status == "late");
    }

    [Fact]
    public async Task Speed_scales_authored_durations_but_not_at_pins()
    {
        var script = """
            speed 2.0
            target "app" { attach }
            scene "Fast" {
              wait 1.0s
              at 1.0s wait 0.5s
            }
            """;
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = script });
        var check = StageChecker.Check(StageParser.Parse(script, "demo.stage"), fs);
        var plan = Planner.Build(check);

        var clock = new FakeClock();
        clock.Start();
        var ctx = new RunnerExecutionContext(check.Script, clock, new FakeInputDriver(clock), new FakeTargetResolver(),
            new FakeWindowController(), new FakeConditionProbe(), new FakeShellRunner(),
            captureBounds: new PixelRect(0, 0, 1600, 960));

        await new Scheduler(ctx).RunPlanAsync(plan, CancellationToken.None);

        // First wait 1.0s at speed 2 -> 0.5s. Then pin `at 1.0s` waits until 1.0s (unscaled). Second wait 0.5s at speed 2 -> 0.25s. Total = 1.25s.
        Assert.Equal(1.25, clock.Now, 3);
    }

    [Fact]
    public async Task RunOrchestrator_writes_complete_take_and_releases_held_inputs_on_failure()
    {
        var tempOut = Path.Combine(Path.GetTempPath(), "stagecraft-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var script = """
                title "Failure cleanup test"
                target "app" { attach }
                scene "Main" {
                  press (100, 100)
                  fail "boom"
                }
                """;
            var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = script });
            var check = StageChecker.Check(StageParser.Parse(script, "demo.stage"), fs);
            var plan = Planner.Build(check);

            var clock = new FakeClock();
            var rawInput = new FakeInputDriver(clock);
            var orchestrator = new RunOrchestrator(
                clock, rawInput, new FakeTargetResolver(), new FakeWindowController(),
                new FakeConditionProbe(), new FakeShellRunner());

            var result = await orchestrator.RunAsync(plan, script, new RunOptions
            {
                OutputRoot = tempOut,
                LeadInSeconds = 0,
            }, CancellationToken.None);

            Assert.Equal(TakeStatus.Failed, result.Status);
            // The pressed mouse button was automatically released during failure cleanup
            Assert.Contains(rawInput.Events, e => e.Kind == InjectedInputKind.MouseDown);
            Assert.Contains(rawInput.Events, e => e.Kind == InjectedInputKind.MouseUp);

            var manifest = TakeIo.ReadManifest(Path.Combine(result.TakeDirectory, "take.json"));
            Assert.Equal(TakeStatus.Failed, manifest.Status);
            var events = EventLogReader.ReadFile(Path.Combine(result.TakeDirectory, "events.jsonl"));
            Assert.Contains(events, e => e is ErrorEvent);
            Assert.Equal(TakeStatus.Failed, Assert.IsType<TakeEndEvent>(events[^1]).Status);
        }
        finally
        {
            if (Directory.Exists(tempOut)) Directory.Delete(tempOut, recursive: true);
        }
    }

    [Fact]
    public async Task Clockt_merge_and_drag_example_executes_end_to_end_against_fakes()
    {
        var examplePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "examples", "clockt-merge-and-drag.stage"));
        var rawText = File.ReadAllText(examplePath);
        var check = StageChecker.CheckFile(examplePath, new PhysicalFileSystem());
        var plan = Planner.Build(check);

        var tempOut = Path.Combine(Path.GetTempPath(), "stagecraft-example-" + Guid.NewGuid().ToString("N"));
        try
        {
            var clock = new FakeClock();
            var rawInput = new FakeInputDriver(clock);
            var resolver = new FakeTargetResolver { DefaultTarget = new PixelPoint(400, 300), DefaultRect = new PixelRect(350, 280, 100, 40) };
            var orchestrator = new RunOrchestrator(
                clock, rawInput, resolver, new FakeWindowController(),
                new FakeConditionProbe(), new FakeShellRunner());

            var result = await orchestrator.RunAsync(plan, rawText, new RunOptions
            {
                OutputRoot = tempOut,
                LeadInSeconds = 0.5,
            }, CancellationToken.None);

            Assert.Equal(TakeStatus.Complete, result.Status);
            var events = EventLogReader.ReadFile(Path.Combine(result.TakeDirectory, "events.jsonl"));
            var timeline = new TakeTimeline(events);
            Assert.Equal(8, timeline.Scenes().Count);
            Assert.True(timeline.Scenes()[1].Hidden);
            Assert.Equal("setup", timeline.Scenes()[1].Name);
            Assert.NotNull(timeline.CursorAt(10.0));
        }
        finally
        {
            if (Directory.Exists(tempOut)) Directory.Delete(tempOut, recursive: true);
        }
    }

    [Fact]
    public async Task Repeat_and_from_checkpoint_resume_work_correctly()
    {
        var script = """
            target "app" { attach }
            scene "One" {
              log "skipped"
              checkpoint "mid"
              repeat 3 {
                log "repeated"
              }
            }
            """;
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = script });
        var check = StageChecker.Check(StageParser.Parse(script, "demo.stage"), fs);
        var plan = Planner.Build(check);

        var clock = new FakeClock();
        var orchestrator = new RunOrchestrator(
            clock, new FakeInputDriver(clock), new FakeTargetResolver(),
            new FakeWindowController(), new FakeConditionProbe(), new FakeShellRunner());

        var result = await orchestrator.RunAsync(plan, script, new RunOptions
        {
            WriteTakeFiles = false,
            LeadInSeconds = 0,
            FromCheckpoint = "mid",
        }, CancellationToken.None);

        Assert.Equal(TakeStatus.Complete, result.Status);
        var logs = result.Events.OfType<LogEvent>().Select(l => l.Message).ToList();
        Assert.Equal(["repeated", "repeated", "repeated"], logs);
    }
}
