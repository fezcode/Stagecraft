using SkiaSharp;
using Stagecraft.Slides.Assets;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Theming;

namespace Stagecraft.Slides.Rendering;

/// <summary>
/// Slide backgrounds (spec 04 §5): the theme's designed default (<c>auto</c>), <c>solid</c>, linear/radial
/// <c>gradient</c>, animated <c>mesh</c>, <c>particles</c>, <c>noise grain</c>, scrolling <c>grid</c>, <c>image</c> (blur,
/// ken-burns), <c>footage blurred</c> and <c>lottie</c>. All are pure functions of time; anything missing falls back
/// to <c>auto</c> with a warning.
/// </summary>
public static class SlideBackgroundRenderer
{
    public static void Draw(SlidePaintContext ctx, SKRect bounds)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var bg = ctx.Slide.Background;
        var c = ctx.Canvas;
        c.Save();
        c.ClipRect(bounds);
        switch (bg.Kind)
        {
            case "solid":
                c.DrawRect(bounds, Fill(ctx.Theme.Resolve(bg.Colors?.FirstOrDefault(), ctx.Theme.Paper)));
                break;
            case "gradient":
                Gradient(ctx, bounds, bg);
                break;
            case "mesh":
                MeshBackground.Draw(ctx, bounds, bg);
                break;
            case "particles":
                Auto(ctx, bounds);
                Procedural.Particles(ctx, bounds, bg);
                break;
            case "grid":
                Auto(ctx, bounds);
                Procedural.Grid(ctx, bounds, bg);
                break;
            case "noise":
                Auto(ctx, bounds);
                break;
            case "image" when MediaBackgrounds.Image(ctx, bounds, bg):
            case "footage-blurred" when MediaBackgrounds.Footage(ctx, bounds):
            case "lottie" when MediaBackgrounds.Lottie(ctx, bounds, bg):
                break;
            default:
                Auto(ctx, bounds);
                break;
        }
        if (bg.Grain || bg.Kind is "auto" or "mesh" or "noise")
        {
            Procedural.Grain(ctx, bounds, bg.Kind == "noise" || bg.Grain ? 1f : 0.55f);
        }
        c.Restore();
    }

    /// <summary>The designed default: paper with a soft accent glow from the top, a second-accent glow low right, and a vignette.</summary>
    public static void Auto(SlidePaintContext ctx, SKRect b)
    {
        var t = ctx.Theme;
        var c = ctx.Canvas;
        c.DrawRect(b, Fill(t.Paper));
        var drift = (float)Math.Sin(ctx.Time * 0.35) * 0.03f;
        Glow(c, new SKPoint(b.Left + b.Width * (0.5f + drift), b.Top - b.Height * 0.25f), Math.Max(b.Width, b.Height) * 0.75f, t.Accent, t.IsDark ? 0.30f : 0.14f);
        Glow(c, new SKPoint(b.Left + b.Width * 0.92f, b.Bottom + b.Height * 0.1f), Math.Max(b.Width, b.Height) * 0.55f, t.Accent2, t.IsDark ? 0.12f : 0.08f);
        Vignette(c, b, t, t.IsDark ? 0.55f : 0.18f);
    }

    static void Gradient(SlidePaintContext ctx, SKRect b, SlideBackgroundSpec bg)
    {
        var t = ctx.Theme;
        var c0 = t.Resolve(bg.Colors?.ElementAtOrDefault(0), t.Accent);
        var c1 = t.Resolve(bg.Colors?.ElementAtOrDefault(1), t.Paper);
        using var p = new SKPaint { IsAntialias = true };
        if (bg.GradientShape == "radial")
        {
            p.Shader = SKShader.CreateRadialGradient(new SKPoint(b.MidX, b.Top + b.Height * 0.38f), Math.Max(b.Width, b.Height) * 0.75f,
                [c0, c1], [0, 1], SKShaderTileMode.Clamp);
        }
        else
        {
            var rad = bg.AngleDegrees * Math.PI / 180.0;
            var dx = (float)Math.Cos(rad) * b.Width / 2;
            var dy = (float)Math.Sin(rad) * b.Height / 2;
            p.Shader = SKShader.CreateLinearGradient(new SKPoint(b.MidX - dx, b.MidY - dy), new SKPoint(b.MidX + dx, b.MidY + dy), [c0, c1], [0, 1], SKShaderTileMode.Clamp);
        }
        ctx.Canvas.DrawRect(b, p);
        Vignette(ctx.Canvas, b, t, t.IsDark ? 0.35f : 0.1f);
    }

    /// <summary>
    /// Overlay cards: a dense tinted glass panel over the live footage, with depth, a soft accent glow and a hairline.
    /// (SkiaSharp 3.116 has no backdrop filters, so the footage under the card is dimmed rather than blurred; use
    /// <c>background footage blurred</c> on the overlay for a blurred take frame.)
    /// </summary>
    public static void GlassCard(SlidePaintContext ctx, SKRect card)
    {
        var t = ctx.Theme;
        var c = ctx.Canvas;
        var rad = t.Radius;
        CardPainter.Shadow(c, card, rad, t, 1.2f);
        c.Save();
        c.ClipRoundRect(new SKRoundRect(card, rad), SKClipOperation.Intersect, true);
        using var fill = new SKPaint { IsAntialias = true };
        fill.Shader = SKShader.CreateLinearGradient(new SKPoint(0, card.Top), new SKPoint(0, card.Bottom),
            [t.Surface.WithAlpha(232), t.Paper.WithAlpha(240)], [0, 1], SKShaderTileMode.Clamp);
        c.DrawRect(card, fill);
        Glow(c, new SKPoint(card.Left + card.Width * 0.1f, card.Top), card.Width * 0.5f, t.Accent, t.IsDark ? 0.14f : 0.07f);
        c.Restore();
        using var border = new SKPaint { Color = t.BorderStrong, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.25f * t.Unit };
        c.DrawRoundRect(card, rad, rad, border);
    }

    internal static void Glow(SKCanvas c, SKPoint centre, float radius, SKColor color, float alpha)
    {
        using var p = new SKPaint { IsAntialias = true };
        p.Shader = SKShader.CreateRadialGradient(centre, Math.Max(1, radius),
            [color.WithAlpha((byte)(255 * alpha)), color.WithAlpha((byte)(255 * alpha * 0.35f)), color.WithAlpha(0)], [0, 0.45f, 1], SKShaderTileMode.Clamp);
        c.DrawRect(new SKRect(centre.X - radius, centre.Y - radius, centre.X + radius, centre.Y + radius), p);
    }

    internal static void Vignette(SKCanvas c, SKRect b, SlideTheme t, float strength)
    {
        using var p = new SKPaint { IsAntialias = true };
        var edge = t.IsDark ? SKColors.Black : t.Paper;
        p.Shader = SKShader.CreateRadialGradient(new SKPoint(b.MidX, b.MidY), Math.Max(b.Width, b.Height) * 0.72f,
            [edge.WithAlpha(0), edge.WithAlpha(0), edge.WithAlpha((byte)(255 * strength))], [0, 0.55f, 1], SKShaderTileMode.Clamp);
        c.DrawRect(b, p);
    }

    internal static SKPaint Fill(SKColor color) => new() { Color = color, IsAntialias = true };
}
