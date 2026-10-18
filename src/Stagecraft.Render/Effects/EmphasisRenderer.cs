using SkiaSharp;
using Stagecraft.Render.Directives;
using Stagecraft.Render.Geometry;
using Stagecraft.Render.Themes;

namespace Stagecraft.Render.Effects;

/// <summary>Inputs for footage-space overlays: they move with the camera, so they are mapped through it but drawn crisply on the canvas.</summary>
public sealed class FootageOverlayContext
{
    public required SKCanvas Canvas { get; init; }
    public required Func<double, double, SKPoint> ToCanvas { get; init; }

    /// <summary>Canvas px per footage px (fit × camera scale).</summary>
    public required float PixelScale { get; init; }

    /// <summary>Canvas px per 1080p px.</summary>
    public required float Unit { get; init; }

    public required RenderTheme Theme { get; init; }
    public required SKRect Frame { get; init; }

    /// <summary>The framed footage image and its footage→canvas matrix (for the magnifier loupe).</summary>
    public SKImage? Footage { get; init; }

    public SKMatrix FootageMatrix { get; init; }
}

/// <summary>
/// Emphasis (spec 03 §10): <c>highlight</c> ring/glow/box/underline with a 250 ms draw-on, <c>spotlight</c> (feathered
/// dim around the tracked rect), <c>magnify</c> loupe, <c>annotate arrow|box|circle</c> (hand-drawn with a
/// deterministic jitter, or clean) — all tracked through the camera.
/// </summary>
public static class EmphasisRenderer
{
    public static void Draw(FootageOverlayContext ctx, IReadOnlyList<RegionDirective> regions, IReadOnlyList<MagnifyDirective> loupes,
        IReadOnlyList<AnnotateDirective> notes, double t)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(regions);
        ArgumentNullException.ThrowIfNull(loupes);
        ArgumentNullException.ThrowIfNull(notes);
        foreach (var r in regions)
        {
            if (r.Kind == RegionKind.Spotlight && t >= r.T && t < r.End) Spotlight(ctx, r, t);
        }
        foreach (var r in regions)
        {
            if (r.Kind == RegionKind.Highlight && t >= r.T && t < r.End) Highlight(ctx, r, t);
        }
        foreach (var a in notes)
        {
            if (t >= a.T && t < a.T + a.Duration) Annotate(ctx, a, t);
        }
        foreach (var m in loupes)
        {
            if (t >= m.T && t < m.T + m.Duration) Magnify(ctx, m, t);
        }
    }

    static float Fade(double t, double start, double end, double fadeIn = 0.22, double fadeOut = 0.22) =>
        (float)Math.Min(Ease(Math.Clamp((t - start) / fadeIn, 0, 1)), Ease(Math.Clamp((end - t) / fadeOut, 0, 1)));

    static double Ease(double u) => 1 - Math.Pow(1 - u, 3);

    static SKRect Canvas(FootageOverlayContext ctx, Box b)
    {
        var a = ctx.ToCanvas(b.X, b.Y);
        var c = ctx.ToCanvas(b.Right, b.Bottom);
        return new SKRect(a.X, a.Y, c.X, c.Y);
    }

    static void Highlight(FootageOverlayContext ctx, RegionDirective r, double t)
    {
        var u = ctx.Unit;
        var rect = Canvas(ctx, r.Track.At(t));
        rect.Inflate(7 * u, 7 * u);
        var opacity = Fade(t, r.T, r.End, 0.12, 0.25);
        var draw = (float)Ease(Math.Clamp((t - r.T) / 0.25, 0, 1));
        var color = ctx.Theme.ResolveColor(r.Color, ctx.Theme.ResolveColor("accent"));
        var radius = Math.Min(12 * u, Math.Min(rect.Width, rect.Height) / 2);
        var canvas = ctx.Canvas;
        switch (r.Style ?? "ring")
        {
            case "box":
            {
                using var fill = new SKPaint { IsAntialias = true, Color = color.WithAlpha((byte)(46 * opacity * draw)) };
                canvas.DrawRoundRect(rect, radius, radius, fill);
                DrawOn(canvas, RoundRectPath(rect, radius), draw, Stroke(color, 2.5f * u, opacity));
                break;
            }
            case "underline":
            {
                using var line = new SKPath();
                line.MoveTo(rect.Left + 4 * u, rect.Bottom + 2 * u);
                line.LineTo(rect.Right - 4 * u, rect.Bottom + 2 * u);
                using var p = Stroke(color, 5 * u, opacity);
                p.StrokeCap = SKStrokeCap.Round;
                DrawOn(canvas, line, draw, p);
                break;
            }
            case "glow":
            {
                var pulse = 0.82f + 0.18f * (float)Math.Sin((t - r.T) * Math.PI * 2 / 1.1);
                using var glow = Stroke(color, 10 * u, opacity * 0.55f * pulse);
                glow.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 9 * u);
                canvas.DrawRoundRect(rect, radius, radius, glow);
                DrawOn(canvas, RoundRectPath(rect, radius), draw, Stroke(color, 2.5f * u, opacity));
                break;
            }
            default:
            {
                using var halo = Stroke(color, 9 * u, opacity * 0.25f);
                halo.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 4 * u);
                if (draw > 0.98f) canvas.DrawRoundRect(rect, radius, radius, halo);
                DrawOn(canvas, RoundRectPath(rect, radius), draw, Stroke(color, 3.5f * u, opacity));
                break;
            }
        }
    }

    static SKPaint Stroke(SKColor c, float width, float opacity) =>
        new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, StrokeJoin = SKStrokeJoin.Round, Color = c.WithAlpha((byte)(c.Alpha * opacity)) };

    static SKPath RoundRectPath(SKRect rect, float radius)
    {
        var p = new SKPath();
        // Start at the top centre so the draw-on sweeps around evenly.
        p.MoveTo(rect.MidX, rect.Top);
        p.ArcTo(new SKPoint(rect.Right, rect.Top), new SKPoint(rect.Right, rect.Bottom), radius);
        p.ArcTo(new SKPoint(rect.Right, rect.Bottom), new SKPoint(rect.Left, rect.Bottom), radius);
        p.ArcTo(new SKPoint(rect.Left, rect.Bottom), new SKPoint(rect.Left, rect.Top), radius);
        p.ArcTo(new SKPoint(rect.Left, rect.Top), new SKPoint(rect.MidX, rect.Top), radius);
        p.Close();
        return p;
    }

    static void DrawOn(SKCanvas canvas, SKPath path, float progress, SKPaint paint)
    {
        using (path)
        using (paint)
        {
            if (progress >= 0.999f)
            {
                canvas.DrawPath(path, paint);
                return;
            }
            using var measure = new SKPathMeasure(path, false);
            using var part = new SKPath();
            var total = 0f;
            do
            {
                total += measure.Length;
            }
            while (measure.NextContour());
            using var m2 = new SKPathMeasure(path, false);
            var remaining = total * progress;
            do
            {
                var len = m2.Length;
                m2.GetSegment(0, Math.Min(len, remaining), part, true);
                remaining -= len;
            }
            while (remaining > 0 && m2.NextContour());
            canvas.DrawPath(part, paint);
        }
    }

    static void Spotlight(FootageOverlayContext ctx, RegionDirective r, double t)
    {
        var u = ctx.Unit;
        var opacity = Fade(t, r.T, r.End, 0.3, 0.3);
        var dim = (float)Math.Clamp((r.DimPercent ?? 60) / 100.0, 0, 0.95);
        var hole = Canvas(ctx, r.Track.At(t));
        hole.Inflate(10 * u, 10 * u);
        var canvas = ctx.Canvas;
        canvas.SaveLayer(ctx.Frame, null);
        using (var shade = new SKPaint { Color = new SKColor(0, 0, 0, (byte)(255 * dim * opacity)) })
        {
            canvas.DrawRect(ctx.Frame, shade);
        }
        using (var cut = new SKPaint { IsAntialias = true, BlendMode = SKBlendMode.DstOut, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 12 * u) })
        {
            var radius = Math.Min(14 * u, Math.Min(hole.Width, hole.Height) / 2);
            canvas.DrawRoundRect(hole, radius, radius, cut);
        }
        canvas.Restore();
    }

    static void Magnify(FootageOverlayContext ctx, MagnifyDirective m, double t)
    {
        if (ctx.Footage is null) return;
        var u = ctx.Unit;
        var appear = (float)Ease(Math.Clamp((t - m.T) / 0.22, 0, 1));
        var opacity = Fade(t, m.T, m.T + m.Duration, 0.15, 0.2);
        var centre = ctx.ToCanvas(m.Target.X, m.Target.Y);
        var radius = (float)(m.Radius * u) * (0.6f + 0.4f * appear);
        var canvas = ctx.Canvas;
        var circle = new SKRoundRect(SKRect.Create(centre.X - radius, centre.Y - radius, radius * 2, radius * 2), radius);
        using (var shadow = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, (byte)(110 * opacity)), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 12 * u) })
        {
            canvas.Save();
            canvas.Translate(0, 6 * u);
            canvas.DrawRoundRect(circle, shadow);
            canvas.Restore();
        }
        canvas.Save();
        canvas.ClipRoundRect(circle, antialias: true);
        var zoom = SKMatrix.CreateScale((float)m.Scale, (float)m.Scale, centre.X, centre.Y);
        canvas.SetMatrix(canvas.TotalMatrix.PreConcat(zoom).PreConcat(ctx.FootageMatrix));
        using (var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * opacity)) })
        {
            canvas.DrawImage(ctx.Footage, 0, 0, new SKSamplingOptions(SKCubicResampler.Mitchell), paint);
        }
        canvas.Restore();
        using var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 4 * u, Color = SKColors.White.WithAlpha((byte)(235 * opacity)) };
        canvas.DrawRoundRect(circle, rim);
        using var inner = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f * u, Color = new SKColor(0, 0, 0, (byte)(60 * opacity)) };
        circle.Inflate(-2.5f * u, -2.5f * u);
        canvas.DrawRoundRect(circle, inner);
    }

    static void Annotate(FootageOverlayContext ctx, AnnotateDirective a, double t)
    {
        var u = ctx.Unit;
        var opacity = Fade(t, a.T, a.T + a.Duration, 0.05, 0.25);
        var draw = (float)Ease(Math.Clamp((t - a.T) / 0.45, 0, 1));
        var hand = a.Style == "hand-drawn";
        var rng = new Random((int)(a.T * 1000) ^ (int)a.Kind);
        var color = ctx.Theme.ResolveColor("accent");
        var points = new List<SKPoint>();
        switch (a.Kind)
        {
            case AnnotateKind.Arrow:
            {
                var from = a.From is { } f ? ctx.ToCanvas(f.X, f.Y) : ctx.ToCanvas(a.To!.Value.X - 120, a.To.Value.Y - 80);
                var to = ctx.ToCanvas(a.To!.Value.X, a.To.Value.Y);
                var dir = new SKPoint(to.X - from.X, to.Y - from.Y);
                var len = Math.Max(1, dir.Length);
                var normal = new SKPoint(-dir.Y / len, dir.X / len);
                for (var i = 0; i <= 24; i++)
                {
                    var s = i / 24f;
                    var bow = MathF.Sin(s * MathF.PI) * len * 0.12f;
                    points.Add(new SKPoint(from.X + dir.X * s * 0.96f + normal.X * bow, from.Y + dir.Y * s * 0.96f + normal.Y * bow));
                }
                break;
            }
            case AnnotateKind.Box:
            {
                var r = Canvas(ctx, a.Rect!.Value);
                r.Inflate(8 * u, 8 * u);
                SKPoint[] corners = [new(r.Left, r.Top), new(r.Right, r.Top), new(r.Right, r.Bottom), new(r.Left, r.Bottom), new(r.Left, r.Top)];
                for (var c = 0; c < 4; c++)
                {
                    for (var i = 0; i < 8; i++)
                    {
                        var s = i / 8f;
                        points.Add(new SKPoint(corners[c].X + (corners[c + 1].X - corners[c].X) * s, corners[c].Y + (corners[c + 1].Y - corners[c].Y) * s));
                    }
                }
                points.Add(new SKPoint(r.Left + (hand ? 6 * u : 0), r.Top - (hand ? 3 * u : 0)));
                break;
            }
            case AnnotateKind.Circle:
            {
                var r = Canvas(ctx, a.Rect!.Value);
                r.Inflate(r.Width * 0.14f + 8 * u, r.Height * 0.2f + 8 * u);
                for (var i = 0; i <= 40; i++)
                {
                    var ang = -MathF.PI / 2 + i / 40f * MathF.PI * 2 * (hand ? 1.06f : 1f);
                    points.Add(new SKPoint(r.MidX + MathF.Cos(ang) * r.Width / 2, r.MidY + MathF.Sin(ang) * r.Height / 2));
                }
                break;
            }
        }
        if (points.Count < 2) return;
        var jitter = hand ? 2.2f * u : 0;
        using var path = new SKPath();
        path.MoveTo(Jit(points[0]));
        for (var i = 1; i < points.Count; i++) path.LineTo(Jit(points[i]));
        SKPoint Jit(SKPoint p) => jitter == 0 ? p : new SKPoint(p.X + (float)(rng.NextDouble() - 0.5) * jitter, p.Y + (float)(rng.NextDouble() - 0.5) * jitter);

        var stroke = Stroke(color, (hand ? 4.2f : 3.6f) * u, opacity);
        stroke.StrokeCap = SKStrokeCap.Round;
        using var copy = new SKPath(path);
        DrawOn(ctx.Canvas, copy, draw, stroke);
        if (a.Kind == AnnotateKind.Arrow && draw > 0.98f)
        {
            var tip = ctx.ToCanvas(a.To!.Value.X, a.To.Value.Y);
            var prev = points[^3];
            var d = new SKPoint(tip.X - prev.X, tip.Y - prev.Y);
            var l = Math.Max(1, d.Length);
            d = new SKPoint(d.X / l, d.Y / l);
            var side = new SKPoint(-d.Y, d.X);
            using var head = new SKPath();
            head.MoveTo(tip.X - d.X * 18 * u + side.X * 10 * u, tip.Y - d.Y * 18 * u + side.Y * 10 * u);
            head.LineTo(tip);
            head.LineTo(tip.X - d.X * 18 * u - side.X * 10 * u, tip.Y - d.Y * 18 * u - side.Y * 10 * u);
            using var hp = Stroke(color, (hand ? 4.2f : 3.6f) * u, opacity);
            hp.StrokeCap = SKStrokeCap.Round;
            ctx.Canvas.DrawPath(head, hp);
        }
    }
}
