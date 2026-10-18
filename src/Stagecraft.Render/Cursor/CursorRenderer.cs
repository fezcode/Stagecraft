using SkiaSharp;
using Stagecraft.Render.Themes;

namespace Stagecraft.Render.Cursor;

/// <summary>
/// Draws the vector cursor (spec 03 §4): the SVG art as a picture, rotated about its hotspot by the tilt, stretched
/// along the velocity, squashed on press, with a soft drop shadow, an optional tapered trail and cheap motion blur;
/// and the click ripples (accent rings, a second ring on double-click, a filled pulse and "R" badge on right-click).
/// </summary>
public static class CursorRenderer
{
    /// <summary>Canvas px per art unit at size 1 on a 1080 p canvas.</summary>
    public const float BaseScale = 1.45f;

    public sealed record Options(float PixelsPerUnit, RenderTheme Theme, bool HighContrast, bool MotionBlur, bool RightClickBadge);

    public static void DrawCursor(SKCanvas canvas, CursorSampleState state, CursorArt art, SKPoint hotspot, Options o,
        IReadOnlyList<SKPoint>? trail = null, SKPoint? previousHotspot = null)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(art);
        ArgumentNullException.ThrowIfNull(o);
        if (state.Opacity <= 0.01) return;
        var body = state.Config.Color is { } c ? o.Theme.ResolveColor(c) : o.Theme.ResolveColor(art.DefaultColor);
        var picture = art.Picture(body, o.Theme, o.HighContrast);
        var alpha = (float)state.Opacity;

        if (trail is { Count: > 1 }) DrawTrail(canvas, hotspot, trail, o, alpha);

        if (o.MotionBlur && previousHotspot is { } prev && state.SpeedPxPerSec > 300)
        {
            for (var i = 3; i >= 1; i--)
            {
                var f = i / 4f;
                var ghost = new SKPoint(hotspot.X + (prev.X - hotspot.X) * f, hotspot.Y + (prev.Y - hotspot.Y) * f);
                DrawArt(canvas, picture, art, ghost, state, o, alpha * 0.16f, shadow: false);
            }
        }
        DrawArt(canvas, picture, art, hotspot, state, o, alpha, art.Shadow);
    }

    static void DrawArt(SKCanvas canvas, SKPicture picture, CursorArt art, SKPoint hotspot, CursorSampleState s, Options o, float alpha, bool shadow)
    {
        var scale = o.PixelsPerUnit;
        var m = SKMatrix.CreateTranslation(hotspot.X, hotspot.Y);
        if (art.Rotates && Math.Abs(s.TiltDegrees) > 0.01) m = m.PreConcat(SKMatrix.CreateRotationDegrees((float)s.TiltDegrees));
        if (Math.Abs(s.StretchAlongVelocity - 1) > 1e-3 && s.SpeedPxPerSec > 1)
        {
            // Stretch along the direction of travel, squeeze across it (area preserved).
            var angle = (float)(Math.Atan2(s.VelocityY, s.VelocityX) * 180 / Math.PI);
            var k = (float)s.StretchAlongVelocity;
            m = m.PreConcat(SKMatrix.CreateRotationDegrees(angle - (art.Rotates ? (float)s.TiltDegrees : 0)))
                .PreConcat(SKMatrix.CreateScale(k, 1 / k))
                .PreConcat(SKMatrix.CreateRotationDegrees(-angle + (art.Rotates ? (float)s.TiltDegrees : 0)));
        }
        var squash = (float)s.PressSquashScale;
        m = m.PreConcat(SKMatrix.CreateScale(scale * squash, scale * squash)).PreConcat(SKMatrix.CreateTranslation(-art.Hotspot.X, -art.Hotspot.Y));

        var bounds = m.MapRect(art.Bounds);
        bounds.Inflate(8 * scale, 8 * scale);
        using var layer = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Clamp(alpha * 255, 0, 255)) };
        if (shadow)
        {
            layer.ImageFilter = SKImageFilter.CreateDropShadow(0, 1.6f * scale, 1.5f * scale, 1.5f * scale, new SKColor(0, 0, 0, 120));
        }
        canvas.SaveLayer(bounds, layer);
        canvas.Save();
        canvas.Concat(in m);
        canvas.DrawPicture(picture);
        canvas.Restore();
        canvas.Restore();
    }

    /// <summary>A tapered ribbon through the last positions, fading towards the tail.</summary>
    static void DrawTrail(SKCanvas canvas, SKPoint head, IReadOnlyList<SKPoint> trail, Options o, float alpha)
    {
        var accent = o.Theme.ResolveColor("accent");
        var points = new List<SKPoint> { head };
        points.AddRange(trail);
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
        for (var i = 1; i < points.Count; i++)
        {
            var f = 1 - i / (float)points.Count;
            paint.StrokeWidth = Math.Max(0.5f, 7 * o.PixelsPerUnit * f);
            paint.Color = accent.WithAlpha((byte)(150 * alpha * f));
            canvas.DrawLine(points[i - 1], points[i], paint);
        }
    }

    public static void DrawRipples(SKCanvas canvas, IReadOnlyList<ClickRippleState> ripples, Func<double, double, SKPoint> toCanvas, Options o)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(ripples);
        ArgumentNullException.ThrowIfNull(toCanvas);
        ArgumentNullException.ThrowIfNull(o);
        var accent = o.Theme.ResolveColor("accent");
        var u = o.PixelsPerUnit / BaseScale;
        using var paint = new SKPaint { IsAntialias = true };
        foreach (var r in ripples)
        {
            var at = toCanvas(r.Position.X, r.Position.Y);
            var p = (float)r.Progress;
            var fade = 1 - p;
            var right = r.Button == "right";

            // A soft filled pulse that shrinks away, then the expanding ring.
            paint.Style = SKPaintStyle.Fill;
            paint.Color = accent.WithAlpha((byte)((right ? 120 : 80) * fade));
            canvas.DrawCircle(at, (right ? 26 : 18) * u * (0.55f + 0.45f * p), paint);

            paint.Style = SKPaintStyle.Stroke;
            // Accent ring between a white halo and a dark rim, so it reads on any background (even an accent button).
            var radius = (8 + 40 * p) * u;
            paint.StrokeWidth = (7.5f - 3.5f * p) * u;
            paint.Color = SKColors.White.WithAlpha((byte)(190 * fade));
            canvas.DrawCircle(at, radius, paint);
            paint.StrokeWidth = (4.5f - 2.5f * p) * u;
            paint.Color = accent.WithAlpha((byte)(245 * fade));
            canvas.DrawCircle(at, radius, paint);
            paint.StrokeWidth = 1.2f * u;
            paint.Color = new SKColor(0, 0, 0, (byte)(90 * fade));
            canvas.DrawCircle(at, radius + (3.8f - 1.8f * p) * u, paint);

            if (r.IsDoubleClick)
            {
                var p2 = Math.Clamp(p * 1.35f - 0.25f, 0, 1);
                paint.StrokeWidth = (4 - 2 * p2) * u;
                paint.Color = accent.WithAlpha((byte)(220 * (1 - p2)));
                canvas.DrawCircle(at, (6 + 22 * p2) * u, paint);
            }

            if (right && o.RightClickBadge)
            {
                var badge = new SKPoint(at.X + 22 * u, at.Y - 22 * u);
                paint.Style = SKPaintStyle.Fill;
                paint.Color = accent.WithAlpha((byte)(255 * Math.Min(1, fade * 2)));
                canvas.DrawCircle(badge, 11 * u, paint);
                using var font = Text.TextKit.Font(Text.FontRole.Ui, 700, 14 * u);
                Text.TextKit.Draw(canvas, "R", badge.X, Text.TextKit.CenteredBaseline(font, badge.Y - 11 * u, 22 * u), font,
                    SKColors.White.WithAlpha((byte)(255 * Math.Min(1, fade * 2))), SKTextAlign.Center);
            }
        }
    }
}
