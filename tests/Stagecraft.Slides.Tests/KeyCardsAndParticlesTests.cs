using Stagecraft.Render.Themes;
using Stagecraft.Slides.Animations;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Rendering;
using Stagecraft.Slides.Rendering.Layouts;
using Stagecraft.Slides.Theming;
using Xunit;

namespace Stagecraft.Slides.Tests;

/// <summary>The <c>cards</c> key-point layout, the <c>swoop</c> entrance and the fast particle background styles.</summary>
public sealed class KeyCardsAndParticlesTests
{
    const string ThreeCards = """
        slide cards 4s {
          title "Three reasons"
          group { icon lucide:"zap" ; title "Fast." ; body "Opens in under a second." }
          group { icon lucide:"shield-check" ; title "Private." ; body "Nothing leaves your machine." }
          group { icon lucide:"heart" ; label "Always" ; title "Free." ; body "No account, no trial, no ads." }
        }
        """;

    static SlideScene Build(SlideDefinition slide, int w = 1920, int h = 1080) =>
        SlideLayouts.Build(slide, SlideTheme.For(RenderTheme.Resolve("midnight"), w, h));

    [Fact]
    public void Cards_PlaceOneEqualCardPerGroupInARow()
    {
        var scene = Build(TestScripts.Slide(ThreeCards));
        Assert.Empty(scene.Warnings);
        var cards = scene.Nodes.Where(n => n.Kind == SlideNodeKind.Card).ToList();
        Assert.Equal(3, cards.Count);
        Assert.All(cards, c => Assert.Equal("keycard", c.Target.Role));
        Assert.All(cards, c => Assert.Equal(cards[0].Rect.Height, c.Rect.Height, 1));
        Assert.All(cards, c => Assert.Equal(cards[0].Rect.Top, c.Rect.Top, 1));
        for (var i = 1; i < cards.Count; i++) Assert.True(cards[i].Rect.Left > cards[i - 1].Rect.Right, "cards overlap");
        Assert.Contains(scene.Nodes, n => n.Kind == SlideNodeKind.Text && n.Text == "Always");
        // Every card's text stays inside its card.
        foreach (var text in scene.Nodes.Where(n => n.Kind == SlideNodeKind.Text && n.Target.Role == "keycard"))
        {
            Assert.Contains(cards, c => c.Rect.Contains(text.Rect));
        }
    }

    [Fact]
    public void Cards_StackOnPortraitCanvases()
    {
        var scene = Build(TestScripts.Slide(ThreeCards), 1080, 1920);
        var cards = scene.Nodes.Where(n => n.Kind == SlideNodeKind.Card).OrderBy(n => n.Rect.Top).ToList();
        Assert.Equal(3, cards.Count);
        for (var i = 1; i < cards.Count; i++) Assert.True(cards[i].Rect.Top > cards[i - 1].Rect.Bottom, "cards overlap");
    }

    [Fact]
    public void Cards_KeepAtMostFourAndSayWhy()
    {
        var groups = string.Join("\n", Enumerable.Range(1, 5).Select(i => $"group {{ title \"Card {i}\" }}"));
        var scene = Build(TestScripts.Slide($"slide cards 3s {{\n{groups}\n}}"));
        Assert.Equal(CardsLayout.MaxCards, scene.Nodes.Count(n => n.Kind == SlideNodeKind.Card));
        Assert.Contains(scene.Warnings, w => w.Contains("showing the first 4", StringComparison.Ordinal));
    }

    [Fact]
    public void Cards_SwoopInOneAfterAnother_AndAnimateCardsStillTargetsThem()
    {
        var slide = TestScripts.Slide(ThreeCards);
        var target = AnimationTarget.Of("keycard", null, "card", "cards");
        var first = SlideAnimationEngine.SettledTime(slide, target, new StaggerIndex(Item: 0));
        var third = SlideAnimationEngine.SettledTime(slide, target, new StaggerIndex(Item: 2));
        Assert.True(third > first, "later cards should settle later");
        Assert.Contains(SlideAnimationEngine.DefaultEntrances("keycard"), r => r.Kind == "swoop");

        var custom = TestScripts.Slide(ThreeCards.Replace("title \"Three reasons\"", "title \"Three reasons\"\n  animate cards pop 300ms", StringComparison.Ordinal));
        Assert.Equal(0.3, SlideAnimationEngine.SettledTime(custom, target, new StaggerIndex(Item: 0)), 2);
    }

    [Theory]
    [InlineData("warp")]
    [InlineData("sparks")]
    [InlineData("burst")]
    [InlineData("constellation")]
    [InlineData("comets")]
    public void ParticleStyles_ParseAnimateAndStayDeterministic(string style)
    {
        var slide = TestScripts.Slide($"slide hero 3s {{\n  title \"Hi\"\n  background particles {style} count 60 speed 1.5\n}}");
        Assert.Equal(style, slide.Background.AnimationMode);
        Assert.Equal(60, slide.Background.ParticleCount);
        Assert.Equal(1.5, slide.Background.Speed);

        var theme = RenderTheme.Resolve("midnight");
        var bare = slide with { Elements = [] };
        var a = SlideCompositor.RenderSlideToFrame(bare, 640, 360, 0.4, theme);
        var again = SlideCompositor.RenderSlideToFrame(bare, 640, 360, 0.4, theme);
        var later = SlideCompositor.RenderSlideToFrame(bare, 640, 360, 0.9, theme);
        var plain = SlideCompositor.RenderSlideToFrame(bare with { Background = new SlideBackgroundSpec("auto") }, 640, 360, 0.4, theme);
        Assert.Equal(a.BgraPixels, again.BgraPixels);
        Assert.NotEqual(a.BgraPixels, later.BgraPixels);
        Assert.NotEqual(a.BgraPixels, plain.BgraPixels);
    }

    [Fact]
    public void PlainParticles_KeepTheOriginalDrift()
    {
        var slide = TestScripts.Slide("slide hero 3s {\n  title \"Hi\"\n  background particles\n}");
        Assert.Null(slide.Background.AnimationMode);
        Assert.Contains("drift", Procedural.ParticleStyles);
    }
}
