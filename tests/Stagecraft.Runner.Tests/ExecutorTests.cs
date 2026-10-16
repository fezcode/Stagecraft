using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Xunit;

namespace Stagecraft.Runner.Tests;

public class ExecutorTests
{
    static (RunnerExecutionContext ctx, FakeClock clock, FakeInputDriver input, FakeTargetResolver resolver) CreateContext(string scriptText)
    {
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = scriptText });
        var check = StageChecker.Check(StageParser.Parse(scriptText, "demo.stage"), fs);
        Assert.False(check.HasErrors, string.Join("\n", check.Diagnostics));

        var clock = new FakeClock();
        clock.Start();
        var input = new FakeInputDriver(clock);
        var resolver = new FakeTargetResolver();
        var window = new FakeWindowController();
        var probe = new FakeConditionProbe();
        var shell = new FakeShellRunner();
        var ctx = new RunnerExecutionContext(check.Script, clock, input, resolver, window, probe, shell,
            captureBounds: new PixelRect(100, 50, 1600, 960));
        return (ctx, clock, input, resolver);
    }

    [Fact]
    public async Task Drag_glides_from_source_pauses_glides_to_dest_pauses_and_releases()
    {
        var (ctx, _, input, resolver) = CreateContext("""
            target "app" { attach }
            scene "s" {
              drag from tab:"web" to tab:"api".middle 0.5s pause-before 0.1s pause-after 0.2s
            }
            """);
        resolver.Register("tab:\"web\"", new PixelPoint(200, 150), new PixelRect(150, 130, 100, 40));
        resolver.Register("tab:\"api\".middle", new PixelPoint(500, 150), new PixelRect(450, 130, 100, 40));

        var stmt = ctx.Script.Scenes[0].Children[0];
        await PointerExecutor.ExecuteAsync(stmt, "s1", ctx, CancellationToken.None);

        var downIdx = input.Events.ToList().FindIndex(e => e.Kind == InjectedInputKind.MouseDown && e.Button == MouseButton.Left);
        var upIdx = input.Events.ToList().FindIndex(e => e.Kind == InjectedInputKind.MouseUp && e.Button == MouseButton.Left);
        Assert.True(downIdx > 0);
        Assert.True(upIdx > downIdx);

        var downEvent = input.Events[downIdx];
        var upEvent = input.Events[upIdx];
        Assert.Equal(new PixelPoint(200, 150), downEvent.Point);
        Assert.Equal(new PixelPoint(500, 150), upEvent.Point);
        // Total time between down and up = pause-before (0.1) + move (0.5) + pause-after (0.2) = 0.8s
        Assert.Equal(0.8, upEvent.Time - downEvent.Time, 3);

        // Event log coordinates are capture-relative (screen - (100, 50))
        var loggedDown = Assert.Single(ctx.Events.OfType<PointerDownEvent>());
        Assert.Equal(100, loggedDown.X);
        Assert.Equal(100, loggedDown.Y);
        Assert.Equal(200, loggedDown.Sx);
        Assert.Equal(150, loggedDown.Sy);
    }

    [Fact]
    public async Task Type_secret_injects_real_characters_but_redacts_event_log()
    {
        var (ctx, _, input, _) = CreateContext("""
            target "app" { attach }
            scene "s" {
              type "Hunter2!" 50ms/char secret
            }
            """);

        var stmt = ctx.Script.Scenes[0].Children[0];
        await KeyboardExecutor.ExecuteAsync(stmt, "s1", ctx, CancellationToken.None);

        var chars = string.Concat(input.Events.Where(e => e.Kind == InjectedInputKind.CharDown).Select(e => e.Char));
        Assert.Equal("Hunter2!", chars);

        var typed = Assert.Single(ctx.Events.OfType<TextTypedEvent>());
        Assert.Equal("•••", typed.Text);
        Assert.Equal("•••", typed.Display);
        Assert.DoesNotContain(ctx.Events.OfType<KeyDownEvent>(), k => k.Display.Contains('H') || k.Key.Contains('H'));
    }

    [Fact]
    public async Task Keys_presses_and_releases_modifiers_around_key()
    {
        var (ctx, _, input, _) = CreateContext("""
            target "app" { attach }
            scene "s" {
              keys ctrl+shift+p escape gap 100ms
            }
            """);

        var stmt = ctx.Script.Scenes[0].Children[0];
        await KeyboardExecutor.ExecuteAsync(stmt, "s1", ctx, CancellationToken.None);

        var keyOps = input.Events.Select(e => $"{e.Kind}:{e.Key}").ToList();
        Assert.Equal(
        [
            "KeyDown:ctrl", "KeyDown:shift", "KeyDown:p",
            "KeyUp:p", "KeyUp:shift", "KeyUp:ctrl",
            "KeyDown:escape", "KeyUp:escape",
        ], keyOps);
    }

    [Fact]
    public async Task Wait_until_polls_condition_and_logs_actual_duration()
    {
        var (ctx, clock, _, _) = CreateContext("""
            target "app" { attach }
            scene "s" {
              wait until ui:"Ready" visible timeout 2s poll 50ms
            }
            """);
        ((FakeConditionProbe)ctx.ConditionProbe).Predicate = (_, _) => clock.Now >= 0.25 - 1e-6;

        var stmt = ctx.Script.Scenes[0].Children[0];
        await SyncExecutor.ExecuteAsync(stmt, "s1", ctx, CancellationToken.None);

        Assert.Equal(0.25, clock.Now, 3);
        var waitEvt = Assert.Single(ctx.Events.OfType<WaitEvent>());
        Assert.Equal("until", waitEvt.Kind);
        Assert.Equal(0.25, waitEvt.Actual, 3);
    }
}
