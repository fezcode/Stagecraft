using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Registry;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Xunit;

public class StatementBinderTests
{
    internal static (BoundStatement? s, DiagnosticBag d) B(string line, Ctx ctx = Ctx.Action)
    {
        var parsed = StageParser.Parse(line, "t.stage");
        Assert.False(parsed.HasErrors, string.Join("\n", parsed.Diagnostics.Select(x => x.Format())));
        var bag = new DiagnosticBag("t.stage");
        var bind = new BindContext(bag) { RoleNames = NameSets.Roles.Names };
        return (StatementBinder.Bind(parsed.Script.Statements[0], ctx, bind, StatementRegistry.Default), bag);
    }

    [Fact]
    public void Drag_binds_options_and_duration()
    {
        var (s, d) = B("drag to tab:\"api\".middle 0.9s pause-after 800ms");
        Assert.Empty(d);
        Assert.Equal("drag", s!.Verb);
        Assert.Equal(0.9, s.Values.Get<double>("duration"), 9);
        Assert.Equal(0.8, s.Values.Get<double>("pause-after"), 9);
        Assert.IsType<AnchoredTarget>(s.Values.Get<TargetExpr>("to"));
    }

    [Fact]
    public void Bare_number_duration_offers_a_fix()
    {
        var (_, d) = B("drag to (1, 2) 0.9");
        var diag = d.Single();
        Assert.Equal(DiagnosticCodes.DurationNeedsUnit, diag.Code);
        Assert.Equal("0.9s", diag.Fixes.Single().NewText);
    }

    [Fact]
    public void Unknown_option_suggests()
    {
        var (_, d) = B("drag to (1, 2) pause-afer 1s");
        Assert.Contains("did you mean `pause-after`", d.First().Message);
    }

    [Fact]
    public void Missing_required_option()
    {
        var (_, d) = B("move 1s");
        Assert.Equal(DiagnosticCodes.MissingArgument, d.Single().Code);
    }

    [Fact]
    public void Duplicate_option()
    {
        Assert.Equal(DiagnosticCodes.DuplicateOption, B("drag to (1, 2) to (3, 4)").d.Single().Code);
    }

    [Fact]
    public void Unknown_verb_suggests_and_context_errors()
    {
        Assert.Contains("did you mean `drag`", B("darg to (1,2)").d.Single().Message);
        Assert.Equal(DiagnosticCodes.NotAllowedHere, B("attach").d.Single().Code);          // target-body only
        Assert.Equal(DiagnosticCodes.NotAllowedHere, B("canvas 1920x1080", Ctx.Action).d.Single().Code);
    }

    [Fact]
    public void Keys_and_type()
    {
        var (k, d) = B("keys ctrl+shift+p escape gap 200ms show");
        Assert.Empty(d);
        Assert.Equal(["ctrl+shift+p", "escape"], k!.Values.Get<IReadOnlyList<KeyChord>>("chords").Select(c => c.Canonical));
        Assert.True(k.Values.Get<bool>("show"));

        var (t, d2) = B("type secret \"hunter2\" 60ms/char");
        Assert.Empty(d2);
        Assert.True(t!.Values.Get<bool>("secret"));
        Assert.Equal(0.06, t.Values.Get<Rate>("rate").SecondsPerUnit, 9);
    }

    [Fact]
    public void Forbidden_chord()
    {
        Assert.Equal(DiagnosticCodes.ForbiddenChord, B("keys ctrl+alt+delete").d.Single().Code);
    }

    [Fact]
    public void Sub_verbs()
    {
        var (w, d) = B("wait until ui:\"x\" visible timeout 5s");
        Assert.Empty(d);
        Assert.Equal("wait until", w!.Verb);
        Assert.Equal(5, w.Values.Get<double>("timeout"));
        Assert.Equal("wait", B("wait 2s").s!.Verb);
    }

    [Fact]
    public void Target_body_statements()
    {
        Assert.Empty(B("window title ~ \"^clockt\" process \"clockt.exe\"", Ctx.Target).d);
        var (p, d) = B("place on monitor 2 at (480, 213) size 1600x960", Ctx.Target);
        Assert.Empty(d);
        Assert.Equal(2, p!.Values.Get<MonitorRef>("on").Index);
        Assert.Empty(B("ready when ui:\"New Terminal\" visible timeout 20s", Ctx.Target).d);
        Assert.Empty(B("close on finish", Ctx.Target).d);
        Assert.Empty(B("env CLOCKT_HOME = \"{take}/home\"", Ctx.Target).d);
        Assert.Empty(B("launch r\"D:\\x.exe\" cwd r\"D:\\demo\"", Ctx.Target).d);
    }

    [Fact]
    public void Scroll_and_universal_options()
    {
        var (s, d) = B("scroll ui:\"List\" down 3 as \"scroll list\" note \"slow\"");
        Assert.Empty(d);
        Assert.Equal("down", s!.Values.Get<string>("direction"));
        Assert.Equal("scroll list", s.Label);
    }

    [Fact]
    public void Block_rules()
    {
        Assert.Equal(DiagnosticCodes.BlockRule, B("together").d.Single().Code);
        Assert.Equal(DiagnosticCodes.BlockRule, B("wait 1s { wait 1s }").d.Single().Code);
    }

    [Fact]
    public void Wrong_word_value_suggests()
    {
        Assert.Contains("did you mean `straight`", B("move to (1, 1) path straigt").d.Single().Message);
    }
}
