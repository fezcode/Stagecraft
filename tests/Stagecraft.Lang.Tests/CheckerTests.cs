using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Xunit;

public class CheckerTests
{
    static IReadOnlyList<Diagnostic> D(string text) => ExpanderTests.C(text).Diagnostics;

    [Fact]
    public void Example_script_checks_clean()
    {
        var path = RepoPaths.Example("clockt-merge-and-drag.stage");
        var r = StageChecker.CheckFile(path, new PhysicalFileSystem());
        Assert.True(r.Diagnostics.Count == 0, string.Join("\n", r.Diagnostics.Select(d => d.Format())));
        Assert.Equal(["clockt-merge-and-drag", "setup", "Intro", "Merge tabs by dragging", "Drag panes into place",
                      "Back to its own tab", "Or use the menu", "End"],
                     r.Script.Scenes.Select(s => s.Values.Get<StringLiteral>("name").Display));
        var t = r.Script.Targets.Single();
        Assert.Equal("clockt", t.Name);
        Assert.Equal(["pane", "tab"], t.Roles.Keys.Order());
        Assert.Single(t.Parts);
        Assert.Equal(2, t.Env.Count);
        Assert.NotNull(t.Launch);
        Assert.NotNull(t.Ready);
        Assert.Equal(2, t.Place!.Monitor!.Index);
        Assert.Equal(CaptureKind.Window, r.Script.Capture!.Kind);
        Assert.Equal(60, r.Script.Header.Fps);
        Assert.Equal((1920, 1080), (r.Script.Header.CanvasWidth, r.Script.Header.CanvasHeight));
        Assert.Equal("screen-studio", r.Script.Header.Preset);
    }

    [Fact]
    public void Undefined_marker_suggests() =>
        Assert.Contains("did you mean `@dropZone`", D("target \"a\" { attach }\nmarker @dropZone = (1, 1)\nmove to @dropZon").Single().Message);

    [Fact]
    public void Monitor_capture_warns() =>
        Assert.Equal(DiagnosticCodes.PrivacyPreflight, D("target \"a\" { attach }\ncapture monitor 2").Single().Code);

    [Fact]
    public void Live_actions_without_target_warn() =>
        Assert.Equal(DiagnosticCodes.NoTarget, D("move to (1, 1)").Single().Code);

    [Fact]
    public void Two_pointer_actions_in_together()
    {
        var d = D("target \"a\" { attach }\ntogether {\n  move to (1, 1)\n  sequence { wait 1s\n click (2, 2) }\n}").Single();
        Assert.Equal(DiagnosticCodes.ConcurrentPointer, d.Code);
        Assert.Single(d.Related);
    }

    [Fact]
    public void Keyboard_and_pointer_together_is_fine() =>
        Assert.Empty(D("target \"a\" { attach }\ntogether {\n  hold-key shift for 1s\n  drag to (5, 5)\n}"));

    [Fact]
    public void Unknown_capture_target_and_part_anchor()
    {
        Assert.Equal(DiagnosticCodes.UnknownTarget, D("target \"a\" { attach }\ncapture window \"b\"").Single().Code);
        Assert.Equal(DiagnosticCodes.UnknownName, D("target \"a\" { attach }\nmove to ui:\"x\".footer").Single().Code);
        Assert.Empty(D("target \"a\" {\n attach\n part footer of pane = ui[id=\"f\"]\n}\nmove to pane:\"x\".footer"));
    }

    [Fact]
    public void Declared_roles_become_selector_kinds()
    {
        Assert.Empty(D("target \"a\" {\n attach\n role row = ui[class=\"Row\", name={name}]\n}\nclick row:\"web\""));
        Assert.Equal(DiagnosticCodes.UnknownName, D("target \"a\" { attach }\nclick row:\"web\"").Single().Code);
    }

    [Fact]
    public void Frames_use_canvas_fps() =>
        Assert.Equal(0.5, ExpanderTests.C("canvas 1920x1080 fps 30\ntarget \"a\" { attach }\nwait 15f")
            .Script.Scenes.Single().Children.Single().Values.Get<double>("duration"), 9);

    [Fact]
    public void Header_in_scene_is_not_allowed() =>
        Assert.Equal(DiagnosticCodes.NotAllowedHere, D("scene \"s\" { canvas 1920x1080 }").Single().Code);

    [Fact]
    public void Slide_bodies_are_checked_in_slide_context()
    {
        Assert.Empty(D("scene \"s\" { slide hero 3s { title \"x\" ; bullets [ \"a\" ] } }"));
        Assert.Equal(DiagnosticCodes.UnknownStatement, D("scene \"s\" { slide hero 3s { bulets [ \"a\" ] } }").Single().Code);
    }

    [Fact]
    public void Implicit_scene_comes_first_when_top_level_actions_precede_scenes()
    {
        var r = ExpanderTests.C("target \"a\" { attach }\nwait 1s\nscene \"s\" { wait 1s }\nwait 2s");
        Assert.Equal(["demo", "s"], r.Script.Scenes.Select(s => s.Values.Get<StringLiteral>("name").Display));
        Assert.Equal(2, r.Script.Scenes[0].Children.Count);
    }

    [Fact]
    public void Duplicate_targets_and_markers()
    {
        Assert.Equal(DiagnosticCodes.DuplicateDefinition, D("target \"a\" { attach }\ntarget \"a\" { attach }").Single().Code);
        Assert.Equal(DiagnosticCodes.DuplicateDefinition, D("marker @m = (1, 1)\nmarker @m = (2, 2)").Single().Code);
    }

    [Fact]
    public void File_settings_are_collected()
    {
        var r = ExpanderTests.C("set target-timeout 5s\nset theme.accent #7c5cff\nset on-interference abort");
        Assert.Empty(r.Diagnostics);
        Assert.Equal(5.0, r.Script.Settings["target-timeout"]);
        Assert.Equal("#7c5cff", r.Script.Settings["theme.accent"]);
    }
}
