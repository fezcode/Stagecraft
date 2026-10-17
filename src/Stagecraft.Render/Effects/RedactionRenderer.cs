using SkiaSharp;
using Stagecraft.Render.Directives;
using Stagecraft.Render.Geometry;

namespace Stagecraft.Render.Effects;

/// <summary>
/// Privacy (spec 03 §10): <c>blur</c> and <c>redact style blur|pixelate|bar</c> applied to the footage pixels inside the
/// tracked rect before framing, so nothing leaks into shadows, zoom blur or transitions. The rect follows its element
/// (interpolated <c>track.rect</c> samples) and is padded by its own speed so a moving element never peeks out.
/// </summary>
public static class RedactionRenderer
{
    public static bool AnyActive(IReadOnlyList<RegionDirective> regions, double t)
    {
        ArgumentNullException.ThrowIfNull(regions);
        foreach (var r in regions)
        {
            if (r.Kind is RegionKind.Blur or RegionKind.Redact && t >= r.T - 1e-9 && t < r.End) return true;
        }
        return false;
    }

    /// <summary>The covered rect at <paramref name="t"/>, padded for motion and clipped to the footage.</summary>
    public static Box CoveredRect(RegionDirective r, double t, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(r);
        var rect = r.Track.At(t);
        var pad = 4 + Math.Min(40, r.Track.SpeedAt(t) * 0.06);
        var b = rect.Inflate(pad, pad).Intersect(new Box(0, 0, width, height));
        // Whole pixels: an anti-aliased edge would let a half-covered pixel of the secret show through.
        var x0 = Math.Floor(b.X);
        var y0 = Math.Floor(b.Y);
        return new Box(x0, y0, Math.Ceiling(b.Right) - x0, Math.Ceiling(b.Bottom) - y0);
    }

    /// <summary>Redacts <paramref name="source"/> into <paramref name="canvas"/> (a footage-sized canvas already showing the source).</summary>
    public static void Apply(SKCanvas canvas, SKImage source, IReadOnlyList<RegionDirective> regions, double t)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(regions);
        foreach (var r in regions)
        {
            if (r.Kind is not (RegionKind.Blur or RegionKind.Redact) || t < r.T - 1e-9 || t >= r.End) continue;
            var box = CoveredRect(r, t, source.Width, source.Height);
            if (box.IsEmpty) continue;
            var rect = box.ToSk();
            var style = r.Kind == RegionKind.Blur ? "blur" : r.Style ?? "blur";
            switch (style)
            {
                case "bar":
                    Bar(canvas, rect);
                    break;
                case "pixelate":
                    Pixelate(canvas, source, rect);
                    break;
                default:
                    var sigma = r.Kind == RegionKind.Blur ? r.Radius ?? 12 : Math.Max(14, Math.Min(rect.Width, rect.Height) * 0.35);
                    Blur(canvas, source, rect, (float)sigma);
                    break;
            }
        }
    }

    static void Bar(SKCanvas canvas, SKRect rect)
    {
        using var paint = new SKPaint { IsAntialias = true, Color = new SKColor(17, 19, 24) };
        var radius = Math.Min(6, Math.Min(rect.Width, rect.Height) / 4);
        canvas.DrawRoundRect(rect, radius, radius, paint);
    }

    /// <summary>Gaussian blur of the region; the source is sampled 3σ around it so edges blur too, then clipped exactly.</summary>
    static void Blur(SKCanvas canvas, SKImage source, SKRect rect, float sigma)
    {
        var margin = sigma * 3;
        var area = SKRectI.Round(SKRect.Inflate(rect, margin, margin));
        area.Intersect(new SKRectI(0, 0, source.Width, source.Height));
        if (area.IsEmpty) return;
        using var subset = source.Subset(area);
        if (subset is null) return;
        canvas.Save();
        canvas.ClipRect(rect);
        // Opaque base first: a blur leaves no see-through edge even where the region touches the footage border.
        using (var basePaint = new SKPaint { Color = AverageColor(subset) })
        {
            canvas.DrawRect(rect, basePaint);
        }
        using var filter = SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Clamp);
        using var paint = new SKPaint { ImageFilter = filter };
        canvas.DrawImage(subset, area.Left, area.Top, paint);
        canvas.Restore();
    }

    static SKColor AverageColor(SKImage image)
    {
        var info = new SKImageInfo(1, 1, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var one = new SKBitmap(info);
        using var pixmap = one.PeekPixels();
        image.ScalePixels(pixmap, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        return one.GetPixel(0, 0);
    }

    /// <summary>Block mosaic: the region averaged down to ~10–24 px cells and scaled back up without smoothing.</summary>
    static void Pixelate(SKCanvas canvas, SKImage source, SKRect rect)
    {
        var area = SKRectI.Round(rect);
        area.Intersect(new SKRectI(0, 0, source.Width, source.Height));
        if (area.IsEmpty) return;
        var cell = Math.Clamp(Math.Min(area.Width, area.Height) / 5, 10, 24);
        var cols = Math.Max(1, (int)Math.Ceiling(area.Width / (double)cell));
        var rows = Math.Max(1, (int)Math.Ceiling(area.Height / (double)cell));
        using var subset = source.Subset(area);
        if (subset is null) return;
        var info = new SKImageInfo(cols, rows, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var small = new SKBitmap(info);
        using (var pixmap = small.PeekPixels())
        {
            subset.ScalePixels(pixmap, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
        using var smallImage = SKImage.FromBitmap(small);
        canvas.Save();
        canvas.ClipRect(rect);
        canvas.DrawImage(smallImage, SKRect.Create(area.Left, area.Top, cols * cell, rows * cell), new SKSamplingOptions(SKFilterMode.Nearest));
        canvas.Restore();
    }
}
