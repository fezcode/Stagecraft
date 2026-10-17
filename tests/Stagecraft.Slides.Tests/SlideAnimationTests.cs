using Stagecraft.Slides.Animations;
using Stagecraft.Slides.Model;
using Xunit;

namespace Stagecraft.Slides.Tests;

public sealed class SlideAnimationTests
{
    [Theory]
    [InlineData("linear", 0.25, 0.25)]
    [InlineData("ease-in", 0.5, 0.125)]
    [InlineData("ease-out", 0.5, 0.875)]
    [InlineData("ease-in-out", 0.25, 0.0625)]
    [InlineData("ease-in-out", 0.75, 0.9375)]
    [InlineData("smoothstep", 0.25, 0.15625)]
    public void Easings_MatchTheLanguageCurves(string name, double t, double expected)
    {
        Assert.Equal(expected, SlideEasing.Evaluate(name, t), 6);
    }

    [Fact]
    public void ExpoAndBackOut_HaveTheirShapes()
    {
        Assert.Equal(1.0 - Math.Pow(2, -5), SlideEasing.Evaluate("expo-out", 0.5), 9);
        Assert.True(Enumerable.Range(1, 99).Any(i => SlideEasing.Evaluate("back-out", i / 100.0) > 1.0), "back-out overshoots");
    }

    [Fact]
    public void Spring_StartsAtZero_EndsAtOne_AndOvershootsWhenUnderdamped()
    {
        Assert.True(SlideEasing.IsKnown("spring(170,26)"));
        Assert.Equal(0, SlideEasing.Evaluate("spring(170, 26)", 0, 0.8), 9);
        Assert.Equal(1, SlideEasing.Evaluate("spring(170, 26)", 1, 0.8), 9);
        var bouncy = Enumerable.Range(1, 99).Select(i => SlideEasing.Evaluate("spring(300,8)", i / 100.0, 1.0)).ToList();
        Assert.True(bouncy.Max() > 1.05);
        var stiff = Enumerable.Range(1, 99).Select(i => SlideEasing.Evaluate("spring(100,40)", i / 100.0, 1.0)).ToList();
        Assert.True(stiff.Max() <= 1.0 + 1e-9, "overdamped never overshoots");
    }

    static SlideDefinition With(params SlideAnimationRule[] rules) => new() { Layout = "hero", DurationSeconds = 4, Animations = rules };

    [Fact]
    public void Rise_StartsHiddenAndBelow_EndsAtRest()
    {
        var slide = With(new SlideAnimationRule("title", "rise", 0.6, 0.2, Easing: "linear"));
        var target = AnimationTarget.Of("title");
        var before = SlideAnimationEngine.Evaluate(slide, target, 0.1, 4, default);
        Assert.Equal(0f, before.Opacity);
        Assert.True(before.OffsetY > 30);
        var settled = SlideAnimationEngine.Evaluate(slide, target, 1.0, 4, default);
        Assert.Equal((1f, 0f, 0f), (settled.Opacity, settled.OffsetY, settled.BlurSigma));
    }

    [Fact]
    public void MultipleRules_Combine()
    {
        var slide = With(
            new SlideAnimationRule("title", "slide-left", 1.0, Easing: "linear"),
            new SlideAnimationRule("title", "rise", 1.0, Easing: "linear"));
        var mid = SlideAnimationEngine.Evaluate(slide, AnimationTarget.Of("title"), 0.5, 4, default);
        Assert.True(mid.OffsetX > 0 && mid.OffsetY > 0, "both offsets apply");
    }

    [Fact]
    public void WordStagger_DelaysLaterWords()
    {
        var slide = With(new SlideAnimationRule("title", "fade", 0.4, 0, "words", 0.1, "linear"));
        var target = AnimationTarget.Of("title");
        var first = SlideAnimationEngine.Evaluate(slide, target, 0.2, 4, new StaggerIndex(Word: 0));
        var third = SlideAnimationEngine.Evaluate(slide, target, 0.2, 4, new StaggerIndex(Word: 2));
        Assert.Equal(0.5f, first.Opacity, 3);
        Assert.Equal(0f, third.Opacity, 3);
        Assert.Equal("words", SlideAnimationEngine.TextStagger(slide, target));
    }

    [Fact]
    public void Exit_MirrorsTheEntrance_AndEndsHidden()
    {
        var slide = With(new SlideAnimationRule("title", "slide-left", 0.5, Easing: "linear") { Phase = AnimationPhase.Exit });
        var target = AnimationTarget.Of("title");
        var leaving = SlideAnimationEngine.Evaluate(slide, target, 3.75, 4, default);
        Assert.True(leaving.OffsetX > 30, "slides back out the way it came");
        Assert.True(SlideAnimationEngine.Evaluate(slide, target, 3.999, 4, default).Opacity < 0.02f);
        Assert.Equal(1f, SlideAnimationEngine.Evaluate(slide, target, 3.999, 4, default, suppressExit: true).Opacity);
    }

    [Fact]
    public void AutoExit_FadesOverTheLast250ms()
    {
        var target = AnimationTarget.Of("subtitle");
        var slide = With();
        Assert.Equal(1f, SlideAnimationEngine.Evaluate(slide, target, 3.70, 4, default).Opacity);
        var fading = SlideAnimationEngine.Evaluate(slide, target, 3.90, 4, default).Opacity;
        Assert.True(fading is > 0f and < 1f);
    }

    [Fact]
    public void Emphasis_ShineSweeps_GlowPeaks_HighlightHolds()
    {
        var slide = With(
            new SlideAnimationRule("title", "shine", 1.0, 1.0, Easing: "linear") { Phase = AnimationPhase.Emphasis },
            new SlideAnimationRule("title", "glow", 1.0, 1.0, Easing: "linear") { Phase = AnimationPhase.Emphasis },
            new SlideAnimationRule("title", "highlight", 0.5, 2.0, Easing: "linear") { Phase = AnimationPhase.Emphasis });
        var target = AnimationTarget.Of("title");
        var mid = SlideAnimationEngine.Evaluate(slide, target, 1.5, 4, default);
        Assert.Equal(0.5f, mid.ShineProgress, 3);
        Assert.True(mid.Glow > 0.5f);
        var after = SlideAnimationEngine.Evaluate(slide, target, 3.0, 4, default);
        Assert.Equal(0f, after.ShineProgress);
        Assert.Equal(1f, after.HighlightSweepProgress);
    }

    [Fact]
    public void SettledTime_CoversTheLastStaggeredItem()
    {
        var slide = With(new SlideAnimationRule("bullets", "rise", 0.5, 0.2, "items", 0.3));
        var settled = SlideAnimationEngine.SettledTime(slide, AnimationTarget.Of("bullet", null, "bullets"), new StaggerIndex(Item: 4));
        Assert.Equal(0.2 + 4 * 0.3 + 0.5, settled, 6);
    }

    [Theory]
    [InlineData("100%", 0.5, 0, "50%")]
    [InlineData("$1,200", 0.5, 0, "$600")]
    [InlineData("2.5x faster", 0.5, 0, "1.3x faster")]
    [InlineData("0", 0.5, 10, "5")]
    public void CountUp_KeepsAffixesAndDecimals(string raw, double f, double from, string expected)
    {
        Assert.Equal(expected, SlideAnimationEngine.FormatCountUpStat(raw, f, from));
    }
}
