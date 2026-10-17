using System.Globalization;
using System.Xml.Linq;
using SkiaSharp;

namespace Stagecraft.Render.Cursor;

/// <summary>
/// A small SVG reader for cursor and logo art: <c>path</c>, <c>rect</c>, <c>circle</c>, <c>ellipse</c>, <c>line</c>,
/// <c>polygon</c>, <c>polyline</c> and <c>g</c>, with fill/stroke (hex, <c>none</c>, <c>currentColor</c>, theme tokens),
/// opacities, stroke width/join/cap and <c>translate/scale/rotate/matrix</c> transforms. Shapes stay vector paths,
/// so the art is drawn crisply at any scale and rotation. Gradients, text and filters are not supported.
/// </summary>
public sealed class MiniSvg
{
    sealed record Item(SKPath Path, string? Fill, float FillOpacity, string? Stroke, float StrokeOpacity, float StrokeWidth,
        SKStrokeJoin Join, SKStrokeCap Cap);

    readonly List<Item> items = [];

    MiniSvg(SKRect viewBox, IReadOnlyDictionary<string, string> data)
    {
        ViewBox = viewBox;
        Data = data;
    }

    public SKRect ViewBox { get; }

    /// <summary>The root's <c>data-*</c> attributes (without the prefix): hotspot, rotate, color, shadow.</summary>
    public IReadOnlyDictionary<string, string> Data { get; }

    public static MiniSvg Parse(string svgText)
    {
        ArgumentNullException.ThrowIfNull(svgText);
        XElement root;
        try
        {
            root = XElement.Parse(svgText);
        }
        catch (System.Xml.XmlException ex)
        {
            throw new RenderException(RenderErrorKind.Settings, $"Not a valid SVG: {ex.Message}", ex);
        }
        var vb = Numbers(Attr(root, "viewBox") ?? "");
        var w = Number(Attr(root, "width")) ?? (vb.Length == 4 ? vb[2] : 32);
        var h = Number(Attr(root, "height")) ?? (vb.Length == 4 ? vb[3] : 32);
        var viewBox = vb.Length == 4 ? new SKRect(vb[0], vb[1], vb[0] + vb[2], vb[1] + vb[3]) : new SKRect(0, 0, w, h);
        var data = root.Attributes().Where(a => a.Name.LocalName.StartsWith("data-", StringComparison.Ordinal))
            .ToDictionary(a => a.Name.LocalName[5..], a => a.Value, StringComparer.Ordinal);
        var svg = new MiniSvg(viewBox, data);
        svg.Walk(root, new Style("#000000", 1, null, 1, 1, SKStrokeJoin.Miter, SKStrokeCap.Butt, 1), SKMatrix.Identity);
        return svg;
    }

    sealed record Style(string? Fill, float FillOpacity, string? Stroke, float StrokeOpacity, float StrokeWidth, SKStrokeJoin Join,
        SKStrokeCap Cap, float Opacity);

    void Walk(XElement element, Style inherited, SKMatrix inheritedTransform)
    {
        foreach (var child in element.Elements())
        {
            var style = Inherit(child, inherited);
            var transform = Attr(child, "transform") is { } tf ? inheritedTransform.PreConcat(ParseTransform(tf)) : inheritedTransform;
            if (child.Name.LocalName == "g")
            {
                Walk(child, style, transform);
                continue;
            }
            var path = Shape(child);
            if (path is null) continue;
            path.Transform(transform);
            items.Add(new Item(path, style.Fill, style.FillOpacity * style.Opacity, style.Stroke, style.StrokeOpacity * style.Opacity,
                style.StrokeWidth * MathF.Sqrt(Math.Abs(transform.ScaleX * transform.ScaleY - transform.SkewX * transform.SkewY)),
                style.Join, style.Cap));
        }
    }

    static Style Inherit(XElement e, Style s) => s with
    {
        Fill = Attr(e, "fill") ?? s.Fill,
        FillOpacity = Number(Attr(e, "fill-opacity")) ?? s.FillOpacity,
        Stroke = Attr(e, "stroke") ?? s.Stroke,
        StrokeOpacity = Number(Attr(e, "stroke-opacity")) ?? s.StrokeOpacity,
        StrokeWidth = Number(Attr(e, "stroke-width")) ?? s.StrokeWidth,
        Join = Attr(e, "stroke-linejoin") switch { "round" => SKStrokeJoin.Round, "bevel" => SKStrokeJoin.Bevel, "miter" => SKStrokeJoin.Miter, _ => s.Join },
        Cap = Attr(e, "stroke-linecap") switch { "round" => SKStrokeCap.Round, "square" => SKStrokeCap.Square, "butt" => SKStrokeCap.Butt, _ => s.Cap },
        Opacity = s.Opacity * (Number(Attr(e, "opacity")) ?? 1),
    };

    static SKPath? Shape(XElement e)
    {
        float N(string name) => Number(Attr(e, name)) ?? 0;
        var p = new SKPath();
        switch (e.Name.LocalName)
        {
            case "path":
                p.Dispose();
                return SKPath.ParseSvgPathData(Attr(e, "d") ?? "");
            case "rect":
            {
                var rx = Number(Attr(e, "rx")) ?? Number(Attr(e, "ry")) ?? 0;
                var ry = Number(Attr(e, "ry")) ?? rx;
                p.AddRoundRect(SKRect.Create(N("x"), N("y"), N("width"), N("height")), rx, ry);
                return p;
            }
            case "circle":
                p.AddCircle(N("cx"), N("cy"), N("r"));
                return p;
            case "ellipse":
                p.AddOval(new SKRect(N("cx") - N("rx"), N("cy") - N("ry"), N("cx") + N("rx"), N("cy") + N("ry")));
                return p;
            case "line":
                p.MoveTo(N("x1"), N("y1"));
                p.LineTo(N("x2"), N("y2"));
                return p;
            case "polygon":
            case "polyline":
            {
                var pts = Numbers(Attr(e, "points") ?? "");
                for (var i = 0; i + 1 < pts.Length; i += 2)
                {
                    if (i == 0) p.MoveTo(pts[0], pts[1]);
                    else p.LineTo(pts[i], pts[i + 1]);
                }
                if (e.Name.LocalName == "polygon") p.Close();
                return p;
            }
            default:
                p.Dispose();
                return null;
        }
    }

    static SKMatrix ParseTransform(string text)
    {
        var m = SKMatrix.Identity;
        var rest = text;
        while (rest.IndexOf('(', StringComparison.Ordinal) is var open and > 0)
        {
            var close = rest.IndexOf(')', open);
            if (close < 0) break;
            var name = rest[..open].Trim().TrimStart(',').Trim();
            var v = Numbers(rest[(open + 1)..close]);
            var step = name switch
            {
                "translate" when v.Length >= 1 => SKMatrix.CreateTranslation(v[0], v.Length > 1 ? v[1] : 0),
                "scale" when v.Length >= 1 => SKMatrix.CreateScale(v[0], v.Length > 1 ? v[1] : v[0]),
                "rotate" when v.Length >= 3 => SKMatrix.CreateRotationDegrees(v[0], v[1], v[2]),
                "rotate" when v.Length >= 1 => SKMatrix.CreateRotationDegrees(v[0]),
                "matrix" when v.Length >= 6 => new SKMatrix(v[0], v[2], v[4], v[1], v[3], v[5], 0, 0, 1),
                _ => SKMatrix.Identity,
            };
            m = m.PreConcat(step);
            rest = rest[(close + 1)..];
        }
        return m;
    }

    /// <summary>Records the art as a picture in view-box units; <paramref name="color"/> resolves <c>currentColor</c> and tokens.</summary>
    public SKPicture Record(Func<string, SKColor> color, float extraOutline = 0)
    {
        ArgumentNullException.ThrowIfNull(color);
        using var recorder = new SKPictureRecorder();
        var bounds = ViewBox;
        bounds.Inflate(8, 8);
        var canvas = recorder.BeginRecording(bounds);
        using var paint = new SKPaint { IsAntialias = true };
        foreach (var item in items)
        {
            if (item.Fill is { } fill && fill != "none")
            {
                paint.Style = SKPaintStyle.Fill;
                paint.Color = color(fill).WithAlpha((byte)Math.Clamp(color(fill).Alpha * item.FillOpacity, 0, 255));
                canvas.DrawPath(item.Path, paint);
            }
            if (item.Stroke is { } stroke && stroke != "none")
            {
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = item.StrokeWidth + extraOutline;
                paint.StrokeJoin = item.Join;
                paint.StrokeCap = item.Cap;
                paint.Color = color(stroke).WithAlpha((byte)Math.Clamp(color(stroke).Alpha * item.StrokeOpacity, 0, 255));
                canvas.DrawPath(item.Path, paint);
            }
        }
        return recorder.EndRecording();
    }

    static string? Attr(XElement e, string name)
    {
        var a = e.Attribute(name)?.Value;
        if (a is not null) return a.Trim();
        // style="fill:#fff;stroke:#000" also works
        var style = e.Attribute("style")?.Value;
        if (style is null) return null;
        foreach (var decl in style.Split(';'))
        {
            var kv = decl.Split(':', 2);
            if (kv.Length == 2 && kv[0].Trim() == name) return kv[1].Trim();
        }
        return null;
    }

    static float? Number(string? s) =>
        s is not null && float.TryParse(s.Replace("px", "", StringComparison.Ordinal), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    static float[] Numbers(string s) =>
        [.. s.Split([' ', ',', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
            .Select(p => float.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : float.NaN)
            .Where(v => !float.IsNaN(v))];
}
