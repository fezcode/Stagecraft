using System.Collections.Concurrent;
using System.Globalization;
using SkiaSharp;
using Stagecraft.Render.Themes;

namespace Stagecraft.Render.Cursor;

/// <summary>One cursor's art: the vector picture plus its metadata (spec 03 §4.1).</summary>
public sealed class CursorArt
{
    readonly MiniSvg svg;
    readonly ConcurrentDictionary<(uint Color, bool Contrast), SKPicture> pictures = new();

    internal CursorArt(string name, MiniSvg svg, SKPoint? hotspotOverride)
    {
        this.svg = svg;
        Name = name;
        Hotspot = hotspotOverride ?? ParsePoint(svg.Data.GetValueOrDefault("hotspot")) ?? new SKPoint(svg.ViewBox.Left, svg.ViewBox.Top);
        Rotates = !string.Equals(svg.Data.GetValueOrDefault("rotate"), "false", StringComparison.OrdinalIgnoreCase);
        Shadow = !string.Equals(svg.Data.GetValueOrDefault("shadow"), "false", StringComparison.OrdinalIgnoreCase);
        DefaultColor = svg.Data.GetValueOrDefault("color") ?? "#ffffff";
    }

    public string Name { get; }

    /// <summary>The click point in art units (rotation pivot).</summary>
    public SKPoint Hotspot { get; }

    /// <summary>Arrows lean into motion; I-beams, crosshairs, hands and dots stay upright.</summary>
    public bool Rotates { get; }

    public bool Shadow { get; }

    /// <summary><c>currentColor</c> when the script gives none: hex or a theme token (<c>accent</c>).</summary>
    public string DefaultColor { get; }

    public SKRect Bounds => svg.ViewBox;

    /// <summary>The picture for a body colour; cached, immutable and safe to draw from several threads.</summary>
    public SKPicture Picture(SKColor current, RenderTheme theme, bool highContrast) =>
        pictures.GetOrAdd(((uint)current, highContrast), key => svg.Record(
            c => c == "currentColor" ? new SKColor(key.Color) : theme.ResolveColor(c), highContrast ? 0.9f : 0));

    static SKPoint? ParsePoint(string? s)
    {
        if (s is null) return null;
        var parts = s.Split(',', ' ');
        return parts.Length >= 2 &&
               float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) &&
               float.TryParse(parts[^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
            ? new SKPoint(x, y)
            : null;
    }
}

/// <summary>
/// The cursor set: built-in SVGs (<c>assets/cursors</c>, embedded as a fallback) and <c>custom "file.svg"</c> art,
/// loaded once and shared by all render workers.
/// </summary>
public static class CursorLibrary
{
    /// <summary>Built-in styles (spec 03 §4.1).</summary>
    public static IReadOnlyList<string> BuiltInStyles { get; } =
        ["arrow-modern", "arrow-classic", "arrow-mac", "arrow-dark", "arrow-neon", "arrow-sharp", "hand", "grab", "grabbing", "ibeam",
         "crosshair", "dot", "ring", "spotlight", "halo", "target", "magnifier", "pen", "move"];

    /// <summary>
    /// Styles the author picked for their own look: auto-cursor never swaps them for grabbing, I-beam or hand.
    /// </summary>
    public static IReadOnlySet<string> FixedStyles { get; } = new HashSet<string>(StringComparer.Ordinal)
        { "dot", "ring", "spotlight", "halo", "target", "magnifier", "pen", "move", "custom" };

    static readonly ConcurrentDictionary<string, CursorArt> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static CursorArt Get(string style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return Cache.GetOrAdd(style, s =>
        {
            var text = RenderAssets.ReadText("cursors", s, ".svg")
                       ?? throw new RenderException(RenderErrorKind.Settings,
                           $"Unknown cursor style '{s}'. Available: {string.Join(", ", BuiltInStyles)}, custom \"file.svg\"");
            return new CursorArt(s, MiniSvg.Parse(text), null);
        });
    }

    /// <summary><c>cursor custom "file.svg" [hotspot (x, y)]</c>; relative paths are looked up in the project folders.</summary>
    public static CursorArt Custom(string file, SKPoint? hotspot, IEnumerable<string>? projectDirs)
    {
        ArgumentNullException.ThrowIfNull(file);
        var path = Path.IsPathRooted(file) ? file : (projectDirs ?? []).Select(d => Path.Combine(d, file)).FirstOrDefault(File.Exists);
        if (path is null || !File.Exists(path))
        {
            throw new RenderException(RenderErrorKind.Input, $"Custom cursor '{file}' was not found next to the script or the take");
        }
        var key = $"{Path.GetFullPath(path)}|{hotspot}";
        return Cache.GetOrAdd(key, _ => new CursorArt(Path.GetFileNameWithoutExtension(path), MiniSvg.Parse(File.ReadAllText(path)), hotspot));
    }
}
