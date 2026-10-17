using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using SkiaSharp;

namespace Stagecraft.Render.Themes;

/// <summary>
/// Render and slide theme tokens (spec 03 §9, spec 04 §6), loaded from <c>assets/themes/*.json</c>:
/// colours (<c>accent</c>, <c>accent2</c>, <c>ink</c>, <c>paper</c>, <c>surface</c>, <c>muted</c>, <c>danger</c>,
/// <c>success</c>), font roles, corner radius, shadow blur, caption glass blur and keycast colours. Text is always
/// drawn with the bundled fonts (<see cref="Text.FontLibrary"/>); the font fields only name those families.
/// </summary>
public sealed record RenderTheme
{
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("accent")]
    public string Accent { get; init; } = "#7c5cff";

    [JsonPropertyName("accent2")]
    public string Accent2 { get; init; } = "#22d3ee";

    [JsonPropertyName("ink")]
    public string Ink { get; init; } = "#f4f6fb";

    [JsonPropertyName("paper")]
    public string Paper { get; init; } = "#11131a";

    [JsonPropertyName("surface")]
    public string Surface { get; init; } = "#1a1d29";

    [JsonPropertyName("muted")]
    public string Muted { get; init; } = "#8b92a8";

    [JsonPropertyName("danger")]
    public string Danger { get; init; } = "#ef4444";

    [JsonPropertyName("success")]
    public string Success { get; init; } = "#22c55e";

    /// <summary>Family of the UI role (bundled Inter).</summary>
    [JsonPropertyName("fontUi")]
    public string FontUi { get; init; } = "Inter";

    /// <summary>Family of the display role (bundled Inter, heavy cuts).</summary>
    [JsonPropertyName("fontDisplay")]
    public string FontDisplay { get; init; } = "Inter";

    /// <summary>Family of the mono role (bundled JetBrains Mono).</summary>
    [JsonPropertyName("fontMono")]
    public string FontMono { get; init; } = "JetBrains Mono";

    [JsonPropertyName("cornerRadius")]
    public float CornerRadius { get; init; } = 14f;

    [JsonPropertyName("shadowBlur")]
    public float ShadowBlur { get; init; } = 28f;

    [JsonPropertyName("captionGlassBlur")]
    public float CaptionGlassBlur { get; init; } = 18f;

    [JsonPropertyName("keycastBg")]
    public string KeycastBg { get; init; } = "#14161fe6";

    [JsonPropertyName("keycastFg")]
    public string KeycastFg { get; init; } = "#f4f6fb";

    [JsonIgnore]
    public string Ok => Success;

    [JsonIgnore]
    public string FontBody => FontUi;

    /// <summary>True when the paper is light (text and glass are tuned for it).</summary>
    [JsonIgnore]
    public bool IsLight
    {
        get
        {
            var c = ParseColor(Paper);
            return (0.2126 * c.Red + 0.7152 * c.Green + 0.0722 * c.Blue) > 140;
        }
    }

    static readonly JsonSerializerOptions Json = new() { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>The bundled themes (midnight, daylight, mono, sakura, phosphor).</summary>
    public static IReadOnlyDictionary<string, RenderTheme> BuiltIn { get; } = LoadBuiltIns();

    static Dictionary<string, RenderTheme> LoadBuiltIns()
    {
        var all = new Dictionary<string, RenderTheme>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in RenderAssets.Names("themes", ".json"))
        {
            if (RenderAssets.ReadText("themes", name, ".json") is { } text && Parse(text, name) is { } theme) all[theme.Name] = theme;
        }
        return all;
    }

    static RenderTheme? Parse(string json, string source)
    {
        try
        {
            return JsonSerializer.Deserialize<RenderTheme>(json, Json);
        }
        catch (JsonException ex)
        {
            throw new RenderException(RenderErrorKind.Settings, $"Theme '{source}' is not valid JSON: {ex.Message}", ex);
        }
    }

    /// <summary>Lenient lookup (unknown names give <c>midnight</c>); used by callers that cannot fail, like slide previews.</summary>
    public static RenderTheme Resolve(string? nameOrPath)
    {
        if (string.IsNullOrWhiteSpace(nameOrPath)) return BuiltIn["midnight"];
        try
        {
            return Load(nameOrPath);
        }
        catch (RenderException)
        {
            return BuiltIn["midnight"];
        }
    }

    /// <summary>Strict lookup by name (project <c>themes/</c> folders first) or JSON file path; unknown names are an error.</summary>
    public static RenderTheme Load(string nameOrPath, IEnumerable<string>? projectDirs = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameOrPath);
        var name = nameOrPath.Trim();
        if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && File.Exists(name))
        {
            return Parse(File.ReadAllText(name), name) ?? throw Unknown(name, projectDirs);
        }
        if (RenderAssets.FindFile("themes", name, ".json", projectDirs) is { } file) return Parse(File.ReadAllText(file), file) ?? throw Unknown(name, projectDirs);
        if (BuiltIn.TryGetValue(name, out var builtIn)) return builtIn;
        throw Unknown(name, projectDirs);
    }

    static RenderException Unknown(string name, IEnumerable<string>? dirs) =>
        new(RenderErrorKind.Settings, $"Unknown theme '{name}'. Available: {string.Join(", ", RenderAssets.Names("themes", ".json", dirs))}");

    /// <summary>A copy with <c>set theme.&lt;token&gt; &lt;colour&gt;</c> overrides applied (token names as in the language).</summary>
    public RenderTheme WithOverrides(IReadOnlyDictionary<string, string> tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        var t = this;
        foreach (var (token, value) in tokens)
        {
            var hex = ResolveColor(value).ToHex();
            t = token switch
            {
                "accent" => t with { Accent = hex },
                "accent2" => t with { Accent2 = hex },
                "ink" => t with { Ink = hex },
                "paper" => t with { Paper = hex },
                "surface" => t with { Surface = hex },
                "muted" => t with { Muted = hex },
                "danger" => t with { Danger = hex },
                "success" => t with { Success = hex },
                _ => t,
            };
        }
        return t;
    }

    /// <summary>A colour value as the language writes it: <c>#rrggbb[aa]</c>, a theme token (<c>accent</c>), <c>rgb(…)</c> or <c>hsl(…)</c>.</summary>
    public SKColor ResolveColor(string? value, SKColor? fallback = null)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback ?? ParseColor(Accent);
        var v = value.Trim();
        return v switch
        {
            "accent" => ParseColor(Accent),
            "accent2" => ParseColor(Accent2),
            "ink" => ParseColor(Ink),
            "paper" => ParseColor(Paper),
            "surface" => ParseColor(Surface),
            "muted" => ParseColor(Muted),
            "danger" => ParseColor(Danger),
            "success" => ParseColor(Success),
            _ when v.StartsWith("rgb", StringComparison.OrdinalIgnoreCase) => ParseFunction(v, hsl: false) ?? fallback ?? SKColors.White,
            _ when v.StartsWith("hsl", StringComparison.OrdinalIgnoreCase) => ParseFunction(v, hsl: true) ?? fallback ?? SKColors.White,
            _ => ParseColor(v),
        };
    }

    static SKColor? ParseFunction(string v, bool hsl)
    {
        var open = v.IndexOf('(', StringComparison.Ordinal);
        var close = v.LastIndexOf(')');
        if (open < 0 || close <= open) return null;
        var parts = v[(open + 1)..close].Split([',', ' ', '/'], StringSplitOptions.RemoveEmptyEntries)
            .Select(p => double.TryParse(p.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN)
            .ToArray();
        if (parts.Length < 3 || parts.Take(3).Any(double.IsNaN)) return null;
        var alpha = parts.Length > 3 && !double.IsNaN(parts[3]) ? (byte)Math.Clamp(parts[3] <= 1 ? parts[3] * 255 : parts[3], 0, 255) : (byte)255;
        if (!hsl) return new SKColor((byte)Math.Clamp(parts[0], 0, 255), (byte)Math.Clamp(parts[1], 0, 255), (byte)Math.Clamp(parts[2], 0, 255), alpha);
        return SKColor.FromHsl((float)parts[0], (float)parts[1], (float)parts[2], alpha);
    }

    public static SKColor ParseColor(string hex, byte? alphaOverride = null)
    {
        if (string.IsNullOrWhiteSpace(hex)) return SKColors.White;
        var s = hex.Trim().TrimStart('#');
        if (s.Length == 6 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            return new SKColor((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, alphaOverride ?? 255);
        }
        if (s.Length == 8 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgba))
        {
            return new SKColor((byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8), alphaOverride ?? (byte)rgba);
        }
        return SKColor.TryParse(hex, out var parsed)
            ? (alphaOverride is { } ao ? parsed.WithAlpha(ao) : parsed)
            : SKColors.White;
    }
}

internal static class ColorHex
{
    public static string ToHex(this SKColor c) => c.Alpha == 255
        ? string.Create(CultureInfo.InvariantCulture, $"#{c.Red:x2}{c.Green:x2}{c.Blue:x2}")
        : string.Create(CultureInfo.InvariantCulture, $"#{c.Red:x2}{c.Green:x2}{c.Blue:x2}{c.Alpha:x2}");
}
