using SkiaSharp;
using Stagecraft.Slides.Model;

namespace Stagecraft.Slides.Rendering;

/// <summary>Seeded procedural layers: drifting particles with depth, a scrolling grid fading out radially, and film grain.</summary>
static class Procedural
{
    static readonly Lazy<SKImage> GrainTile = new(BuildGrain);

    /// <summary>A tiny deterministic PRNG (xorshift32) so procedural backgrounds are identical on every render.</summary>
    internal struct Rng(uint seed)
    {
        uint state = seed == 0 ? 0x9E3779B9u : seed;

        public float Next()
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state & 0xFFFFFF) / (float)0x1000000;
        }
    }

    /// <summary>The particle styles after <c>background particles</c>; <c>drift</c> is the default.</summary>
    public static IReadOnlyList<string> ParticleStyles { get; } = ["drift", "warp", "sparks", "burst", "constellation", "comets"];

    public static void Particles(SlidePaintContext ctx, SKRect b, SlideBackgroundSpec bg)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(bg);
        switch (bg.AnimationMode)
        {
            case "warp": ParticleEffects.Warp(ctx, b, bg); break;
            case "sparks": ParticleEffects.Sparks(ctx, b, bg); break;
            case "burst": ParticleEffects.Burst(ctx, b, bg); break;
            case "constellation": ParticleEffects.Constellation(ctx, b, bg); break;
            case "comets": ParticleEffects.Comets(ctx, b, bg); break;
            default: Drift(ctx, b, bg); break;
        }
    }

    /// <summary>The original style: soft dots with depth drifting slowly upwards and twinkling.</summary>
    internal static void Drift(SlidePaintContext ctx, SKRect b, SlideBackgroundSpec bg, float fade = 1f)
    {
        var t = ctx.Theme;
        var rng = new Rng(0xC0FFEEu);
        var count = Math.Clamp(bg.ParticleCount, 1, 400);
        var tint = t.Resolve(bg.Colors?.FirstOrDefault(), t.IsDark ? SkiaSharp.SKColors.White : t.Accent);
        using var p = new SKPaint { IsAntialias = true };
        for (var i = 0; i < count; i++)
        {
            var x0 = rng.Next();
            var y0 = rng.Next();
            var depth = 0.3f + 0.7f * rng.Next();
            var phase = rng.Next() * 6.283f;
            var speed = (0.012f + 0.02f * rng.Next()) * (float)bg.Speed * depth;
            var y = (y0 - (float)ctx.Time * speed) % 1f;
            if (y < 0) y += 1f;
            var x = x0 + 0.01f * (float)Math.Sin(ctx.Time * 0.5 + phase);
            var radius = (1.2f + 2.6f * depth) * t.Unit;
            var twinkle = 0.65f + 0.35f * (float)Math.Sin(ctx.Time * (0.8 + depth) + phase);
            var alpha = (t.IsDark ? 0.55f : 0.4f) * depth * twinkle * fade;
            p.Color = tint.WithAlpha((byte)(255 * alpha));
            p.MaskFilter = depth < 0.5f ? SKMaskFilter.CreateBlur(SKBlurStyle.Normal, radius * 0.8f) : null;
            ctx.Canvas.DrawCircle(b.Left + x * b.Width, b.Top + y * b.Height, radius, p);
            p.MaskFilter?.Dispose();
        }
    }

    public static void Grid(SlidePaintContext ctx, SKRect b, SlideBackgroundSpec bg)
    {
        var t = ctx.Theme;
        var c = ctx.Canvas;
        var step = 72f * t.Unit;
        var scroll = bg.AnimationMode == "scroll" || bg.AnimationMode is null ? (float)(ctx.Time * 18.0 * bg.Speed * t.Unit % step) : 0f;
        c.SaveLayer(b, null);
        using var line = new SKPaint { Color = t.Ink.WithAlpha((byte)(t.IsDark ? 26 : 22)), StrokeWidth = Math.Max(1, t.Unit), IsAntialias = true };
        for (var x = b.Left - step + scroll; x < b.Right + step; x += step) c.DrawLine(x, b.Top, x, b.Bottom, line);
        for (var y = b.Top - step + scroll; y < b.Bottom + step; y += step) c.DrawLine(b.Left, y, b.Right, y, line);
        using var fade = new SKPaint { BlendMode = SKBlendMode.DstIn, IsAntialias = true };
        fade.Shader = SKShader.CreateRadialGradient(new SKPoint(b.MidX, b.Top + b.Height * 0.4f), Math.Max(b.Width, b.Height) * 0.6f,
            [SkiaSharp.SKColors.Black, SkiaSharp.SKColors.Black.WithAlpha(90), SkiaSharp.SKColors.Black.WithAlpha(0)], [0, 0.5f, 1], SKShaderTileMode.Clamp);
        c.DrawRect(b, fade);
        c.Restore();
    }

    /// <summary>Film grain: a seeded noise tile, shifted every 1/24 s, blended softly over the background.</summary>
    public static void Grain(SlidePaintContext ctx, SKRect b, float strength)
    {
        var frame = (int)Math.Floor(ctx.Time * 24);
        var rng = new Rng((uint)(frame * 2654435761u + 7));
        var ox = rng.Next() * 256;
        var oy = rng.Next() * 256;
        using var p = new SKPaint { BlendMode = SKBlendMode.Overlay, Color = SkiaSharp.SKColors.White.WithAlpha((byte)(ctx.Theme.IsDark ? 34 * strength : 26 * strength)) };
        p.Shader = GrainTile.Value.ToShader(SKShaderTileMode.Repeat, SKShaderTileMode.Repeat, SKMatrix.CreateTranslation(ox, oy));
        ctx.Canvas.DrawRect(b, p);
    }

    static SKImage BuildGrain()
    {
        const int n = 256;
        var info = new SKImageInfo(n, n, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var bmp = new SKBitmap(info);
        var rng = new Rng(0x5EEDu);
        for (var y = 0; y < n; y++)
        {
            for (var x = 0; x < n; x++)
            {
                var v = (byte)(rng.Next() * 255);
                bmp.SetPixel(x, y, new SKColor(v, v, v, 255));
            }
        }
        return SKImage.FromBitmap(bmp);
    }
}
