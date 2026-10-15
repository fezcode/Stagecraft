using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Registry;
using Stagecraft.Lang.Semantics;
using Xunit;

public class RenderCatalogTests
{
    static DiagnosticBag D(string line, Ctx ctx = Ctx.Action) => StatementBinderTests.B(line, ctx).d;

    [Theory]
    [InlineData("cursor arrow-modern size 1.15 tilt on ripple on")]
    [InlineData("cursor custom \"c.svg\" hotspot (2, 2)")]
    [InlineData("cursor hide 200ms fade")]
    [InlineData("cursor arrow-classic tilt full hide-when-idle off")]
    [InlineData("zoom to pane:\"worker\".header 1.5x 0.8s")]
    [InlineData("zoom pane:\"worker\".header 1.4x")]
    [InlineData("zoom to rect(ui:\"x\") padded 24 fit")]
    [InlineData("zoom out 0.7s")]
    [InlineData("zoom by 2x around cursor 1s")]
    [InlineData("follow cursor 1.5x deadzone 20% lag 250ms")]
    [InlineData("follow off")]
    [InlineData("pan to @a 1s")]
    [InlineData("shake 6px 300ms")]
    [InlineData("caption \"drop on the middle\" 2.4s style lower-third")]
    [InlineData("caption \"x\" at top")]
    [InlineData("callout \"half lights up\" pointing pane:\"api\".bottom 2s")]
    [InlineData("keycast on show-mouse on")]
    [InlineData("title-card \"Hello\" subtitle \"world\" 2s")]
    [InlineData("highlight pane:\"worker\" 1.2s style glow")]
    [InlineData("spotlight ui:\"x\" 1s dim 60%")]
    [InlineData("redact rect(ui:\"Sidebar\") style pixelate scene sensitive")]
    [InlineData("blur window 2s radius 12")]
    [InlineData("magnify ui:\"x\" 2x radius 120")]
    [InlineData("annotate arrow from @a to @b 1s style hand-drawn")]
    [InlineData("annotate circle ui:\"x\"")]
    [InlineData("transition dip-to-color #000000 0.5s")]
    [InlineData("effect frame rounded 14 shadow soft padding 6%")]
    [InlineData("chapter \"Intro\"")]
    [InlineData("beat \"poster\"")]
    [InlineData("cut 2s")]
    [InlineData("speed-ramp 4x 3s")]
    [InlineData("deck \"intro.deck.stage\"")]
    [InlineData("slide feature 3s over position bottom height 30%")]
    [InlineData("slide hero \"Merge tabs\" 3s")]
    [InlineData("slide title 2s")]
    [InlineData("confetti at ui:\"Done\"")]
    public void Valid_directives_bind_cleanly(string line)
    {
        var d = D(line);
        Assert.True(d.Count == 0, string.Join("\n", d.Select(x => x.Format())));
    }

    [Fact]
    public void Zoom_without_to_is_zoom_to()
    {
        var (s, _) = StatementBinderTests.B("zoom pane:\"worker\".header 1.4x");
        Assert.Equal("zoom to", s!.Verb);
        Assert.IsType<TargetRect>(s.Values.Get<RectExpr>("rect"));
        Assert.Equal(1.4, s.Values.Get<double>("scale"), 9);
    }

    [Fact]
    public void Unknown_cursor_style_suggests()
    {
        var diag = D("cursor arrow-modrn").Single();
        Assert.Equal(DiagnosticCodes.UnknownName, diag.Code);
        Assert.Contains("did you mean `arrow-modern`", diag.Message);
    }

    [Fact]
    public void Unknown_layout_and_transition()
    {
        Assert.Contains("did you mean `feature`", D("slide featur 3s").Single().Message);
        Assert.Contains("did you mean `fade`", D("transition fdae").Single().Message);
    }

    [Theory]
    [InlineData("kicker \"clockt 0.5.27\"")]
    [InlineData("background mesh accent ink animate drift")]
    [InlineData("animate title rise 600ms stagger words 60ms")]
    [InlineData("icon lucide:\"git-merge\"")]
    [InlineData("bullets [ \"a\", \"b\" ]")]
    [InlineData("stat \"0\" label \"shells restarted\"")]
    [InlineData("media frame at take 6.2s crop rect(ui:\"api\") rounded 12 shadow soft")]
    [InlineData("chip keys:\"ctrl+shift+p\" label \"Merge This Tab Into…\"")]
    public void Slide_elements_bind_in_slide_context(string line)
    {
        var d = D(line, Ctx.Slide);
        Assert.True(d.Count == 0, string.Join("\n", d.Select(x => x.Format())));
    }

    [Fact]
    public void Unknown_slide_element_suggests() =>
        Assert.Contains("did you mean `bullets`", D("bulets [ \"a\" ]", Ctx.Slide).Single().Message);

    [Fact]
    public void Hints_know_render_options() => Assert.True(StatementRegistry.Default.IsOptionOf("caption", "style"));
}
