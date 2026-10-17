using System.Collections.Concurrent;
using SkiaSharp;

namespace Stagecraft.Render.Text;

/// <summary>What a piece of text is for; each role maps to a bundled family.</summary>
public enum FontRole
{
    /// <summary>Captions, keycast labels, slide body text (Inter).</summary>
    Ui,

    /// <summary>Titles and big numbers (Inter, heavier cuts).</summary>
    Display,

    /// <summary>Key chips, code (JetBrains Mono).</summary>
    Mono,
}

/// <summary>
/// The bundled typefaces (assets/fonts, OFL), so videos and slides look the same on every machine instead of
/// depending on installed system fonts. Typefaces are loaded once and shared; never dispose them.
/// </summary>
public static class FontLibrary
{
    static readonly (FontRole Role, int Weight, string File)[] Faces =
    [
        (FontRole.Ui, 400, "Inter-Regular.ttf"),
        (FontRole.Ui, 500, "Inter-Medium.ttf"),
        (FontRole.Ui, 600, "Inter-SemiBold.ttf"),
        (FontRole.Ui, 700, "Inter-Bold.ttf"),
        (FontRole.Display, 600, "Inter-SemiBold.ttf"),
        (FontRole.Display, 700, "Inter-Bold.ttf"),
        (FontRole.Display, 800, "Inter-ExtraBold.ttf"),
        (FontRole.Mono, 400, "JetBrainsMono-Regular.ttf"),
        (FontRole.Mono, 500, "JetBrainsMono-Medium.ttf"),
        (FontRole.Mono, 700, "JetBrainsMono-Bold.ttf"),
    ];

    static readonly ConcurrentDictionary<string, SKTypeface> Loaded = new(StringComparer.OrdinalIgnoreCase);
    static readonly ConcurrentDictionary<SKTypeface, bool> Bundled = new();

    /// <summary>Folder holding the font files: <c>assets/fonts</c> next to the executable.</summary>
    public static string FontDirectory { get; set; } = Path.Combine(AppContext.BaseDirectory, "assets", "fonts");

    /// <summary>The bundled face for a role with the nearest available weight (falls back to a system font only if files are missing).</summary>
    public static SKTypeface Get(FontRole role, int weight = 400)
    {
        var candidates = Faces.Where(f => f.Role == role).ToList();
        var best = candidates.OrderBy(f => Math.Abs(f.Weight - weight)).ThenByDescending(f => f.Weight).First();
        return Loaded.GetOrAdd(best.File, file => Load(file, role, best.Weight));
    }

    /// <summary>True when <paramref name="face"/> came from assets/fonts rather than a system fallback.</summary>
    public static bool IsBundled(SKTypeface face) => face is not null && Bundled.ContainsKey(face);

    static SKTypeface Load(string file, FontRole role, int weight)
    {
        var path = Path.Combine(FontDirectory, file);
        if (File.Exists(path) && SKTypeface.FromFile(path) is { } face)
        {
            Bundled[face] = true;
            return face;
        }
        var family = role == FontRole.Mono ? "Consolas" : "Segoe UI";
        return SKTypeface.FromFamilyName(family, new SKFontStyle(weight, (int)SKFontStyleWidth.Normal, SKFontStyleSlant.Upright))
               ?? SKTypeface.Default;
    }
}
