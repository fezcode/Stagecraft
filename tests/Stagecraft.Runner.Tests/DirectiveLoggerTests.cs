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

public class DirectiveLoggerTests
{
    [Fact]
    public async Task Zoom_and_callout_resolve_targets_into_capture_space_and_record_directive_events()
    {
        var script = """
            target "app" { attach }
            scene "s" {
              zoom to pane:"worker".header 1.5x 0.8s
              callout "lights up" pointing pane:"api".bottom 2s
            }
            """;
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = script });
        var check = StageChecker.Check(StageParser.Parse(script, "demo.stage"), fs);
        var clock = new FakeClock();
        clock.Start();
        var resolver = new FakeTargetResolver();
        resolver.Register("pane:\"worker\".header", new PixelPoint(300, 150), new PixelRect(200, 130, 200, 40));
        resolver.Register("pane:\"api\".bottom", new PixelPoint(400, 500), new PixelRect(200, 300, 400, 220));

        var ctx = new RunnerExecutionContext(check.Script, clock, new FakeInputDriver(clock), resolver,
            new FakeWindowController(), new FakeConditionProbe(), new FakeShellRunner(),
            captureBounds: new PixelRect(100, 100, 1600, 960));

        await DirectiveLogger.ExecuteAsync(check.Script.Scenes[0].Children[0], "s1", isAsync: false, ctx, CancellationToken.None);
        await DirectiveLogger.ExecuteAsync(check.Script.Scenes[0].Children[1], "s2", isAsync: false, ctx, CancellationToken.None);

        Assert.Equal(2.8, clock.Now, 3);
        var directives = ctx.Events.OfType<DirectiveEvent>().ToList();
        Assert.Equal(2, directives.Count);
        Assert.Equal("zoom to", directives[0].Name);
        Assert.Equal([100, 30, 200, 40], directives[0].Rect); // (200-100, 130-100, 200, 40)
        Assert.Equal("callout", directives[1].Name);
        Assert.Equal([300, 400], directives[1].Point); // (400-100, 500-100)
    }

    [Fact]
    public async Task Tracked_redact_samples_rect_at_10hz_while_active()
    {
        var script = """
            target "app" { attach }
            scene "s" {
              redact pane:"sidebar" 0.35s sensitive
              wait 0.4s
            }
            """;
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = script });
        var check = StageChecker.Check(StageParser.Parse(script, "demo.stage"), fs);
        var clock = new FakeClock();
        clock.Start();
        var resolver = new FakeTargetResolver();
        resolver.RegisterDynamic("pane:\"sidebar\"", () =>
            new ResolvedTarget(new PixelPoint(150, 200), new PixelRect(100 + (int)Math.Round(clock.Now * 100), 100, 200, 600), "pane:sidebar", null));

        var ctx = new RunnerExecutionContext(check.Script, clock, new FakeInputDriver(clock), resolver,
            new FakeWindowController(), new FakeConditionProbe(), new FakeShellRunner(),
            captureBounds: new PixelRect(100, 100, 1600, 960));

        // redact is non-blocking (Blocks = false), so it registers a 10Hz background tracker for 0.35s
        await DirectiveLogger.ExecuteAsync(check.Script.Scenes[0].Children[0], "s1", isAsync: true, ctx, CancellationToken.None);
        await SyncExecutor.ExecuteAsync(check.Script.Scenes[0].Children[1], "s2", ctx, CancellationToken.None);
        await ctx.StopTrackersAsync();

        var tracks = ctx.Events.OfType<TrackRectEvent>().ToList();
        Assert.True(tracks.Count >= 3, $"Expected >= 3 track.rect ticks over 0.35s at 10Hz, got {tracks.Count}");
        Assert.True(tracks[^1].Rect[0] > tracks[0].Rect[0]); // X coordinate moved as clock advanced
    }
}
