using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;
using Stagecraft.Runner.Resolution;
using Stagecraft.Timeline;
using Xunit;

namespace Stagecraft.Runner.Tests;

public class DryRunInspectorTests
{
    sealed class RecordingHighlightOverlay : IHighlightOverlay
    {
        public List<(PixelRect Rect, string Label)> Highlights { get; } = [];

        public Task HighlightAsync(PixelRect screenRect, string label, double durationSeconds = 0.25, CancellationToken ct = default)
        {
            Highlights.Add((screenRect, label));
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task DryRunInspector_resolves_all_targets_in_order_without_input_and_flashes_highlights()
    {
        var scriptText = """
            target "clockt" {
              launch "clockt.exe"
              close on finish
            }
            scene "Main" {
              move to tab:"web"
              drag from tab:"web" to tab:"api".middle 0.8s
              zoom to pane:"worker".header 1.4x 0.6s
              callout "Ready" pointing button:"Split Right" 1.5s
            }
            """;

        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = scriptText });
        var check = StageChecker.Check(StageParser.Parse(scriptText, "demo.stage"), fs);
        Assert.False(check.HasErrors, string.Join("\n", check.Diagnostics));
        var plan = Planner.Build(check);

        var root = new UiaElementNode(
            "clockt", "root", "Window", "Win", new PixelRect(0, 0, 1600, 960),
            Children:
            [
                new UiaElementNode("web", "t1", "TabItem", "Tab", new PixelRect(20, 80, 120, 32)),
                new UiaElementNode("api", "t2", "TabItem", "Tab", new PixelRect(20, 120, 120, 32)),
                new UiaElementNode("worker", "p1", "Pane", "Pane", new PixelRect(200, 80, 600, 400)),
                new UiaElementNode("Split Right", "b1", "Button", "Btn", new PixelRect(850, 40, 100, 28)),
            ]);

        var clock = new FakeClock();
        clock.Start();
        var uia = new InMemoryUiaBackend();
        uia.SetWindowRoot(0x1001, root);

        var resolver = new LiveTargetResolver(uia, clock);
        var windowController = new FakeWindowController();
        var probe = new LiveConditionProbe(uia, windowController);
        var overlay = new RecordingHighlightOverlay();

        var inspector = new DryRunInspector(clock, resolver, windowController, probe, overlay);
        var result = await inspector.RunAsync(plan, highlight: true, CancellationToken.None);

        Assert.True(result.Success, result.FailureMessage);
        // move (1) + drag from/to (2) + zoom to (1) + callout pointing (1) = 5 resolved entries
        Assert.Equal(5, result.Entries.Count);
        Assert.Equal(5, overlay.Highlights.Count);
        Assert.Equal("tab:\"web\"", result.Entries[0].Selector);
        Assert.Equal("tab:\"api\".middle", result.Entries[2].Selector);
        Assert.Equal("pane:\"worker\".header", result.Entries[3].Selector);
        Assert.Equal("button:\"Split Right\"", result.Entries[4].Selector);

        // Launched target was closed on finish
        Assert.Contains(windowController.Operations, op => op.StartsWith("close:clockt", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DryRunInspector_reports_STG2101_when_a_target_cannot_be_resolved()
    {
        var scriptText = """
            target "clockt" { attach }
            scene "Main" {
              click button:"Missing Button"
            }
            """;

        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = scriptText });
        var check = StageChecker.Check(StageParser.Parse(scriptText, "demo.stage"), fs);
        var plan = Planner.Build(check);

        var root = new UiaElementNode(
            "clockt", "root", "Window", "Win", new PixelRect(0, 0, 1600, 960),
            Children:
            [
                new UiaElementNode("Missing Btn", "b1", "Button", "Btn", new PixelRect(100, 100, 80, 30)),
            ]);

        var clock = new FakeClock();
        clock.Start();
        var uia = new InMemoryUiaBackend();
        uia.SetWindowRoot(0x1001, root);

        var resolver = new LiveTargetResolver(uia, clock);
        var windowController = new FakeWindowController();
        var probe = new LiveConditionProbe(uia, windowController);

        var inspector = new DryRunInspector(clock, resolver, windowController, probe);
        var result = await inspector.RunAsync(plan, highlight: false, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("STG2101", result.FailureCode);
        Assert.NotNull(result.FailureMessage);
        Assert.Contains("Missing Button", result.FailureMessage);
    }
}
