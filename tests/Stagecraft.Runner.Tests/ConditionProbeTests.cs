using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;
using Stagecraft.Runner.Resolution;
using Stagecraft.Timeline;
using Xunit;

namespace Stagecraft.Runner.Tests;

public class ConditionProbeTests
{
    sealed class TitlesWindowController : IWindowController
    {
        readonly FakeWindowController inner = new();
        public List<string> Titles { get; } = [];

        public IReadOnlyList<string> GetTopLevelWindowTitles() => Titles;

        public Task<WindowStateInfo> LaunchOrAttachAsync(TargetDecl target, Func<string, string?> interpolate, CancellationToken ct = default) => inner.LaunchOrAttachAsync(target, interpolate, ct);
        public Task<WindowStateInfo> LaunchMidScriptAsync(string name, string exePath, string? args, string? cwd, IReadOnlyDictionary<string, string> env, CancellationToken ct = default) => inner.LaunchMidScriptAsync(name, exePath, args, cwd, env, ct);
        public Task FocusAsync(string targetName, CancellationToken ct = default) => inner.FocusAsync(targetName, ct);
        public Task MaximizeAsync(string targetName, CancellationToken ct = default) => inner.MaximizeAsync(targetName, ct);
        public Task RestoreAsync(string targetName, CancellationToken ct = default) => inner.RestoreAsync(targetName, ct);
        public Task MinimizeAsync(string targetName, CancellationToken ct = default) => inner.MinimizeAsync(targetName, ct);
        public Task<PixelRect> PlaceAsync(string targetName, MonitorRef? monitor, WindowPointTarget? at, (int W, int H)? size, CancellationToken ct = default) => inner.PlaceAsync(targetName, monitor, at, size, ct);
        public Task CloseAsync(string targetName, bool force, CancellationToken ct = default) => inner.CloseAsync(targetName, force, ct);
        public WindowStateInfo? GetWindowState(string targetName) => inner.GetWindowState(targetName);
    }

    static (Condition Condition, ResolveContext Context) Bind(string condition)
    {
        var text = $"target \"app\" {{ attach }}\nscene \"s\" {{\n  wait until {condition}\n}}\n";
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = text });
        var check = StageChecker.Check(StageParser.Parse(text, "demo.stage"), fs);
        Assert.False(check.HasErrors, string.Join("\n", check.Diagnostics));
        var target = check.Script.Targets[0];
        var ctx = new ResolveContext("s1", "app", 0.3, new PixelRect(0, 0, 800, 600), 96, new PixelPoint(0, 0),
            check.Script.Markers, _ => null, 0x1001, target);
        return (check.Script.Scenes[0].Children[0].Values.Get<Condition>("condition"), ctx);
    }

    static InMemoryUiaBackend Uia(params UiaElementNode[] children)
    {
        var uia = new InMemoryUiaBackend();
        uia.SetWindowRoot(0x1001, new UiaElementNode("app", "root", "Window", "Win", new PixelRect(0, 0, 800, 600), Children: children));
        return uia;
    }

    [Fact]
    public async Task Text_equals_is_exact_not_contains()
    {
        var uia = Uia(new UiaElementNode("Status", "st", "Text", "T", new PixelRect(0, 0, 50, 20), ValueText: "Server listening on :8080"));
        var probe = new LiveConditionProbe(uia, new FakeWindowController());

        var (partial, ctx) = Bind("ui:\"Status\" text = \"listening\"");
        Assert.False(await probe.EvaluateAsync(partial, ctx));

        var (exact, ctx2) = Bind("ui:\"Status\" text = \"Server listening on :8080\"");
        Assert.True(await probe.EvaluateAsync(exact, ctx2));
    }

    [Fact]
    public async Task Ambiguous_element_in_a_condition_is_an_STG2102_error()
    {
        var uia = Uia(
            new UiaElementNode("Save", "a", "Button", "B", new PixelRect(0, 0, 50, 20)),
            new UiaElementNode("Save", "b", "Button", "B", new PixelRect(60, 0, 50, 20)));
        var probe = new LiveConditionProbe(uia, new FakeWindowController());
        var (cond, ctx) = Bind("button:\"Save\" visible");

        var ex = await Assert.ThrowsAsync<RunnerException>(() => probe.EvaluateAsync(cond, ctx));
        Assert.Equal("STG2102", ex.Code);
    }

    [Fact]
    public async Task Missing_element_makes_visible_false_and_hidden_true()
    {
        var probe = new LiveConditionProbe(Uia(), new FakeWindowController());
        var (visible, ctx) = Bind("ui:\"Nope\" visible");
        var (hidden, ctx2) = Bind("ui:\"Nope\" hidden");
        Assert.False(await probe.EvaluateAsync(visible, ctx));
        Assert.True(await probe.EvaluateAsync(hidden, ctx2));
    }

    [Fact]
    public async Task Window_condition_matches_real_top_level_titles_exactly_or_by_regex_with_tilde_prefix()
    {
        var windows = new TitlesWindowController();
        windows.Titles.Add("Merge workspaces");
        var probe = new LiveConditionProbe(Uia(), windows);

        var (exactOpen, c1) = Bind("window \"Merge workspaces\" open");
        var (partialOpen, c2) = Bind("window \"Merge\" open");
        var (regexOpen, c3) = Bind("window \"~^Merge\" open");
        var (closed, c4) = Bind("window \"Settings\" closed");

        Assert.True(await probe.EvaluateAsync(exactOpen, c1));
        Assert.False(await probe.EvaluateAsync(partialOpen, c2));
        Assert.True(await probe.EvaluateAsync(regexOpen, c3));
        Assert.True(await probe.EvaluateAsync(closed, c4));
    }

    [Fact]
    public async Task Idle_uses_the_capture_time_since_the_last_content_change()
    {
        var probe = new LiveConditionProbe(Uia(), new FakeWindowController());
        var (cond, ctx) = Bind("idle 500ms");
        double? since = 0.2;
        var withCapture = ctx with { SecondsSinceContentChange = () => since };

        Assert.False(await probe.EvaluateAsync(cond, withCapture));
        since = 0.6;
        Assert.True(await probe.EvaluateAsync(cond, withCapture));
    }

    [Fact]
    public async Task Idle_without_a_capture_falls_back_to_waiting_its_duration()
    {
        var clock = new FakeClock();
        var probe = new LiveConditionProbe(Uia(), new FakeWindowController(), clock);
        var (cond, ctx) = Bind("idle 500ms");

        Assert.False(await probe.EvaluateAsync(cond, ctx));
        clock.Advance(0.3);
        Assert.False(await probe.EvaluateAsync(cond, ctx));
        clock.Advance(0.25);
        Assert.True(await probe.EvaluateAsync(cond, ctx));

        // A new wait (another step) starts its own countdown.
        Assert.False(await probe.EvaluateAsync(cond, ctx with { StepId = "s2" }));
    }
}
