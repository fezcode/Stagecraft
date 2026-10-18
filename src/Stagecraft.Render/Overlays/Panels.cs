using SkiaSharp;
using Stagecraft.Render.Themes;

namespace Stagecraft.Render.Overlays;

/// <summary>Shared shapes for screen-space overlays: soft shadows, frosted glass, solid pills.</summary>
public static class Panels
{
    /// <summary>A soft shadow under a rounded rect (two layers: tight contact + wide ambient).</summary>
    public static void Shadow(SKCanvas canvas, SKRoundRect shape, float unit, float opacity)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(shape);
        using var paint = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, (byte)(70 * opacity)) };
        paint.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 3 * unit);
        canvas.Save();
        canvas.Translate(0, 2 * unit);
        canvas.DrawRoundRect(shape, paint);
        canvas.Restore();
        paint.Color = new SKColor(0, 0, 0, (byte)(60 * opacity));
        paint.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 14 * unit);
        canvas.Save();
        canvas.Translate(0, 8 * unit);
        canvas.DrawRoundRect(shape, paint);
        canvas.Restore();
    }

    /// <summary>
    /// Frosted glass: the pixels behind the panel blurred (backdrop filter), tinted with the theme surface, with a
    /// hairline highlight on the edge (spec 03 §7).
    /// </summary>
    public static void Glass(SKCanvas canvas, SKRoundRect shape, RenderTheme theme, float unit, float opacity, float blurSigma, SKSurface? backdrop)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentNullException.ThrowIfNull(theme);
        // Read what is behind the panel before its shadow darkens it.
        var sigma = blurSigma * unit;
        var area = SKRectI.Round(SKRect.Inflate(shape.Rect, sigma * 3, sigma * 3));
        SKImage? behind = null;
        if (backdrop is not null)
        {
            var size = backdrop.Canvas.DeviceClipBounds;
            area.Intersect(new SKRectI(0, 0, size.Right, size.Bottom));
            if (!area.IsEmpty) behind = backdrop.Snapshot(area);
        }
        Shadow(canvas, shape, unit, opacity);
        canvas.Save();
        canvas.ClipRoundRect(shape, SKClipOperation.Intersect, antialias: true);
        if (behind is not null)
        {
            using var blur = SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Clamp);
            using var layerPaint = new SKPaint { ImageFilter = blur, Color = SKColors.White.WithAlpha((byte)(255 * opacity)) };
            canvas.DrawImage(behind, area.Left, area.Top, layerPaint);
            behind.Dispose();
        }
        var surface = RenderTheme.ParseColor(theme.Surface);
        using var tint = new SKPaint { IsAntialias = true, Color = surface.WithAlpha((byte)((theme.IsLight ? 170 : 150) * opacity)) };
        canvas.DrawRoundRect(shape, tint);
        using var sheen = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, shape.Rect.Top), new SKPoint(0, shape.Rect.Bottom),
                [SKColors.White.WithAlpha((byte)(26 * opacity)), SKColors.White.WithAlpha(0)], SKShaderTileMode.Clamp),
        };
        canvas.DrawRoundRect(shape, sheen);
        canvas.Restore();
        using var edge = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(1, unit),
            Color = (theme.IsLight ? new SKColor(0, 0, 0, 28) : new SKColor(255, 255, 255, 40)).WithAlpha((byte)((theme.IsLight ? 28 : 40) * opacity)),
        };
        canvas.DrawRoundRect(shape, edge);
    }

    /// <summary>A solid key chip / pill with a subtle top-lit gradient and a bottom edge, like a physical key.</summary>
    public static void KeyChip(SKCanvas canvas, SKRoundRect shape, SKColor fill, SKColor edge, float unit, float opacity)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(shape);
        Shadow(canvas, shape, unit, opacity * 0.9f);
        using var body = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, shape.Rect.Top), new SKPoint(0, shape.Rect.Bottom),
                [Lighten(fill, 0.06f).WithAlpha((byte)(fill.Alpha * opacity)), fill.WithAlpha((byte)(fill.Alpha * opacity))], SKShaderTileMode.Clamp),
        };
        canvas.DrawRoundRect(shape, body);
        using var stroke = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1, unit * 1.2f), Color = edge.WithAlpha((byte)(edge.Alpha * opacity)) };
        canvas.DrawRoundRect(shape, stroke);
    }

    public static SKColor Lighten(SKColor c, float amount) => new(
        (byte)Math.Clamp(c.Red + 255 * amount, 0, 255), (byte)Math.Clamp(c.Green + 255 * amount, 0, 255), (byte)Math.Clamp(c.Blue + 255 * amount, 0, 255), c.Alpha);
}
