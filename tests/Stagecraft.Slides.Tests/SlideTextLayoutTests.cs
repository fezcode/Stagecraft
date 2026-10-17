using SkiaSharp;
using Stagecraft.Render.Text;
using Stagecraft.Slides.Text;
using Xunit;

namespace Stagecraft.Slides.Tests;

public sealed class SlideTextLayoutTests
{
    static SlideTextStyle Body(float size = 32) => new(FontRole.Ui, 400, size, SKColors.White);

    [Fact]
    public void UsesBundledInter()
    {
        Assert.True(FontLibrary.IsBundled(Body().Typeface));
    }

    [Fact]
    public void WrapsToWidth_WithoutShrinking()
    {
        var warnings = new List<string>();
        var block = SlideTextLayout.Layout("Drop a tab on the middle of another tab to merge them", Body(), 400, warnings: warnings);
        Assert.True(block.Lines.Count >= 2);
        Assert.All(block.Lines, l => Assert.True(l.Width <= 400.5f));
        Assert.False(block.Shrunk);
        Assert.Empty(warnings);
        Assert.Equal(12, block.WordCount);
    }

    [Fact]
    public void Balance_EvensOutTitleLines()
    {
        const string title = "Merge tabs and move panes without restarting a single shell";
        var greedy = SlideTextLayout.Layout(title, Body(48), 900);
        var balanced = SlideTextLayout.Layout(title, Body(48) with { Balance = true }, 900);
        Assert.Equal(greedy.Lines.Count, balanced.Lines.Count);
        var spread = (SlideTextBlock b) => b.Lines.Max(l => l.Width) - b.Lines.Min(l => l.Width);
        Assert.True(spread(balanced) < spread(greedy), $"{spread(balanced)} vs {spread(greedy)}");
    }

    [Fact]
    public void Overflow_AutoShrinksWithWarning_ThenTruncates()
    {
        var warnings = new List<string>();
        var style = Body(48) with { MaxLines = 2 };
        var shrunk = SlideTextLayout.Layout("A rather long headline that wants three lines here", style, 500, warnings: warnings, context: "hero title");
        Assert.True(shrunk.Shrunk);
        Assert.True(shrunk.Lines.Count <= 2);
        Assert.Contains(warnings, w => w.Contains("auto-shrunk", StringComparison.Ordinal) && w.Contains("hero title", StringComparison.Ordinal));

        warnings.Clear();
        var truncated = SlideTextLayout.Layout(string.Join(' ', Enumerable.Repeat("overflowing", 40)), style, 300, 120, warnings);
        Assert.True(truncated.Overflowed);
        Assert.EndsWith("…", truncated.Lines[^1].Words[^1].Text, StringComparison.Ordinal);
        Assert.Contains(warnings, w => w.Contains("truncated", StringComparison.Ordinal));
    }

    [Fact]
    public void Tracking_And_Kerning_AffectWidth()
    {
        var plain = SlideTextLayout.MeasureWidth("STAGECRAFT", Body());
        var tracked = SlideTextLayout.MeasureWidth("STAGECRAFT", Body() with { Tracking = 0.14f });
        Assert.True(tracked > plain + 32 * 0.14f * 8);

        // HarfBuzz applies Inter's kerning: "AV" is narrower than "A" + "V".
        var av = SlideTextLayout.MeasureWidth("AV", Body(100));
        var a = SlideTextLayout.MeasureWidth("A", Body(100));
        var v = SlideTextLayout.MeasureWidth("V", Body(100));
        Assert.True(av < a + v - 1, $"{av} vs {a + v}");
    }

    [Fact]
    public void HardLineBreaks_StartNewLines()
    {
        var block = SlideTextLayout.Layout("one\ntwo\nthree", Body(), 1000);
        Assert.Equal(3, block.Lines.Count);
        Assert.True(block.Lines[1].Baseline > block.Lines[0].Baseline);
    }

    [Fact]
    public void RightToLeft_ReversesWordOrderAndAlignsRight()
    {
        var block = SlideTextLayout.Layout("שלום עולם", Body(), 600);
        var line = Assert.Single(block.Lines);
        Assert.Equal("עולם", line.Words[0].Text); // visual left-most is the logical last word
        Assert.Equal(1, line.Words[0].WordIndex);
        Assert.True(line.Words[^1].X + line.Words[^1].Width > 590);
        Assert.All(line.Words, w => Assert.DoesNotContain((ushort)0, w.Run.Glyphs));
    }

    [Fact]
    public void Uppercase_AppliesToKicker()
    {
        var block = SlideTextLayout.Layout("clockt 0.5.27", Body() with { Uppercase = true }, 1000);
        Assert.Equal("CLOCKT", block.Lines[0].Words[0].Text);
    }
}
