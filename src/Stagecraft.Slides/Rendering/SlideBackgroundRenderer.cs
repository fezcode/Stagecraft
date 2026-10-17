using System.Runtime.InteropServices;
using SkiaSharp;
using Stagecraft.Render.Themes;
using Stagecraft.Render.VideoIo;
using Stagecraft.Slides.Model;

namespace Stagecraft.Slides.Rendering;

/// <summary>
/// Renders slide backgrounds (<c>solid</c>, <c>gradient</c>, animated <c>mesh</c>, <c>particles</c>, <c>grid</c>, and <c>footage-blurred</c>) (spec 04 §5).
/// </summary>
public static class SlideBackgroundRenderer
{
    public static void DrawBackground(
        SKCanvas canvas,
        SKRect bounds,
        SlideDefinition slide,
        RenderTheme theme,
        double elapsedSeconds,
        IVideoFrameSource? frameSource = null)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(slide);
        ArgumentNullException.ThrowIfNull(theme);

        var bg = slide.Background;
        if (slide.IsOverlay || string.Equals(bg.Kind, "footage-blurred", StringComparison.OrdinalIgnoreCase))
        {
            DrawFrostedGlassCard(canvas, bounds, theme, frameSource, elapsedSeconds);
            return;
        }

        var c0 = ResolveTokenOrHex(bg.Colors is { Count: >= 1 } ? bg.Colors[0] : "paper", theme, theme.Paper);
        var c1 = ResolveTokenOrHex(bg.Colors is { Count: >= 2 } ? bg.Colors[1] : "surface", theme, theme.Surface);
        var cAccent = ResolveTokenOrHex(bg.Colors is { Count: >= 1 } ? bg.Colors[0] : "accent", theme, theme.Accent);

        switch (bg.Kind.ToLowerInvariant())
        {
            case "solid":
            {
                using var paint = new SKPaint { Color = c0, Style = SKPaintStyle.Fill };
                canvas.DrawRect(bounds, paint);
                break;
            }

            case "mesh":
            {
                // Base dark paper fill + 4-5 drifting radial control blobs (spec 04 §5)
                var baseCol = RenderTheme.ParseColor(theme.Paper);
                using var basePaint = new SKPaint { Color = baseCol, Style = SKPaintStyle.Fill };
                canvas.DrawRect(bounds, basePaint);

                var speed = bg.Speed * (string.Equals(bg.AnimationMode, "breathe", StringComparison.OrdinalIgnoreCase) ? 1.5 : 0.8);
                SKColor[] blobColors =
                [
                    cAccent.WithAlpha(115),
                    RenderTheme.ParseColor(theme.Accent2, 95),
                    c1.WithAlpha(120),
                    cAccent.WithAlpha(80),
                ];

                for (var i = 0; i < blobColors.Length; i++)
                {
                    var phase = elapsedSeconds * speed + i * 1.7;
                    var nx = 0.2f + 0.6f * (0.5f + 0.42f * (float)Math.Sin(phase * 0.9 + i));
                    var ny = 0.2f + 0.6f * (0.5f + 0.42f * (float)Math.Cos(phase * 0.7 + i * 2.1));
                    var cx = bounds.Left + bounds.Width * nx;
                    var cy = bounds.Top + bounds.Height * ny;
                    var radius = Math.Max(bounds.Width, bounds.Height) * (0.48f + 0.06f * (float)Math.Sin(phase * 1.3));

                    using var shader = SKShader.CreateRadialGradient(
                        new SKPoint(cx, cy),
                        radius,
                        [blobColors[i], blobColors[i].WithAlpha(0)],
                        [0f, 1f],
                        SKShaderTileMode.Clamp);
                    using var blobPaint = new SKPaint
                    {
                        Shader = shader,
                        BlendMode = SKBlendMode.Plus,
                        IsAntialias = true,
                    };
                    canvas.DrawRect(bounds, blobPaint);
                }
                break;
            }

            case "particles":
            {
                DrawLinearGradient(canvas, bounds, RenderTheme.ParseColor(theme.Paper), RenderTheme.ParseColor(theme.Surface), bg.AngleDegrees);
                using var dotPaint = new SKPaint { Color = RenderTheme.ParseColor(theme.Accent, 95), IsAntialias = true, Style = SKPaintStyle.Fill };
                var count = Math.Clamp(bg.ParticleCount, 4, 120);
                for (var i = 0; i < count; i++)
                {
                    var seedX = ((i * 73 + 19) % 100) / 100f;
                    var seedY = ((i * 41 + 7) % 100) / 100f;
                    var px = bounds.Left + ((seedX + (float)(elapsedSeconds * 0.03 * bg.Speed * ((i % 3) + 1))) % 1.0f) * bounds.Width;
                    var py = bounds.Top + ((seedY + (float)(elapsedSeconds * 0.02 * bg.Speed)) % 1.0f) * bounds.Height;
                    var r = 2f + (i % 4) * 1.5f;
                    canvas.DrawCircle(px, py, r, dotPaint);
                }
                break;
            }

            case "grid":
            {
                DrawLinearGradient(canvas, bounds, RenderTheme.ParseColor(theme.Paper), RenderTheme.ParseColor(theme.Surface), bg.AngleDegrees);
                using var linePaint = new SKPaint
                {
                    Color = RenderTheme.ParseColor(theme.Ink, 24),
                    StrokeWidth = 1f,
                    IsAntialias = true,
                    Style = SKPaintStyle.Stroke,
                };
                var step = 48f;
                var scrollOffset = (float)((elapsedSeconds * 24.0 * bg.Speed) % step);
                for (var x = bounds.Left + scrollOffset; x < bounds.Right; x += step)
                {
                    canvas.DrawLine(x, bounds.Top, x, bounds.Bottom, linePaint);
                }
                for (var y = bounds.Top + scrollOffset; y < bounds.Bottom; y += step)
                {
                    canvas.DrawLine(bounds.Left, y, bounds.Right, y, linePaint);
                }
                break;
            }

            default:
                DrawLinearGradient(canvas, bounds, c0, c1, bg.AngleDegrees);
                break;
        }
    }

    static void DrawLinearGradient(SKCanvas canvas, SKRect bounds, SKColor c0, SKColor c1, double angleDeg)
    {
        var rad = angleDeg * (Math.PI / 180.0);
        var dx = (float)Math.Cos(rad) * bounds.Width * 0.5f;
        var dy = (float)Math.Sin(rad) * bounds.Height * 0.5f;
        var p0 = new SKPoint(bounds.MidX - dx, bounds.MidY - dy);
        var p1 = new SKPoint(bounds.MidX + dx, bounds.MidY + dy);

        using var shader = SKShader.CreateLinearGradient(p0, p1, [c0, c1], [0f, 1f], SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = shader };
        canvas.DrawRect(bounds, paint);
    }

    static void DrawFrostedGlassCard(
        SKCanvas canvas,
        SKRect bounds,
        RenderTheme theme,
        IVideoFrameSource? frameSource,
        double elapsedSeconds)
    {
        canvas.Save();
        using var clip = new SKPath();
        clip.AddRoundRect(bounds, 18f, 18f);
        canvas.ClipPath(clip, SKClipOperation.Intersect, antialias: true);

        if (frameSource is not null)
        {
            var raw = frameSource.GetFrameAtTime(elapsedSeconds);
            var info = new SKImageInfo(raw.Width, raw.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var bmp = new SKBitmap(info);
            Marshal.Copy(raw.BgraPixels, 0, bmp.GetPixels(), raw.BgraPixels.Length);
            using var blurPaint = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(18f, 18f) };
            canvas.DrawBitmap(bmp, new SKRect(0, 0, bounds.Right + 40, bounds.Bottom + 40), blurPaint);
        }

        var glassFill = RenderTheme.ParseColor(theme.Paper, 224);
        using var fillPaint = new SKPaint { Color = glassFill, IsAntialias = true, Style = SKPaintStyle.Fill };
        canvas.DrawRoundRect(bounds, 18f, 18f, fillPaint);

        using var borderPaint = new SKPaint
        {
            Color = RenderTheme.ParseColor(theme.Accent, 150),
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2f,
        };
        canvas.DrawRoundRect(bounds, 18f, 18f, borderPaint);
        canvas.Restore();
    }

    static SKColor ResolveTokenOrHex(string nameOrHex, RenderTheme theme, string fallbackHex) =>
        nameOrHex.ToLowerInvariant() switch
        {
            "ink" => RenderTheme.ParseColor(theme.Ink),
            "paper" => RenderTheme.ParseColor(theme.Paper),
            "surface" => RenderTheme.ParseColor(theme.Surface),
            "accent" => RenderTheme.ParseColor(theme.Accent),
            "accent2" => RenderTheme.ParseColor(theme.Accent2),
            "muted" => RenderTheme.ParseColor(theme.Muted),
            _ when nameOrHex.StartsWith('#') => RenderTheme.ParseColor(nameOrHex),
            _ => RenderTheme.ParseColor(fallbackHex),
        };
}
