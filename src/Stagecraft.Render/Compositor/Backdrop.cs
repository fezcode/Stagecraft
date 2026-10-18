using System.Collections.Concurrent;
using SkiaSharp;
using Stagecraft.Render.Effects;
using Stagecraft.Render.Themes;

namespace Stagecraft.Render.Compositor;

/// <summary>Where the window sits on the canvas.</summary>
public readonly record struct FrameLayout(SKRect Rect, float Radius, float FitScale, bool FullBleed)
{
    /// <summary>
    /// Padding is a percentage of the canvas height (or px from <c>effect frame â€¦ padding</c>); the footage is fitted
    /// inside the padded area and centred.
    /// </summary>
    public static FrameLayout Compute(int canvasW, int canvasH, int footageW, int footageH, FrameSettings frame, double? paddingPx, float letterboxBar = 0)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var pad = (float)(paddingPx ?? frame.PaddingPercent / 100.0 * canvasH);
        // Letterbox bars must not hide the window: it fits between them, keeping some of its padding.
        var padY = pad > 0.5f && letterboxBar > 0 ? Math.Max(pad, letterboxBar + pad * 0.5f) : pad;
        var availW = Math.Max(16, canvasW - 2 * pad);
        var availH = Math.Max(16, canvasH - 2 * padY);
        var fit = Math.Min(availW / footageW, availH / footageH);
        var w = footageW * fit;
        var h = footageH * fit;
        var rect = SKRect.Create((canvasW - w) / 2, (canvasH - h) / 2, w, h);
        return new FrameLayout(rect, pad <= 0.5f ? 0 : frame.Radius * canvasH / 1080f, fit, pad <= 0.5f);
    }
}

/// <summary>
/// The static layers under the footage â€” background (solid, linear, radial, mesh, studio + noise) and the window's
/// layered soft shadow â€” rendered once per look and canvas size and reused for every frame (spec 03 Â§13).
/// </summary>
public static class Backdrop
{
    static readonly ConcurrentDictionary<string, Lazy<SKImage>> Cache = new(StringComparer.Ordinal);

    public static SKImage Get(int width, int height, BackgroundSettings bg, FrameLayout layout, string shadow, RenderTheme theme)
    {
        ArgumentNullException.ThrowIfNull(bg);
        ArgumentNullException.ThrowIfNull(theme);
        var key = string.Join('|', width, height, bg.Kind, string.Join(',', bg.Colors), bg.Angle, bg.Noise, layout.Rect, layout.Radius, shadow, theme.Name, theme.Paper, theme.Accent);
        if (Cache.Count > 64) Cache.Clear();
        return Cache.GetOrAdd(key, _ => new Lazy<SKImage>(() => Build(width, height, bg, layout, shadow, theme))).Value;
    }

    static SKImage Build(int width, int height, BackgroundSettings bg, FrameLayout layout, string shadow, RenderTheme theme)
    {
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        DrawBackground(canvas, width, height, bg, theme);
        if (!layout.FullBleed && shadow != "none") DrawShadow(canvas, layout, shadow, height / 1080f);
        return surface.Snapshot();
    }

    public static SKColor Color(string value, RenderTheme theme)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(theme);
        if (value.EndsWith("-dark", StringComparison.Ordinal))
        {
            var c = theme.ResolveColor(value[..^5]);
            return new SKColor((byte)(c.Red * 0.45), (byte)(c.Green * 0.45), (byte)(c.Blue * 0.45), c.Alpha);
        }
        return theme.ResolveColor(value);
    }

    public static void DrawBackground(SKCanvas canvas, int width, int height, BackgroundSettings bg, RenderTheme theme)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(bg);
        var colors = bg.Colors.Select(c => Color(c, theme)).DefaultIfEmpty(RenderTheme.ParseColor(theme.Paper)).ToArray();
        var full = SKRect.Create(width, height);
        using var paint = new SKPaint { IsAntialias = true };
        var angle = bg.Angle * Math.PI / 180;
        var half = (float)(Math.Abs(Math.Cos(angle)) * width / 2 + Math.Abs(Math.Sin(angle)) * height / 2);
        var dir = new SKPoint((float)Math.Cos(angle) * half, (float)Math.Sin(angle) * half);
        var centre = new SKPoint(width / 2f, height / 2f);
        switch (bg.Kind)
        {
            case "solid":
                canvas.Clear(colors[0]);
                break;
            case "radial":
                paint.Shader = SKShader.CreateRadialGradient(new SKPoint(width * 0.5f, height * 0.42f), Math.Max(width, height) * 0.75f,
                    colors.Length > 1 ? colors : [colors[0], Darker(colors[0])], SKShaderTileMode.Clamp);
                canvas.DrawRect(full, paint);
                break;
            case "mesh":
            case "studio":
            {
                // A diagonal gradient through the colours, then soft colour blooms for depth.
                var stops = colors.Length > 1 ? colors : [colors[0], Darker(colors[0])];
                paint.Shader = SKShader.CreateLinearGradient(centre - dir, centre + dir, stops, SKShaderTileMode.Clamp);
                canvas.DrawRect(full, paint);
                var blooms = new (float X, float Y, float R, SKColor C)[]
                {
                    (0.12f, 0.08f, 0.75f, stops[0].WithAlpha(150)),
                    (0.92f, 0.95f, 0.8f, stops[^1].WithAlpha(150)),
                    (0.85f, 0.12f, 0.55f, theme.ResolveColor("accent2").WithAlpha(bg.Kind == "mesh" ? (byte)110 : (byte)46)),
                    (0.2f, 0.9f, 0.6f, theme.ResolveColor("accent").WithAlpha(bg.Kind == "mesh" ? (byte)110 : (byte)40)),
                };
                foreach (var (x, y, r, c) in blooms)
                {
                    using var bloom = new SKPaint { IsAntialias = true };
                    bloom.Shader = SKShader.CreateRadialGradient(new SKPoint(width * x, height * y), Math.Max(width, height) * r, [c, c.WithAlpha(0)], SKShaderTileMode.Clamp);
                    canvas.DrawRect(full, bloom);
                }
                break;
            }
            default: // linear
                paint.Shader = SKShader.CreateLinearGradient(centre - dir, centre + dir, colors.Length > 1 ? colors : [colors[0], Darker(colors[0])], SKShaderTileMode.Clamp);
                canvas.DrawRect(full, paint);
                break;
        }
        if (bg.Noise > 0) Noise.Apply(canvas, width, height, bg.Noise, seed: 7);
    }

    static SKColor Darker(SKColor c) => new((byte)(c.Red * 0.55), (byte)(c.Green * 0.55), (byte)(c.Blue * 0.55), c.Alpha);

    /// <summary>Three stacked shadows (contact, key, ambient) under the rounded window.</summary>
    static void DrawShadow(SKCanvas canvas, FrameLayout layout, string kind, float u)
    {
        var deep = kind == "deep";
        var layers = new (float Dy, float Blur, byte Alpha)[]
        {
            (2 * u, 3 * u, deep ? (byte)70 : (byte)52),
            (12 * u, 20 * u, deep ? (byte)95 : (byte)66),
            (34 * u, 56 * u, deep ? (byte)110 : (byte)72),
        };
        var shape = new SKRoundRect(layout.Rect, layout.Radius);
        foreach (var (dy, blur, alpha) in layers)
        {
            using var paint = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, alpha), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, blur / 2) };
            canvas.Save();
            canvas.Translate(0, dy);
            canvas.DrawRoundRect(shape, paint);
            canvas.Restore();
        }
    }
}
