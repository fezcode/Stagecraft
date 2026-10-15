using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Text;
using Xunit;

public class PlannerTests
{
    static Plan Pl(string body, string header = "") =>
        Planner.Build(ExpanderTests.C(header + "target \"a\" { attach }\n" + body));

    static PlanNode Leaf(Plan p, string verb) => p.Walk().First(n => n.Statement?.Verb == verb && n.Kind == PlanNodeKind.Action);

    [Fact]
    public void Sequence_adds_and_together_takes_the_max()
    {
        var p = Pl("scene \"s\" {\n wait 1s\n together {\n  wait 2s\n  wait 500ms\n }\n wait 1s\n}");
        Assert.Equal(new Estimate(4, 4), p.Duration);
    }

    [Fact]
    public void Auto_motion_has_a_range_and_wait_until_is_unscaled()
    {
        var p = Pl("scene \"s\" {\n move to (1, 1)\n wait until ui:\"x\" visible timeout 4s\n}", "speed 2.0\n");
        Assert.Equal(0.175, Leaf(p, "move").Own.Lo, 9);
        Assert.Equal(0.45, Leaf(p, "move").Own.Hi, 9);
        Assert.Equal(new Estimate(0, 4) { Unscaled = true }, Leaf(p, "wait until").Own);
    }

    [Fact]
    public void Async_and_non_blocking_directives_do_not_advance()
    {
        var p = Pl("scene \"s\" {\n caption \"x\" 2s async\n redact window scene\n slide feature 3s over\n wait 1s\n}");
        Assert.Equal(new Estimate(1, 1), p.Duration);
        Assert.Equal(new Estimate(2, 2), Leaf(p, "caption").Own);
        Assert.True(Leaf(p, "slide").Async);
    }

    [Fact]
    public void Blocking_caption_occupies_its_duration() =>
        Assert.Equal(new Estimate(3.5, 3.5), Pl("scene \"s\" {\n caption \"x\"\n wait 1s\n}").Duration);

    [Fact]
    public void Pins_wait_and_warn_when_late()
    {
        var p = Pl("scene \"s\" {\n wait 1s\n at 4s wait 1s\n}");
        Assert.Equal(new Estimate(5, 5), p.Duration);
        Assert.Empty(p.Diagnostics);

        var late = Pl("scene \"s\" {\n wait 4.6s\n at 4s wait 1s\n}");
        var d = late.Diagnostics.Single();
        Assert.Equal(DiagnosticCodes.LatePin, d.Code);
        Assert.Contains("~4.6 s", d.Message);
    }

    [Fact]
    public void Take_pins_are_absolute()
    {
        var p = Pl("scene \"a\" { wait 2s }\nscene \"b\" {\n at take 5s wait 1s\n}");
        Assert.Equal(new Estimate(6, 6), p.Duration);
    }

    [Fact]
    public void Repeat_multiplies_and_ids_are_stable()
    {
        var p = Pl("scene \"s\" {\n repeat 3 {\n  wait 1s\n }\n}");
        Assert.Equal(new Estimate(3, 3), p.Duration);
        Assert.Equal(["root", "s1", "s2", "s3"], p.Walk().Select(n => n.Id));
        Assert.Equal(3, p.Walk().Single(n => n.Kind == PlanNodeKind.Repeat).Repeat);
    }

    [Fact]
    public void Use_expansions_are_sequences()
    {
        var p = Pl("define d() {\n wait 1s\n wait 2s\n}\nscene \"s\" {\n together {\n  use d()\n  wait 2.5s\n }\n}");
        Assert.Equal(new Estimate(3, 3), p.Duration);
    }

    [Fact]
    public void Example_plan_is_reasonable()
    {
        var r = StageChecker.CheckFile(RepoPaths.Example("clockt-merge-and-drag.stage"), new PhysicalFileSystem());
        var p = Planner.Build(r);
        Assert.Empty(p.Diagnostics);
        Assert.InRange(p.Duration.Lo, 20, 60);
        Assert.True(p.Walk().Single(n => n.Kind == PlanNodeKind.Scene && n.Hidden).Statement is not null);
        Assert.Equal(8, p.Root.Children.Count);
    }
}
