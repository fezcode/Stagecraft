using SkiaSharp;

namespace Stagecraft.Render.Text;

/// <summary>Measuring, wrapping and drawing text with the bundled fonts.</summary>
public static class TextKit
{
    public static SKFont Font(FontRole role, int weight, float size) =>
        new(FontLibrary.Get(role, weight), size) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias, Hinting = SKFontHinting.Slight };

    public static float Width(string text, SKFont font)
    {
        ArgumentNullException.ThrowIfNull(font);
        return string.IsNullOrEmpty(text) ? 0 : font.MeasureText(text);
    }

    /// <summary>Greedy word wrap to <paramref name="maxWidth"/>; long words are kept whole.</summary>
    public static List<string> Wrap(string text, SKFont font, float maxWidth)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = new List<string>();
        foreach (var paragraph in text.Split('\n'))
        {
            var line = "";
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && Width(candidate, font) > maxWidth)
                {
                    lines.Add(line);
                    line = word;
                }
                else
                {
                    line = candidate;
                }
            }
            lines.Add(line);
        }
        return lines;
    }

    /// <summary>Cap height-centred baseline for text inside a box of height <paramref name="boxHeight"/> starting at <paramref name="top"/>.</summary>
    public static float CenteredBaseline(SKFont font, float top, float boxHeight)
    {
        ArgumentNullException.ThrowIfNull(font);
        var m = font.Metrics;
        var capHeight = m.CapHeight > 0 ? m.CapHeight : -m.Ascent * 0.7f;
        return top + boxHeight / 2 + capHeight / 2;
    }

    public static float LineHeight(SKFont font)
    {
        ArgumentNullException.ThrowIfNull(font);
        var m = font.Metrics;
        return (m.Descent - m.Ascent + m.Leading) * 1.08f;
    }

    public static void Draw(SKCanvas canvas, string text, float x, float y, SKFont font, SKColor color, SKTextAlign align = SKTextAlign.Left)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        if (string.IsNullOrEmpty(text)) return;
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawText(text, x, y, align, font, paint);
    }
}
