using System.Collections.Concurrent;
using SkiaSharp;
using Svg.Skia;

namespace Stagecraft.Slides.Assets;

/// <summary>A loaded logo or image: an SVG picture (original colours) or a raster image.</summary>
public sealed class SlideLogo
{
    readonly SKSvg? svg;
    readonly SKImage? image;

    internal SlideLogo(SKSvg svg) => this.svg = svg;

    internal SlideLogo(SKImage image) => this.image = image;

    public SKSize Size => svg?.Picture is { } p ? p.CullRect.Size : image is { } i ? new SKSize(i.Width, i.Height) : new SKSize(1, 1);

    public float Aspect => Size.Height <= 0 ? 1f : Size.Width / Size.Height;

    public SKImage? Image => image;

    /// <summary>The rect of <paramref name="bounds"/> this logo occupies when fitted (contain) and centred.</summary>
    public SKRect Fit(SKRect bounds)
    {
        var s = Math.Min(bounds.Width / Size.Width, bounds.Height / Size.Height);
        var w = Size.Width * s;
        var h = Size.Height * s;
        return SKRect.Create(bounds.MidX - w / 2f, bounds.MidY - h / 2f, w, h);
    }

    public void Draw(SKCanvas canvas, SKRect bounds, float opacity)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        var dest = Fit(bounds);
        using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Clamp(opacity * 255, 0, 255)), IsAntialias = true };
        if (svg?.Picture is { } picture)
        {
            var cull = picture.CullRect;
            var m = SKMatrix.CreateTranslation(-cull.Left, -cull.Top)
                .PostConcat(SKMatrix.CreateScale(dest.Width / cull.Width, dest.Height / cull.Height))
                .PostConcat(SKMatrix.CreateTranslation(dest.Left, dest.Top));
            canvas.SaveLayer(dest, paint);
            canvas.DrawPicture(picture, in m);
            canvas.Restore();
        }
        else if (image is not null)
        {
            canvas.DrawImage(image, dest, new SKSamplingOptions(SKCubicResampler.Mitchell), paint);
        }
    }
}

/// <summary>Loads <c>logo "file.svg|png"</c> and <c>image "…"</c> files (cached per path and modification time).</summary>
public static class SlideLogos
{
    static readonly ConcurrentDictionary<(string Path, DateTime Stamp), SlideLogo?> Cache = new();

    public static SlideLogo? Load(string path, List<string>? warnings)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!File.Exists(path))
        {
            warnings?.Add($"file not found: {path}");
            return null;
        }
        var logo = Cache.GetOrAdd((Path.GetFullPath(path), File.GetLastWriteTimeUtc(path)), k => Decode(k.Path));
        if (logo is null) warnings?.Add($"could not read image: {path}");
        return logo;
    }

    static SlideLogo? Decode(string path)
    {
        try
        {
            if (path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            {
                var svg = new SKSvg();
                return svg.Load(path) is null ? null : new SlideLogo(svg);
            }
            var image = SKImage.FromEncodedData(path);
            return image is null ? null : new SlideLogo(image);
        }
        catch (IOException)
        {
            return null;
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }
}
