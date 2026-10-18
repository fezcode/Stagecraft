using SkiaSharp;
using Stagecraft.Render.Text;

namespace Stagecraft.Slides.Text;

public enum SlideTextAlign
{
    Left,
    Center,
    Right,
}

/// <summary>Typography for one text role: bundled face, size, line height (× size), tracking (em), case, colour, alignment.</summary>
public sealed record SlideTextStyle(FontRole Role, int Weight, float Size, SKColor Color)
{
    public float LineHeight { get; init; } = 1.25f;

    /// <summary>Letter spacing in em (−0.03 = tight display, +0.14 = airy uppercase kicker).</summary>
    public float Tracking { get; init; }

    public bool Uppercase { get; init; }
    public SlideTextAlign Align { get; init; } = SlideTextAlign.Left;

    /// <summary>0 = unlimited.</summary>
    public int MaxLines { get; init; }

    /// <summary>Smallest auto-shrink factor before the text is truncated with an ellipsis.</summary>
    public float MinScale { get; init; } = 0.6f;

    /// <summary>Balance line lengths (titles), instead of filling greedily.</summary>
    public bool Balance { get; init; }

    public SKTypeface Typeface => FontLibrary.Get(Role, Weight);
}

public sealed record LaidOutWord(string Text, float X, float Width, int WordIndex, int CharStart, ShapedRun Run);

public sealed record LaidOutLine(IReadOnlyList<LaidOutWord> Words, float Width, float Baseline, int LineIndex);

/// <summary>Text broken into lines of shaped words, positioned inside a box of <see cref="BoxWidth"/> (origin top-left).</summary>
public sealed record SlideTextBlock(
    IReadOnlyList<LaidOutLine> Lines,
    float BoxWidth,
    float Height,
    float FontSize,
    float Scale,
    bool Overflowed,
    SlideTextStyle Style)
{
    public int WordCount => Lines.Sum(l => l.Words.Count);
    public int CharCount => Lines.Sum(l => l.Words.Sum(w => w.Text.Length));
    public float MaxLineWidth => Lines.Count == 0 ? 0 : Lines.Max(l => l.Width);
    public bool Shrunk => Scale < 0.999f;
}

/// <summary>
/// Slide text layout (spec 04 §10): word wrapping, balanced title breaks, hard line breaks, auto-shrink down to the style's
/// minimum (reported as a warning) and ellipsis truncation, letter-spacing per role, and basic right-to-left lines.
/// </summary>
public static class SlideTextLayout
{
    public static SlideTextBlock Layout(
        string text,
        SlideTextStyle style,
        float maxWidth,
        float maxHeight = float.PositiveInfinity,
        List<string>? warnings = null,
        string? context = null)
    {
        ArgumentNullException.ThrowIfNull(style);
        var source = style.Uppercase ? (text ?? "").ToUpperInvariant() : text ?? "";
        maxWidth = Math.Max(1f, maxWidth);

        var scale = 1f;
        SlideTextBlock block;
        while (true)
        {
            block = Build(source, style, style.Size * scale, maxWidth, scale);
            if (Fits(block, style, maxWidth, maxHeight) || scale <= style.MinScale + 1e-3f) break;
            scale = Math.Max(style.MinScale, scale * 0.94f);
        }

        if (!Fits(block, style, maxWidth, maxHeight))
        {
            block = Truncate(block, style, maxWidth, maxHeight);
            warnings?.Add($"{context ?? "text"}: \"{Clip(source)}\" does not fit even at {style.MinScale:P0}; truncated.");
        }
        else if (block.Shrunk)
        {
            warnings?.Add($"{context ?? "text"}: \"{Clip(source)}\" auto-shrunk to {block.Scale:P0} to fit.");
        }
        return block;
    }

    /// <summary>Natural single-line width (no wrapping), e.g. to size a chip.</summary>
    public static float MeasureWidth(string text, SlideTextStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        var block = Build(style.Uppercase ? text.ToUpperInvariant() : text, style with { Balance = false }, style.Size, float.PositiveInfinity, 1f);
        return block.MaxLineWidth;
    }

    static bool Fits(SlideTextBlock b, SlideTextStyle style, float maxWidth, float maxHeight) =>
        b.MaxLineWidth <= maxWidth + 0.5f && b.Height <= maxHeight + 0.5f && (style.MaxLines <= 0 || b.Lines.Count <= style.MaxLines);

    static SlideTextBlock Build(string text, SlideTextStyle style, float size, float maxWidth, float scale)
    {
        var face = style.Typeface;
        var tracking = style.Tracking * size;
        var space = TextShaper.Shape(" ", face, size, 0).Width + tracking;
        var paragraphs = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

        var wordLines = new List<List<(string Text, ShapedRun Run, int CharStart)>>();
        var charIndex = 0;
        foreach (var para in paragraphs)
        {
            var words = new List<(string, ShapedRun, int)>();
            var pos = 0;
            foreach (var w in para.Split(' '))
            {
                if (w.Length > 0) words.Add((w, TextShaper.Shape(w, face, size, tracking), charIndex + pos));
                pos += w.Length + 1;
            }
            charIndex += para.Length + 1;

            var width = maxWidth;
            if (style.Balance && !float.IsInfinity(maxWidth))
            {
                width = BalancedWidth(words, space, maxWidth);
            }
            wordLines.AddRange(Wrap(words, space, width));
        }

        SKFontMetrics metrics;
        using (var metricsFont = new SKFont(face, size))
        {
            metrics = metricsFont.Metrics;
        }
        var ascent = -metrics.Ascent;
        var descent = metrics.Descent;
        var lh = size * style.LineHeight;
        var lines = new List<LaidOutLine>();
        var wordIndex = 0;
        var boxWidth = float.IsInfinity(maxWidth) ? 0 : maxWidth;
        foreach (var wl in wordLines)
        {
            var rtl = wl.Count > 0 && wl.Any(w => w.Run.RightToLeft);
            var ordered = rtl ? Enumerable.Reverse(wl).ToList() : wl;
            var lineWidth = ordered.Sum(w => w.Run.Width) + space * Math.Max(0, ordered.Count - 1);
            if (float.IsInfinity(maxWidth)) boxWidth = Math.Max(boxWidth, lineWidth);
            lines.Add(new LaidOutLine([], lineWidth, 0, lines.Count));
        }

        var result = new List<LaidOutLine>();
        for (var li = 0; li < wordLines.Count; li++)
        {
            var wl = wordLines[li];
            var rtl = wl.Any(w => w.Run.RightToLeft);
            var ordered = rtl ? Enumerable.Reverse(wl).ToList() : wl;
            var lineWidth = lines[li].Width;
            var align = rtl && style.Align == SlideTextAlign.Left ? SlideTextAlign.Right : style.Align;
            var x = align switch
            {
                SlideTextAlign.Center => (boxWidth - lineWidth) / 2f,
                SlideTextAlign.Right => boxWidth - lineWidth,
                _ => 0f,
            };
            var placed = new List<LaidOutWord>();
            var startIndex = wordIndex;
            for (var k = 0; k < ordered.Count; k++)
            {
                var (t, run, cs) = ordered[k];
                var logicalIndex = rtl ? startIndex + (ordered.Count - 1 - k) : startIndex + k;
                placed.Add(new LaidOutWord(t, x, run.Width, logicalIndex, cs, run));
                x += run.Width + space;
            }
            wordIndex += ordered.Count;
            var baseline = li * lh + (lh - (ascent + descent)) / 2f + ascent;
            result.Add(new LaidOutLine(placed, lineWidth, baseline, li));
        }

        return new SlideTextBlock(result, boxWidth, result.Count * lh, size, scale, false, style);
    }

    static List<List<(string, ShapedRun, int)>> Wrap(List<(string Text, ShapedRun Run, int CharStart)> words, float space, float maxWidth)
    {
        var lines = new List<List<(string, ShapedRun, int)>>();
        var current = new List<(string, ShapedRun, int)>();
        var width = 0f;
        foreach (var w in words)
        {
            var add = current.Count == 0 ? w.Run.Width : width + space + w.Run.Width;
            if (current.Count > 0 && add > maxWidth + 0.01f)
            {
                lines.Add(current);
                current = [];
                add = w.Run.Width;
            }
            current.Add(w);
            width = add;
        }
        lines.Add(current);
        return lines;
    }

    /// <summary>The narrowest width that keeps the greedy line count, so lines come out evenly long.</summary>
    static float BalancedWidth(List<(string Text, ShapedRun Run, int CharStart)> words, float space, float maxWidth)
    {
        var target = Wrap(words, space, maxWidth).Count;
        if (target <= 1) return maxWidth;
        var widest = words.Count == 0 ? 0 : words.Max(w => w.Run.Width);
        float lo = Math.Max(widest, maxWidth / target * 0.8f), hi = maxWidth;
        for (var i = 0; i < 18 && hi - lo > 0.5f; i++)
        {
            var mid = (lo + hi) / 2f;
            if (Wrap(words, space, mid).Count <= target) hi = mid;
            else lo = mid;
        }
        return hi;
    }

    static SlideTextBlock Truncate(SlideTextBlock block, SlideTextStyle style, float maxWidth, float maxHeight)
    {
        var lh = block.FontSize * style.LineHeight;
        var maxLines = (int)Math.Max(1, Math.Floor((maxHeight + 0.5f) / lh));
        if (style.MaxLines > 0) maxLines = Math.Min(maxLines, style.MaxLines);
        if (block.Lines.Count <= maxLines && block.MaxLineWidth <= maxWidth + 0.5f) return block with { Overflowed = true };

        var kept = block.Lines.Take(maxLines).ToList();
        var last = kept[^1];
        var face = style.Typeface;
        var ellipsis = TextShaper.Shape("…", face, block.FontSize, style.Tracking * block.FontSize);
        var words = last.Words.ToList();
        while (words.Count > 1 && words[^1].X + words[^1].Width + ellipsis.Width > maxWidth) words.RemoveAt(words.Count - 1);
        if (words.Count > 0)
        {
            var tail = words[^1];
            var text = tail.Text + "…";
            var run = TextShaper.Shape(text, face, block.FontSize, style.Tracking * block.FontSize);
            words[^1] = tail with { Text = text, Run = run, Width = run.Width };
        }
        kept[^1] = last with { Words = words };
        return block with { Lines = kept, Height = kept.Count * lh, Overflowed = true };
    }

    static string Clip(string s) => s.Length <= 40 ? s : s[..37] + "...";
}
