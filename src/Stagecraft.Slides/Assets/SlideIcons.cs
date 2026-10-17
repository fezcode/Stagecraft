using System.Collections.Concurrent;
using SkiaSharp;
using Svg.Skia;

namespace Stagecraft.Slides.Assets;

/// <summary>
/// Bundled icon sets (spec 04 §8): <c>lucide:"name"</c> (assets/icons/lucide, ISC) and <c>phosphor:"name"</c>
/// (assets/icons/phosphor, regular weight, MIT), plus <c>svg:"path"</c>. Icons are vector pictures (Svg.Skia) drawn
/// crisply at any size and recoloured with theme tokens — a flat tint, or a two-colour gradient.
/// </summary>
public static class SlideIcons
{
    static readonly ConcurrentDictionary<string, SKSvg?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Folder holding <c>lucide/</c> and <c>phosphor/</c>: <c>assets/icons</c> next to the executable.</summary>
    public static string IconDirectory { get; set; } = Path.Combine(AppContext.BaseDirectory, "assets", "icons");

    public const string Fallback = "lucide:sparkles";

    public static int Count(string set) =>
        Directory.Exists(Path.Combine(IconDirectory, set)) ? Directory.GetFiles(Path.Combine(IconDirectory, set), "*.svg").Length : 0;

    public static bool Exists(string spec, string? baseDirectory = null) => PathOf(spec, baseDirectory) is { } p && File.Exists(p);

    /// <summary>File behind an icon spec, or null for an unknown set.</summary>
    public static string? PathOf(string spec, string? baseDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var colon = spec.IndexOf(':', StringComparison.Ordinal);
        var set = colon < 0 ? "lucide" : spec[..colon].Trim().ToLowerInvariant();
        var name = (colon < 0 ? spec : spec[(colon + 1)..]).Trim().Trim('"');
        if (name.Length == 0) return null;
        return set switch
        {
            "lucide" or "phosphor" when name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 =>
                Path.Combine(IconDirectory, set, name.ToLowerInvariant() + ".svg"),
            "svg" => Path.IsPathRooted(name) || baseDirectory is null ? name : Path.GetFullPath(Path.Combine(baseDirectory, name)),
            _ => null,
        };
    }

    /// <summary>
    /// Draws an icon fitted (aspect kept, centred) into <paramref name="dest"/>, tinted with <paramref name="tint"/> or a
    /// diagonal <paramref name="tint"/> → <paramref name="tint2"/> gradient. Unknown icons draw the fallback and warn.
    /// </summary>
    public static void Draw(SKCanvas canvas, string spec, SKRect dest, SKColor tint, SKColor? tint2, List<string>? warnings,
        string? baseDirectory = null, float opacity = 1f)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        var svg = Load(spec, baseDirectory);
        if (svg?.Picture is null)
        {
            warnings?.Add($"icon `{spec}` not found (bundled sets: lucide, phosphor; or svg:\"file.svg\"); drawing `{Fallback}`.");
            svg = Load(Fallback, null);
            if (svg?.Picture is null) return;
        }

        var picture = svg.Picture;
        var cull = picture.CullRect;
        if (cull.Width <= 0 || cull.Height <= 0) return;
        var s = Math.Min(dest.Width / cull.Width, dest.Height / cull.Height);
        var matrix = SKMatrix.CreateTranslation(-cull.Left, -cull.Top)
            .PostConcat(SKMatrix.CreateScale(s, s))
            .PostConcat(SKMatrix.CreateTranslation(dest.MidX - cull.Width * s / 2f, dest.MidY - cull.Height * s / 2f));

        var alpha = (byte)Math.Clamp(opacity * 255f, 0, 255);
        using var layerPaint = new SKPaint { Color = SKColors.White.WithAlpha(alpha) };
        canvas.SaveLayer(dest, layerPaint);
        canvas.DrawPicture(picture, in matrix);
        using var tintPaint = new SKPaint { BlendMode = SKBlendMode.SrcIn, IsAntialias = true };
        if (tint2 is { } second)
        {
            tintPaint.Shader = SKShader.CreateLinearGradient(
                new SKPoint(dest.Left, dest.Top), new SKPoint(dest.Right, dest.Bottom), [tint, second], [0f, 1f], SKShaderTileMode.Clamp);
        }
        else
        {
            tintPaint.Color = tint;
        }
        canvas.DrawRect(dest, tintPaint);
        canvas.Restore();
    }

    static SKSvg? Load(string spec, string? baseDirectory)
    {
        var path = PathOf(spec, baseDirectory);
        if (path is null) return null;
        return Cache.GetOrAdd(path, p =>
        {
            if (!File.Exists(p)) return null;
            var svg = new SKSvg();
            return svg.Load(p) is null ? null : svg;
        });
    }
}
