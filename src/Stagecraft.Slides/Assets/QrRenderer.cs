using System.Collections.Concurrent;
using QRCoder;
using SkiaSharp;
using Stagecraft.Slides.Theming;

namespace Stagecraft.Slides.Assets;

/// <summary>
/// Real, scannable QR codes (QRCoder, error correction Q) drawn as rounded modules with designed finder patterns,
/// dark-on-light in theme colours with a quiet zone, so phones read them straight off the video.
/// </summary>
public static class QrRenderer
{
    static readonly ConcurrentDictionary<string, bool[,]> Cache = new(StringComparer.Ordinal);

    /// <summary>The module matrix without quiet zone (true = dark).</summary>
    public static bool[,] Matrix(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return Cache.GetOrAdd(content, text =>
        {
            using var gen = new QRCodeGenerator();
            using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.Q);
            var rows = data.ModuleMatrix;
            var n = rows.Count - 8;
            var m = new bool[n, n];
            for (var y = 0; y < n; y++)
            {
                for (var x = 0; x < n; x++) m[y, x] = rows[y + 4][x + 4];
            }
            return m;
        });
    }

    /// <summary>Draws a QR card (light plate, dark modules) filling <paramref name="rect"/>.</summary>
    public static void Draw(SKCanvas canvas, SKRect rect, string content, SlideTheme theme, float opacity)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(theme);
        var m = Matrix(content);
        var n = m.GetLength(0);
        var size = Math.Min(rect.Width, rect.Height);
        var plate = SKRect.Create(rect.MidX - size / 2f, rect.MidY - size / 2f, size, size);
        const int quiet = 3;
        var cell = size / (n + quiet * 2);
        var a = (byte)Math.Clamp(opacity * 255, 0, 255);

        var light = SlideTheme.Luminance(theme.Ink) > SlideTheme.Luminance(theme.Paper) ? theme.Ink : SKColors.White;
        var dark = SlideTheme.Luminance(theme.Ink) > SlideTheme.Luminance(theme.Paper) ? theme.Paper : theme.Ink;
        if (SlideTheme.Contrast(light, dark) < 7) (light, dark) = (SKColors.White, new SKColor(12, 12, 16));

        using var platePaint = new SKPaint { Color = light.WithAlpha(a), IsAntialias = true };
        canvas.DrawRoundRect(plate, cell * 2.2f, cell * 2.2f, platePaint);

        using var mod = new SKPaint { Color = dark.WithAlpha(a), IsAntialias = true };
        var ox = plate.Left + quiet * cell;
        var oy = plate.Top + quiet * cell;
        for (var y = 0; y < n; y++)
        {
            for (var x = 0; x < n; x++)
            {
                if (!m[y, x] || IsFinder(x, y, n)) continue;
                var r = SKRect.Create(ox + x * cell, oy + y * cell, cell, cell);
                r.Inflate(-cell * 0.06f, -cell * 0.06f);
                canvas.DrawRoundRect(r, cell * 0.32f, cell * 0.32f, mod);
            }
        }

        foreach (var (fx, fy) in new[] { (0, 0), (n - 7, 0), (0, n - 7) })
        {
            var outer = SKRect.Create(ox + fx * cell, oy + fy * cell, 7 * cell, 7 * cell);
            using var ring = new SKPath { FillType = SKPathFillType.EvenOdd };
            ring.AddRoundRect(outer, cell * 1.9f, cell * 1.9f);
            var inner = outer;
            inner.Inflate(-cell, -cell);
            ring.AddRoundRect(inner, cell * 1.1f, cell * 1.1f);
            canvas.DrawPath(ring, mod);
            var eye = outer;
            eye.Inflate(-2 * cell, -2 * cell);
            canvas.DrawRoundRect(eye, cell * 0.9f, cell * 0.9f, mod);
        }
    }

    static bool IsFinder(int x, int y, int n) =>
        (x < 7 && y < 7) || (x >= n - 7 && y < 7) || (x < 7 && y >= n - 7);
}
