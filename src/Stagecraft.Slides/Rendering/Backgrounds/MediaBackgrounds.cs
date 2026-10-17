using SkiaSharp;
using Stagecraft.Slides.Assets;
using Stagecraft.Slides.Model;

namespace Stagecraft.Slides.Rendering;

/// <summary>Backgrounds made from files or the take: image (blur, ken-burns), footage behind glass, Lottie.</summary>
static class MediaBackgrounds
{
    public static bool Image(SlidePaintContext ctx, SKRect b, SlideBackgroundSpec bg)
    {
        if (bg.AssetPath is null) return false;
        var path = ctx.Slide.ResolveAssetPath(bg.AssetPath);
        var logo = SlideLogos.Load(path, null);
        if (logo?.Image is not { } image)
        {
            ctx.WarnOnce($"background image \"{bg.AssetPath}\" not found or unreadable ({path}); using the theme background.");
            return false;
        }
        var c = ctx.Canvas;
        c.DrawRect(b, SlideBackgroundRenderer.Fill(ctx.Theme.Paper));
        c.Save();
        var dest = b;
        if (bg.KenBurns)
        {
            // Slow push-in with a gentle pan across the slide's duration.
            var p = (float)Math.Clamp(ctx.Time / Math.Max(0.5, ctx.Duration), 0, 1);
            var s = 1.04f + 0.08f * p;
            c.Translate(b.MidX + b.Width * 0.02f * (p - 0.5f), b.MidY - b.Height * 0.015f * (p - 0.5f));
            c.Scale(s);
            c.Translate(-b.MidX, -b.MidY);
        }
        using var paint = new SKPaint { IsAntialias = true };
        if (bg.BlurRadius > 0)
        {
            var sigma = (float)bg.BlurRadius * ctx.Unit;
            paint.ImageFilter = SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Clamp);
        }
        MediaPainter.DrawCover(c, image, dest, paint);
        c.Restore();
        Scrim(ctx, b, 0.45f);
        return true;
    }

    public static bool Footage(SlidePaintContext ctx, SKRect b)
    {
        if (ctx.Frames is null) return false;
        using var frame = MediaPainter.TakeFrame(ctx.Frames, ctx.Events, ctx.FootageTime);
        using var paint = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(30 * ctx.Unit, 30 * ctx.Unit, SKShaderTileMode.Clamp) };
        MediaPainter.DrawCover(ctx.Canvas, frame, b, paint);
        Scrim(ctx, b, 0.55f);
        return true;
    }

    public static bool Lottie(SlidePaintContext ctx, SKRect b, SlideBackgroundSpec bg)
    {
        if (bg.AssetPath is null) return false;
        var path = ctx.Slide.ResolveAssetPath(bg.AssetPath);
        var anim = MediaPainter.LoadLottie(path);
        if (anim is null)
        {
            ctx.WarnOnce($"background lottie \"{bg.AssetPath}\" not found or invalid ({path}); using the theme background.");
            return false;
        }
        SlideBackgroundRenderer.Auto(ctx, b);
        MediaPainter.DrawLottie(ctx.Canvas, anim, b, ctx.Time * bg.Speed);
        return true;
    }

    /// <summary>Darkens (or lightens) busy imagery so text on top keeps its contrast.</summary>
    static void Scrim(SlidePaintContext ctx, SKRect b, float strength)
    {
        var t = ctx.Theme;
        using var p = new SKPaint { IsAntialias = true };
        p.Shader = SKShader.CreateLinearGradient(new SKPoint(0, b.Top), new SKPoint(0, b.Bottom),
            [t.Paper.WithAlpha((byte)(255 * strength * 0.8f)), t.Paper.WithAlpha((byte)(255 * strength)), t.Paper.WithAlpha((byte)(255 * Math.Min(1, strength * 1.3f)))],
            [0, 0.5f, 1], SKShaderTileMode.Clamp);
        ctx.Canvas.DrawRect(b, p);
        SlideBackgroundRenderer.Vignette(ctx.Canvas, b, t, t.IsDark ? 0.5f : 0.15f);
    }
}
