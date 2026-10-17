using SkiaSharp;
using Stagecraft.Render.Themes;

namespace Stagecraft.Render.Cursor;

/// <summary>
/// Renders the vector cursor library (<c>arrow-modern</c>, <c>arrow-classic</c>, <c>arrow-mac</c>, <c>hand</c>,
/// <c>grab</c>, <c>grabbing</c>, <c>ibeam</c>, <c>crosshair</c>, <c>dot</c>, <c>ring</c>, <c>spotlight</c>),
/// motion trails, and click ripples onto an <see cref="SKCanvas"/> (spec 03 §4).
/// </summary>
public static class CursorRenderer
{
    public static void DrawRipples(SKCanvas canvas, IReadOnlyList<ClickRippleState> ripples, RenderTheme theme, Func<double, double, SKPoint> toCanvasPoint)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(ripples);
        ArgumentNullException.ThrowIfNull(theme);
        ArgumentNullException.ThrowIfNull(toCanvasPoint);

        var accent = RenderTheme.ParseColor(theme.Accent);

        foreach (var ripple in ripples)
        {
            var pt = toCanvasPoint(ripple.Position.X, ripple.Position.Y);
            var alpha = (byte)Math.Clamp((int)((1.0 - ripple.Progress) * 210), 0, 255);
            var radius = (float)(8.0 + ripple.Progress * 28.0);

            if (string.Equals(ripple.Button, "right", StringComparison.OrdinalIgnoreCase))
            {
                using var fill = new SKPaint
                {
                    Color = accent.WithAlpha((byte)(alpha / 2)),
                    IsAntialias = true,
                    Style = SKPaintStyle.Fill,
                };
                canvas.DrawCircle(pt, radius * 0.85f, fill);
            }

            using var ringPaint = new SKPaint
            {
                Color = accent.WithAlpha(alpha),
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 2.6f,
            };
            canvas.DrawCircle(pt, radius, ringPaint);

            if (ripple.IsDoubleClick)
            {
                canvas.DrawCircle(pt, radius * 0.62f, ringPaint);
            }
        }
    }

    public static void DrawCursor(
        SKCanvas canvas,
        CursorSampleState state,
        float cursorScale,
        RenderTheme theme,
        Func<double, double, SKPoint> toCanvasPoint)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(theme);
        ArgumentNullException.ThrowIfNull(toCanvasPoint);

        if (state.Opacity <= 0.01) return;

        var alpha = (byte)Math.Clamp((int)(state.Opacity * 255), 0, 255);
        var accent = RenderTheme.ParseColor(theme.Accent, alpha);

        // Optional motion trail ghosts
        for (var i = state.TrailPoints.Count - 1; i >= 0; i--)
        {
            var tp = toCanvasPoint(state.TrailPoints[i].X, state.TrailPoints[i].Y);
            var trailAlpha = (byte)Math.Clamp((int)(alpha * 0.22 * (1.0 - (double)i / (state.TrailPoints.Count + 1))), 0, 255);
            DrawCursorGlyph(canvas, tp.X, tp.Y, state.Style, cursorScale * 0.92f, (float)state.TiltDegrees, 1f, 1f, trailAlpha, accent);
        }

        var tip = toCanvasPoint(state.Position.X, state.Position.Y);
        var scaleX = (float)(state.PressSquashScale * state.StretchAlongVelocity);
        var scaleY = (float)(state.PressSquashScale / Math.Max(0.8, state.StretchAlongVelocity));

        DrawCursorGlyph(canvas, tip.X, tip.Y, state.Style, cursorScale, (float)state.TiltDegrees, scaleX, scaleY, alpha, accent);
    }

    static void DrawCursorGlyph(
        SKCanvas canvas,
        float x,
        float y,
        string style,
        float scale,
        float tiltDeg,
        float scaleX,
        float scaleY,
        byte alpha,
        SKColor accent)
    {
        canvas.Save();
        // Pivot around the hotspot (x, y) so the click tip never moves (spec 03 §4.3)
        canvas.Translate(x, y);
        if (Math.Abs(tiltDeg) > 0.05f)
        {
            canvas.RotateDegrees(tiltDeg);
        }
        canvas.Scale(scale * scaleX, scale * scaleY);

        var normStyle = style.ToLowerInvariant();
        if (normStyle == "dot")
        {
            using var halo = new SKPaint { Color = accent.WithAlpha((byte)(alpha * 0.35f)), IsAntialias = true, Style = SKPaintStyle.Fill };
            using var core = new SKPaint { Color = accent.WithAlpha(alpha), IsAntialias = true, Style = SKPaintStyle.Fill };
            using var ring = new SKPaint { Color = SKColors.White.WithAlpha(alpha), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.8f };
            canvas.DrawCircle(0, 0, 14f, halo);
            canvas.DrawCircle(0, 0, 7f, core);
            canvas.DrawCircle(0, 0, 7f, ring);
            canvas.Restore();
            return;
        }

        if (normStyle is "ring" or "spotlight")
        {
            var r = normStyle == "spotlight" ? 26f : 11f;
            using var stroke = new SKPaint { Color = accent.WithAlpha(alpha), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.4f };
            canvas.DrawCircle(0, 0, r, stroke);
            canvas.Restore();
            return;
        }

        if (normStyle == "ibeam")
        {
            using var beam = new SKPaint { Color = SKColors.White.WithAlpha(alpha), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2f };
            canvas.DrawLine(0, -9f, 0, 9f, beam);
            canvas.DrawLine(-4f, -9f, 4f, -9f, beam);
            canvas.DrawLine(-4f, 9f, 4f, 9f, beam);
            canvas.Restore();
            return;
        }

        if (normStyle == "crosshair")
        {
            using var ch = new SKPaint { Color = SKColors.White.WithAlpha(alpha), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.8f };
            canvas.DrawLine(-9f, 0, 9f, 0, ch);
            canvas.DrawLine(0, -9f, 0, 9f, ch);
            canvas.Restore();
            return;
        }

        using var path = BuildCursorPath(normStyle);

        // Soft drop shadow
        using (var shadow = new SKPaint
        {
            Color = new SKColor(0, 0, 0, (byte)(alpha * 0.45f)),
            IsAntialias = true,
            Style = SKPaintStyle.Fill,
            ImageFilter = SKImageFilter.CreateDropShadowOnly(1.5f, 2.5f, 3.0f, 3.0f, new SKColor(0, 0, 0, (byte)(alpha * 0.55f))),
        })
        {
            canvas.DrawPath(path, shadow);
        }

        using (var fill = new SKPaint
        {
            Color = new SKColor(255, 255, 255, alpha),
            IsAntialias = true,
            Style = SKPaintStyle.Fill,
        })
        using (var outline = new SKPaint
        {
            Color = new SKColor(18, 18, 24, alpha),
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.6f,
            StrokeJoin = SKStrokeJoin.Round,
        })
        {
            canvas.DrawPath(path, fill);
            canvas.DrawPath(path, outline);
        }

        canvas.Restore();
    }

    static SKPath BuildCursorPath(string style)
    {
        var path = new SKPath();
        if (style is "grab" or "grabbing" or "hand")
        {
            // Rounded hand/grab palm centered near hotspot
            path.AddRoundRect(new SKRect(-5f, 0f, 11f, 16f), 4f, 4f);
            return path;
        }

        // Default arrow-modern / arrow-classic / arrow-mac with tip at (0, 0)
        path.MoveTo(0f, 0f);
        path.LineTo(0f, 17.5f);
        path.LineTo(4.8f, 13.2f);
        path.LineTo(8.2f, 20.0f);
        path.LineTo(11.0f, 18.5f);
        path.LineTo(7.6f, 11.7f);
        path.LineTo(13.8f, 11.7f);
        path.Close();
        return path;
    }
}
