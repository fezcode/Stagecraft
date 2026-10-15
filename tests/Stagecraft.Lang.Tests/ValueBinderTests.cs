using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Xunit;

public class ValueBinderTests
{
    internal static (TermCursor cursor, BindContext ctx) Cur(string termsText)
    {
        var parsed = StageParser.Parse("x " + termsText, "t.stage");
        Assert.False(parsed.HasErrors, string.Join("\n", parsed.Diagnostics.Select(d => d.Format())));
        var ctx = new BindContext(new DiagnosticBag("t.stage"), fps: 50)
        { RoleNames = new HashSet<string>(["button", "tab", "item", "menu", "pane", "field", "ui", "window"]) };
        return (new TermCursor(parsed.Script.Statements[0].Terms), ctx);
    }

    [Theory]
    [InlineData("600ms", 0.6)]
    [InlineData("1.5m", 90)]
    [InlineData("25f", 0.5)]
    public void Durations(string text, double seconds)
    {
        var (c, ctx) = Cur(text);
        Assert.True(ValueBinder.TryDuration(c, ctx, out var s));
        Assert.Equal(seconds, s, 9);
        Assert.True(c.AtEnd);
    }

    [Fact]
    public void Bare_number_is_not_a_duration()
    {
        var (c, ctx) = Cur("0.9");
        Assert.False(ValueBinder.TryDuration(c, ctx, out _));
        Assert.Equal(0, c.Position);
    }

    [Fact]
    public void Anchored_role_selector()
    {
        var (c, ctx) = Cur("tab:\"api\".middle");
        Assert.True(ValueBinder.TryTarget(c, ctx, out var t));
        var a = Assert.IsType<AnchoredTarget>(t);
        Assert.Equal("middle", a.Anchor.Name);
        var sel = Assert.IsType<SimpleSelector>(Assert.IsType<SelectorTarget>(a.Inner).Selector);
        Assert.Equal("tab", sel.Kind);
        Assert.Equal("api", Assert.IsType<ExactName>(sel.Name).Text.ConstantText);
    }

    [Fact]
    public void Points_offsets_and_between()
    {
        var (c, ctx) = Cur("(50%, 12dp)");
        Assert.True(ValueBinder.TryTarget(c, ctx, out var p));
        Assert.Equal(new WindowPointTarget(new Coord(50, CoordUnit.Percent), new Coord(12, CoordUnit.Dp)), p);

        (c, ctx) = Cur("@a - (0, 4dp)");
        Assert.True(ValueBinder.TryTarget(c, ctx, out var o));
        Assert.Equal(new Coord(-4, CoordUnit.Dp), Assert.IsType<OffsetTarget>(o).Dy);

        (c, ctx) = Cur("between(@a, @b) at 0.3");
        Assert.True(ValueBinder.TryTarget(c, ctx, out var b));
        Assert.Equal(0.3, Assert.IsType<BetweenTarget>(b).Fraction);
        Assert.True(c.AtEnd);
    }

    [Fact]
    public void Anchor_arguments()
    {
        var (c, ctx) = Cur("ui:\"x\".at(0.3, 0.9)");
        Assert.True(ValueBinder.TryTarget(c, ctx, out var t));
        Assert.Equal([0.3, 0.9], Assert.IsType<AnchoredTarget>(t).Anchor.Fractions);

        (c, ctx) = Cur("ui:\"x\".bottom(25%)");
        Assert.True(ValueBinder.TryTarget(c, ctx, out t));
        Assert.Equal(new Coord(25, CoordUnit.Percent), Assert.IsType<AnchoredTarget>(t).Anchor.Inset);
    }

    [Fact]
    public void Screen_point_warns()
    {
        var (c, ctx) = Cur("screen(4320, 500)");
        Assert.True(ValueBinder.TryTarget(c, ctx, out var t));
        Assert.IsType<ScreenPointTarget>(t);
        Assert.Equal(DiagnosticCodes.ScreenCoordinates, ctx.Diagnostics.Single().Code);
    }

    [Fact]
    public void Unknown_role_and_bad_regex_are_errors()
    {
        var (c, ctx) = Cur("tabb:\"x\"");
        Assert.True(ValueBinder.TryTarget(c, ctx, out _));
        Assert.Contains("did you mean `tab`", ctx.Diagnostics.Single().Message);

        (c, ctx) = Cur("ui:~\"([\"");
        Assert.True(ValueBinder.TryTarget(c, ctx, out _));
        Assert.Equal(DiagnosticCodes.InvalidRegex, ctx.Diagnostics.Single().Code);
    }

    [Fact]
    public void Attribute_selectors_and_chains()
    {
        var (c, ctx) = Cur("ui[type=Button, name=\"Close\"] #2");
        Assert.True(ValueBinder.TryTarget(c, ctx, out var t));
        var s = Assert.IsType<SimpleSelector>(Assert.IsType<SelectorTarget>(t).Selector);
        Assert.Equal(2, s.Index);
        Assert.Equal(["name", "type"], s.Attributes.Keys.Order());

        (c, ctx) = Cur("ui:\"Workspaces\" >> ui:\"api\"");
        Assert.True(ValueBinder.TryTarget(c, ctx, out t));
        Assert.True(Assert.IsType<ChainSelector>(Assert.IsType<SelectorTarget>(t).Selector).DirectChild);

        (c, ctx) = Cur("ui[colour=\"x\"]");
        Assert.True(ValueBinder.TryTarget(c, ctx, out _));
        Assert.Equal(DiagnosticCodes.UnknownOption, ctx.Diagnostics.Single().Code);
    }

    [Fact]
    public void Non_targets_are_rejected_without_consuming()
    {
        var (c, ctx) = Cur("2s");
        Assert.False(ValueBinder.TryTarget(c, ctx, out _));
        Assert.Equal(0, c.Position);
        Assert.Empty(ctx.Diagnostics);
    }

    [Fact]
    public void Rects_with_padding_and_union()
    {
        var (c, ctx) = Cur("rect(ui:\"x\") padded 24");
        Assert.True(ValueBinder.TryRect(c, ctx, out var r));
        Assert.Equal(24, Assert.IsType<PaddedRect>(r).Padding);

        (c, ctx) = Cur("union(@a, @b)");
        Assert.True(ValueBinder.TryRect(c, ctx, out var u));
        Assert.Equal(2, Assert.IsType<UnionRect>(u).Parts.Count);

        (c, ctx) = Cur("rect((0, 0), 400x300)");
        Assert.True(ValueBinder.TryRect(c, ctx, out var l));
        Assert.Equal(400, Assert.IsType<LiteralRect>(l).Width);

        (c, ctx) = Cur("window");
        Assert.True(ValueBinder.TryRect(c, ctx, out var w));
        Assert.IsType<WindowRect>(w);
    }

    [Fact]
    public void Monitors()
    {
        var (c, _) = Cur("monitor 2");
        Assert.True(ValueBinder.TryMonitor(c, out var m));
        Assert.Equal(2, m!.Index);
        (c, _) = Cur("monitor primary");
        Assert.True(ValueBinder.TryMonitor(c, out m));
        Assert.True(m!.Primary);
        (c, _) = Cur("r\"\\\\.\\DISPLAY2\"");
        Assert.True(ValueBinder.TryMonitor(c, out m));
        Assert.Equal("\\\\.\\DISPLAY2", m!.Device);
    }

    [Fact]
    public void Chords_report_bad_keys()
    {
        var parsed = StageParser.Parse("keys ctrl+foo", "t.stage");
        var ctx = new BindContext(new DiagnosticBag("t.stage"));
        var term = new ChordTerm("ctrl+foo", parsed.Script.Statements[0].Terms[0].Span);
        Assert.True(ValueBinder.TryChord(term, ctx, out var chord));
        Assert.Null(chord);
        Assert.Equal(DiagnosticCodes.UnknownKey, ctx.Diagnostics.Single().Code);
    }
}
