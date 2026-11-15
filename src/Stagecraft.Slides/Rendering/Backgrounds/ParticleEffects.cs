using SkiaSharp;
using Stagecraft.Slides.Model;

namespace Stagecraft.Slides.Rendering;

/// <summary>
/// The fast particle styles of <c>background particles &lt;style&gt;</c>: <c>warp</c> (a starfield streaking out of the
/// centre), <c>sparks</c> (embers shooting upwards), <c>burst</c> (an explosion at the slide start that settles into
/// drifting dots), <c>constellation</c> (drifting nodes joined by lines when close) and <c>comets</c> (bright heads
/// with long tails crossing the frame). Like every background they are pure functions of slide time with a fixed seed,
/// so a frame renders identically every time; <c>count</c> and <c>speed</c> scale each style.
/// </summary>
static class ParticleEffects
{
    static SKColor Tint(SlidePaintContext ctx, SlideBackgroundSpec bg) =>
        ctx.Theme.Resolve(bg.Colors?.FirstOrDefault(), ctx.Theme.IsDark ? SKColors.White : ctx.Theme.Accent);

    static SKColor Tint2(SlidePaintContext ctx, SlideBackgroundSpec bg) =>
        ctx.Theme.Resolve(bg.Colors?.ElementAtOrDefault(1), ctx.Theme.Accent2);

    static float Frac(double v) => (float)(v - Math.Floor(v));

    static SKColor Alpha(SKColor c, float a) => c.WithAlpha((byte)Math.Clamp(255 * a, 0, 255));

    static SKColor Mix(SKColor a, SKColor b, float u) => new(
        (byte)(a.Red + (b.Red - a.Red) * u), (byte)(a.Green + (b.Green - a.Green) * u), (byte)(a.Blue + (b.Blue - a.Blue) * u), a.Alpha);

    static int Count(SlideBackgroundSpec bg, float factor, int min, int max) => Math.Clamp((int)Math.Round(bg.ParticleCount * factor), min, max);

    /// <summary>Hyperspace: streaks accelerate out of the centre, thickening and brightening as they near the edge.</summary>
    public static void Warp(SlidePaintContext ctx, SKRect b, SlideBackgroundSpec bg)
    {
        var t = ctx.Theme;
        var rng = new Procedural.Rng(0x5747A3u);
        var tint = Tint(ctx, bg);
        var tint2 = Tint2(ctx, bg);
        var centre = new SKPoint(b.MidX, b.MidY);
        var reach = MathF.Sqrt(b.Width * b.Width + b.Height * b.Height) / 2;
        using var p = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
        var count = Count(bg, 3, 1, 600);
        for (var i = 0; i < count; i++)
        {
            var angle = rng.Next() * MathF.Tau;
            var offset = rng.Next();
            var speed = (0.35f + 0.65f * rng.Next()) * (float)Math.Max(0.05, bg.Speed);
            var hue = rng.Next();
            var z = Frac(ctx.Time * speed / 1.6 + offset);
            var r1 = MathF.Pow(z, 2.2f);
            var r0 = MathF.Pow(Math.Max(0, z - 0.07f * speed), 2.2f);
            if (r1 < 0.015f) continue;
            var (dx, dy) = (MathF.Cos(angle), MathF.Sin(angle));
            var inner = 0.04f * reach;
            var a = new SKPoint(centre.X + dx * (inner + r0 * reach), centre.Y + dy * (inner + r0 * reach));
            var e = new SKPoint(centre.X + dx * (inner + r1 * reach), centre.Y + dy * (inner + r1 * reach));
            p.StrokeWidth = (0.6f + 2.6f * z) * t.Unit;
            // Streaks stay faint near the centre, where the title sits, and brighten as they fly outwards.
            var clear = Math.Clamp((r1 - 0.06f) / 0.3f, 0, 1);
            p.Color = Alpha(hue < 0.2f ? tint2 : tint, Math.Min(1, z * 1.7f) * clear * (t.IsDark ? 0.85f : 0.6f));
            ctx.Canvas.DrawLine(a, e, p);
        }
        // A faint core glow sells the depth.
        SlideBackgroundRenderer.Glow(ctx.Canvas, centre, reach * 0.35f, tint, t.IsDark ? 0.10f : 0.06f);
    }

    /// <summary>Embers: quick upward streaks that sway, shrink and cool from the tint to the second accent.</summary>
    public static void Sparks(SlidePaintContext ctx, SKRect b, SlideBackgroundSpec bg)
    {
        var t = ctx.Theme;
        var rng = new Procedural.Rng(0x59A4C5u);
        var tint = Tint(ctx, bg);
        var tint2 = Tint2(ctx, bg);
        var speedScale = (float)Math.Max(0.05, bg.Speed);
        using var streak = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
        using var glow = new SKPaint { IsAntialias = true };
        var count = Count(bg, 1.5f, 1, 500);
        for (var i = 0; i < count; i++)
        {
            var x0 = rng.Next();
            var depth = 0.35f + 0.65f * rng.Next();
            var period = (1.1f + 1.4f * rng.Next()) / speedScale;
            var offset = rng.Next();
            var phase = rng.Next() * MathF.Tau;
            var lean = rng.Next() - 0.5f;
            var u = Frac(ctx.Time / period + offset);
            var rise = b.Height * 1.15f * (0.6f + 0.4f * depth);
            var y = b.Bottom + b.Height * 0.05f - u * rise;
            var x = b.Left + b.Width * (x0 + 0.03f * depth * MathF.Sin(u * 6f + phase) + 0.08f * lean * u);
            var vy = rise / period;
            var len = vy * 0.035f;
            var a = MathF.Pow(MathF.Sin(MathF.PI * u), 0.6f) * depth * (t.IsDark ? 1f : 0.75f);
            var color = Mix(tint, tint2, u);
            streak.StrokeWidth = (1f + 2.4f * depth) * (1 - u * 0.6f) * t.Unit;
            streak.Color = Alpha(color, a);
            ctx.Canvas.DrawLine(x, y, x - 0.08f * lean * b.Width / period * 0.035f, y + len, streak);
            if (depth > 0.75f)
            {
                glow.Color = Alpha(color, a * 0.35f);
                glow.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 5 * t.Unit);
                ctx.Canvas.DrawCircle(x, y, 4 * t.Unit, glow);
                glow.MaskFilter.Dispose();
                glow.MaskFilter = null;
            }
        }
    }

    /// <summary>
    /// A burst from the centre at the slide start: a flash ring, then particles flung outwards with drag and a little
    /// gravity, fading over about two seconds while the calm <c>drift</c> layer fades in underneath.
    /// </summary>
    public static void Burst(SlidePaintContext ctx, SKRect b, SlideBackgroundSpec bg)
    {
        var t = ctx.Theme;
        var time = (float)(ctx.Time * Math.Max(0.05, bg.Speed));
        var settle = Math.Clamp((time - 0.6f) / 1.2f, 0, 1);
        if (settle > 0) Procedural.Drift(ctx, b, bg, settle * settle * (3 - 2 * settle));
        if (time > 2.6f) return;

        var tint = Tint(ctx, bg);
        var tint2 = Tint2(ctx, bg);
        var centre = new SKPoint(b.MidX, b.MidY);
        var reach = MathF.Sqrt(b.Width * b.Width + b.Height * b.Height) / 2;
        if (time < 0.6f)
        {
            var f = time / 0.6f;
            using var ring = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (10 - 8 * f) * t.Unit };
            ring.Color = Alpha(tint, (1 - f) * 0.6f);
            ctx.Canvas.DrawCircle(centre, (1 - (1 - f) * (1 - f)) * reach * 0.7f, ring);
        }

        var rng = new Procedural.Rng(0xB0A57u);
        const float drag = 3.2f;
        var gravity = b.Height * 0.1f;
        using var p = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
        var count = Count(bg, 2.5f, 1, 500);
        for (var i = 0; i < count; i++)
        {
            var angle = rng.Next() * MathF.Tau;
            var v0 = (0.35f + 0.65f * rng.Next()) * reach * 2.2f;
            var life = 1.2f + 1.2f * rng.Next();
            var size = (1.2f + 2.5f * rng.Next()) * t.Unit;
            var hue = rng.Next();
            var a = Math.Clamp(1 - time / life, 0, 1);
            if (a <= 0) continue;
            SKPoint At(float s)
            {
                var d = v0 * (1 - MathF.Exp(-drag * s)) / drag;
                return new SKPoint(centre.X + MathF.Cos(angle) * d, centre.Y + MathF.Sin(angle) * d + gravity * s * s);
            }
            p.StrokeWidth = size;
            p.Color = Alpha(hue < 0.3f ? tint2 : tint, MathF.Pow(a, 1.4f) * (t.IsDark ? 0.95f : 0.75f));
            ctx.Canvas.DrawLine(At(Math.Max(0, time - 0.05f)), At(time), p);
        }
    }

    /// <summary>A slowly drifting network: nodes wrap around the frame and link with lines that fade with distance.</summary>
    public static void Constellation(SlidePaintContext ctx, SKRect b, SlideBackgroundSpec bg)
    {
        var t = ctx.Theme;
        var rng = new Procedural.Rng(0xC0457Eu);
        var tint = Tint(ctx, bg);
        var n = Count(bg, 1, 2, 90);
        var speed = (float)bg.Speed;
        var pts = new SKPoint[n];
        var size = new float[n];
        for (var i = 0; i < n; i++)
        {
            var x0 = rng.Next();
            var y0 = rng.Next();
            var vx = (rng.Next() - 0.5f) * 0.03f * speed;
            var vy = (rng.Next() - 0.5f) * 0.03f * speed;
            var phase = rng.Next() * MathF.Tau;
            float Wrap(double v) => Frac((v + 0.1) / 1.2) * 1.2f - 0.1f;
            pts[i] = new SKPoint(b.Left + Wrap(x0 + vx * ctx.Time) * b.Width, b.Top + Wrap(y0 + vy * ctx.Time) * b.Height);
            size[i] = (1.6f + 2f * rng.Next()) * t.Unit * (0.85f + 0.15f * MathF.Sin((float)ctx.Time * 1.4f + phase));
        }
        var link = 0.16f * Math.Max(b.Width, b.Height);
        using var line = new SKPaint { IsAntialias = true, StrokeWidth = Math.Max(1, t.Unit), Style = SKPaintStyle.Stroke };
        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                var d = SKPoint.Distance(pts[i], pts[j]);
                if (d >= link) continue;
                line.Color = Alpha(tint, (1 - d / link) * (t.IsDark ? 0.4f : 0.3f));
                ctx.Canvas.DrawLine(pts[i], pts[j], line);
            }
        }
        using var dot = new SKPaint { IsAntialias = true, Color = Alpha(tint, t.IsDark ? 0.85f : 0.7f) };
        for (var i = 0; i < n; i++) ctx.Canvas.DrawCircle(pts[i], size[i], dot);
    }

    /// <summary>Shooting stars: a few bright heads with gradient tails cross the frame diagonally, then rest a moment.</summary>
    public static void Comets(SlidePaintContext ctx, SKRect b, SlideBackgroundSpec bg)
    {
        var t = ctx.Theme;
        var rng = new Procedural.Rng(0xC03E75u);
        var tint = Tint(ctx, bg);
        var tint2 = Tint2(ctx, bg);
        var span = Math.Max(b.Width, b.Height);
        var speedScale = (float)Math.Max(0.05, bg.Speed);
        using var tail = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
        using var head = new SKPaint { IsAntialias = true };
        var count = Count(bg, 1 / 6f, 2, 16);
        for (var i = 0; i < count; i++)
        {
            var period = (2.2f + 2.5f * rng.Next()) / speedScale;
            var offset = rng.Next();
            var sx = b.Left + (rng.Next() * 1.2f - 0.2f) * b.Width;
            var sy = b.Top - b.Height * (0.1f + 0.2f * rng.Next());
            var angle = (28 + 14 * rng.Next()) * MathF.PI / 180;
            var color = rng.Next() < 0.3f ? tint2 : tint;
            var u = Frac(ctx.Time / period + offset);
            if (u > 0.45f) continue; // resting between passes
            var travel = u / 0.45f;
            var (dx, dy) = (MathF.Cos(angle), MathF.Sin(angle));
            var h = new SKPoint(sx + dx * span * 1.4f * travel, sy + dy * span * 1.4f * travel);
            var tl = new SKPoint(h.X - dx * span * 0.18f, h.Y - dy * span * 0.18f);
            var a = MathF.Sin(MathF.PI * travel) * (t.IsDark ? 1f : 0.8f);
            tail.StrokeWidth = 2.6f * t.Unit;
            tail.Shader?.Dispose();
            tail.Shader = SKShader.CreateLinearGradient(tl, h, [Alpha(color, 0), Alpha(color, a)], [0, 1], SKShaderTileMode.Clamp);
            ctx.Canvas.DrawLine(tl, h, tail);
            head.Color = Alpha(color, a * 0.5f);
            head.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 6 * t.Unit);
            ctx.Canvas.DrawCircle(h, 6 * t.Unit, head);
            head.MaskFilter.Dispose();
            head.MaskFilter = null;
            head.Color = Alpha(SKColors.White, a);
            ctx.Canvas.DrawCircle(h, 2.2f * t.Unit, head);
        }
        tail.Shader?.Dispose();
    }
}
