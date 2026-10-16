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

public class TargetResolutionTests
{
    static (BoundScript Script, ResolveContext Context, FakeClock Clock, InMemoryUiaBackend Uia) CreateEnv(
        string scriptText,
        UiaElementNode root,
        PixelRect? windowBounds = null,
        int dpi = 96)
    {
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = scriptText });
        var check = StageChecker.Check(StageParser.Parse(scriptText, "demo.stage"), fs);
        Assert.False(check.HasErrors, string.Join("\n", check.Diagnostics));

        var clock = new FakeClock();
        clock.Start();
        var uia = new InMemoryUiaBackend();
        uia.SetWindowRoot(0x1001, root);

        var bounds = windowBounds ?? root.Bounds;
        var targetDecl = check.Script.Targets.FirstOrDefault();
        var ctx = new ResolveContext(
            StepId: "s1",
            TargetWindowName: targetDecl?.Name ?? "app",
            TimeoutSeconds: 0.3,
            WindowBounds: bounds,
            WindowDpi: dpi,
            CurrentCursor: new PixelPoint(50, 50),
            Markers: check.Script.Markers,
            Interpolate: _ => null,
            WindowHwnd: 0x1001,
            TargetDeclaration: targetDecl);

        return (check.Script, ctx, clock, uia);
    }

    static TargetExpr GetFirstTarget(BoundScript script) =>
        script.Scenes[0].Children[0].Values.Get<TargetExpr>("to");

    [Fact]
    public async Task Resolves_builtin_roles_chains_and_regex_names()
    {
        var root = new UiaElementNode(
            Name: "clockt",
            AutomationId: "root",
            ControlType: "Window",
            ClassName: "Window",
            Bounds: new PixelRect(100, 100, 1600, 960),
            Children:
            [
                new UiaElementNode(
                    Name: "Workspaces",
                    AutomationId: "ws",
                    ControlType: "Pane",
                    ClassName: "Sidebar",
                    Bounds: new PixelRect(100, 100, 300, 960),
                    Children:
                    [
                        new UiaElementNode(
                            Name: "Group",
                            AutomationId: "grp",
                            ControlType: "Group",
                            ClassName: "Group",
                            Bounds: new PixelRect(100, 150, 300, 400),
                            Children:
                            [
                                new UiaElementNode(
                                    Name: "Merge Into Workspace",
                                    AutomationId: "mergeBtn",
                                    ControlType: "Button",
                                    ClassName: "Btn",
                                    Bounds: new PixelRect(120, 200, 160, 40)),
                            ]),
                    ]),
            ]);

        var (script, ctx, clock, uia) = CreateEnv("""
            target "clockt" { attach }
            scene "s" {
              move to pane:"Workspaces" > button:~"^Merge Into"
            }
            """, root);

        var resolver = new LiveTargetResolver(uia, clock);
        var resolved = await resolver.ResolveAsync(GetFirstTarget(script), ctx);

        Assert.Equal(new PixelPoint(200, 220), resolved.ScreenPoint);
        Assert.Equal(new PixelRect(120, 200, 160, 40), resolved.ScreenRect);
        Assert.Equal("Merge Into Workspace", resolved.Element?.Name);
        Assert.Equal("mergeBtn", resolved.Element?.Id);

        // Direct-child `>>` must NOT match a grandchild
        var (scriptDirect, ctxDirect, _, _) = CreateEnv("""
            target "clockt" { attach }
            scene "s" {
              move to pane:"Workspaces" >> button:~"^Merge Into"
            }
            """, root);
        await Assert.ThrowsAsync<RunnerException>(() =>
            resolver.ResolveAsync(GetFirstTarget(scriptDirect), ctxDirect with { TimeoutSeconds = 0.05 }));
    }

    [Fact]
    public async Task Resolves_per_target_role_template_and_part_override_vs_32dp_fallback()
    {
        var root = new UiaElementNode(
            Name: "clockt",
            AutomationId: "root",
            ControlType: "Window",
            ClassName: "Window",
            Bounds: new PixelRect(0, 0, 1600, 960),
            Children:
            [
                new UiaElementNode(
                    Name: "web",
                    AutomationId: "row-web",
                    ControlType: "ListItem",
                    ClassName: "SidebarItem",
                    Bounds: new PixelRect(10, 100, 200, 30)),
                new UiaElementNode(
                    Name: "Worker Pane",
                    AutomationId: "pane:worker",
                    ControlType: "Custom",
                    ClassName: "TerminalPane",
                    Bounds: new PixelRect(300, 100, 600, 400),
                    Children:
                    [
                        new UiaElementNode(
                            Name: "worker — bash",
                            AutomationId: "pane-header",
                            ControlType: "Border",
                            ClassName: "PaneHeader",
                            Bounds: new PixelRect(300, 100, 600, 28)),
                    ]),
            ]);

        var (script, ctx, clock, uia) = CreateEnv("""
            target "clockt" {
              attach
              role tab = ui[type=ListItem, class="SidebarItem", name={name}]
              role pane = ui[type=Custom, id="pane:{name}"]
              part header of pane = ui[id="pane-header"]
            }
            scene "s" {
              move to tab:"web"
              move to pane:"worker".header
            }
            """, root);

        var resolver = new LiveTargetResolver(uia, clock);

        var tabTarget = script.Scenes[0].Children[0].Values.Get<TargetExpr>("to");
        var resTab = await resolver.ResolveAsync(tabTarget, ctx);
        Assert.Equal(new PixelPoint(110, 115), resTab.ScreenPoint);

        var headerTarget = script.Scenes[0].Children[1].Values.Get<TargetExpr>("to");
        var resHeader = await resolver.ResolveAsync(headerTarget, ctx);
        // Matched child `pane-header` of height 28 -> center Y = 100 + 14 = 114
        Assert.Equal(new PixelRect(300, 100, 600, 28), resHeader.ScreenRect);
        Assert.Equal(new PixelPoint(600, 114), resHeader.ScreenPoint);

        // Without `part header of pane`, `.header` falls back to top 32dp band (at 96 DPI -> height 32, center Y = 116)
        var (scriptNoPart, ctxNoPart, _, _) = CreateEnv("""
            target "clockt" {
              attach
              role pane = ui[type=Custom, id="pane:{name}"]
            }
            scene "s" {
              move to pane:"worker".header
            }
            """, root);
        var resFallback = await resolver.ResolveAsync(GetFirstTarget(scriptNoPart), ctxNoPart);
        Assert.Equal(new PixelRect(300, 100, 600, 32), resFallback.ScreenRect);
        Assert.Equal(new PixelPoint(600, 116), resFallback.ScreenPoint);
    }

    [Fact]
    public async Task Skips_offscreen_unless_indexed_and_fails_with_STG2102_on_ambiguity()
    {
        var root = new UiaElementNode(
            Name: "app",
            AutomationId: "root",
            ControlType: "Window",
            ClassName: "Window",
            Bounds: new PixelRect(0, 0, 1000, 800),
            Children:
            [
                new UiaElementNode("Save", "s1", "Button", "Btn", new PixelRect(10, 10, 80, 30), IsOffscreen: true),
                new UiaElementNode("Save", "s2", "Button", "Btn", new PixelRect(100, 10, 80, 30), IsOffscreen: false),
                new UiaElementNode("Duplicate", "d1", "Button", "Btn", new PixelRect(10, 60, 80, 30)),
                new UiaElementNode("Duplicate", "d2", "Button", "Btn", new PixelRect(100, 60, 80, 30)),
            ]);

        var (script, ctx, clock, uia) = CreateEnv("""
            target "app" { attach }
            scene "s" {
              move to button:"Save"
              move to button:"Save" #1
              move to button:"Duplicate"
            }
            """, root);

        var resolver = new LiveTargetResolver(uia, clock);

        // Unindexed `button:"Save"` skips the offscreen first button and resolves to `s2`
        var saveVisible = await resolver.ResolveAsync(script.Scenes[0].Children[0].Values.Get<TargetExpr>("to"), ctx);
        Assert.Equal("s2", saveVisible.Element?.Id);

        // Indexed `button:"Save" #1` includes offscreen elements and picks the 1st in document order (`s1`)
        var saveFirst = await resolver.ResolveAsync(script.Scenes[0].Children[1].Values.Get<TargetExpr>("to"), ctx);
        Assert.Equal("s1", saveFirst.Element?.Id);

        // Two visible `button:"Duplicate"` without `#n` -> STG2102 ambiguity error
        var ex = await Assert.ThrowsAsync<RunnerException>(() =>
            resolver.ResolveAsync(script.Scenes[0].Children[2].Values.Get<TargetExpr>("to"), ctx));
        Assert.Equal("STG2102", ex.Code);
        Assert.Contains("[10, 60, 80, 30]", ex.Message);
        Assert.Contains("[100, 60, 80, 30]", ex.Message);
    }

    [Fact]
    public async Task Retries_until_element_appears_and_reports_Levenshtein_suggestions_on_STG2101_timeout()
    {
        var initialRoot = new UiaElementNode(
            Name: "clockt",
            AutomationId: "root",
            ControlType: "Window",
            ClassName: "Window",
            Bounds: new PixelRect(0, 0, 1000, 800),
            Children:
            [
                new UiaElementNode("Merge Into", "m1", "MenuItem", "Menu", new PixelRect(20, 20, 100, 24)),
                new UiaElementNode("Merge", "m2", "Button", "Btn", new PixelRect(20, 60, 80, 24)),
            ]);

        var (script, ctx, clock, uia) = CreateEnv("""
            target "clockt" { attach }
            scene "s" {
              move to ui:"Delayed Item"
              move to ui:"Merge in"
            }
            """, initialRoot);

        var resolver = new LiveTargetResolver(uia, clock);

        // 1. Dynamic appearance at t = 0.15s
        clock.RegisterConcurrentWorkers(1);
        var waitAppear = clock.WaitUntilAsync(0.15);
        _ = Task.Run(async () =>
        {
            try
            {
                await waitAppear;
                uia.SetWindowRoot(0x1001, initialRoot with
                {
                    Children =
                    [
                        .. initialRoot.ChildNodes,
                        new UiaElementNode("Delayed Item", "d1", "ListItem", "Item", new PixelRect(50, 100, 120, 30)),
                    ],
                });
            }
            finally
            {
                clock.CompleteConcurrentWorker();
            }
        });

        var delayed = await resolver.ResolveAsync(script.Scenes[0].Children[0].Values.Get<TargetExpr>("to"), ctx);
        Assert.Equal("Delayed Item", delayed.Element?.Name);
        Assert.True(delayed.Retries >= 2);

        // 2. Missing element `ui:"Merge in"` -> STG2101 with suggestions
        var ex = await Assert.ThrowsAsync<RunnerException>(() =>
            resolver.ResolveAsync(script.Scenes[0].Children[1].Values.Get<TargetExpr>("to"), ctx));
        Assert.Equal("STG2101", ex.Code);
        Assert.Contains("did you mean", ex.Message);
        Assert.Contains("\"Merge Into\" (MenuItem)", ex.Message);
        Assert.Contains("\"Merge\" (Button)", ex.Message);
    }

    [Fact]
    public async Task Evaluates_coordinates_anchors_offsets_markers_and_LiveConditionProbe()
    {
        var root = new UiaElementNode(
            Name: "clockt",
            AutomationId: "root",
            ControlType: "Window",
            ClassName: "Window",
            Bounds: new PixelRect(100, 100, 1000, 500),
            Children:
            [
                new UiaElementNode(
                    Name: "Terminal Output",
                    AutomationId: "term",
                    ControlType: "Document",
                    ClassName: "Term",
                    Bounds: new PixelRect(200, 150, 400, 200),
                    IsEnabled: true,
                    HasKeyboardFocus: true,
                    ValueText: "Server listening on :8080"),
            ]);

        var (script, ctx, clock, uia) = CreateEnv("""
            target "clockt" { attach }
            marker @bottomDrop = ui:"Terminal Output".bottom(25%) + (10dp, 0)
            scene "s" {
              move to @bottomDrop
              wait until ui:"Terminal Output" visible and ui:"Terminal Output" text ~ ":8080$"
            }
            """, root, windowBounds: new PixelRect(100, 100, 1000, 500), dpi: 144); // 144 DPI = 1.5x

        var resolver = new LiveTargetResolver(uia, clock);
        var res = await resolver.ResolveAsync(GetFirstTarget(script), ctx);
        // Terminal rect: X=200..600 (cx=400), Y=150..350 (H=200). .bottom(25%) -> 350 - 50 = 300. + 10dp at 144 DPI (+15 px) -> (415, 300).
        Assert.Equal(new PixelPoint(415, 300), res.ScreenPoint);

        var probe = new LiveConditionProbe(uia, new FakeWindowController());
        var cond = script.Scenes[0].Children[1].Values.Get<Condition>("condition");
        Assert.True(await probe.EvaluateAsync(cond, ctx));
    }
}
