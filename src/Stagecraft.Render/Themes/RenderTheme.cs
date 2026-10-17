using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using SkiaSharp;

namespace Stagecraft.Render.Themes;

/// <summary>
/// Render and slide theme tokens (spec 03 §9, spec 04 §6):
/// <c>accent</c>, <c>ink</c>, <c>paper</c>, <c>muted</c>, <c>danger</c>, <c>success</c>, fonts (<c>ui</c>, <c>display</c>, <c>mono</c>),
/// corner radii, shadow presets, caption glass blur, and keycast colors.
/// </summary>
public sealed record RenderTheme
{
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("accent")]
    public string Accent { get; init; } = "#7c5cff";

    [JsonPropertyName("ink")]
    public string Ink { get; init; } = "#f4f6fb";

    [JsonPropertyName("paper")]
    public string Paper { get; init; } = "#11131a";

    [JsonPropertyName("muted")]
    public string Muted { get; init; } = "#8b92a8";

    [JsonPropertyName("danger")]
    public string Danger { get; init; } = "#ef4444";

    [JsonPropertyName("success")]
    public string Success { get; init; } = "#22c55e";

    [JsonPropertyName("fontUi")]
    public string FontUi { get; init; } = "Segoe UI";

    [JsonPropertyName("fontDisplay")]
    public string FontDisplay { get; init; } = "Segoe UI Semibold";

    [JsonPropertyName("fontMono")]
    public string FontMono { get; init; } = "Cascadia Mono";

    [JsonPropertyName("cornerRadius")]
    public float CornerRadius { get; init; } = 14f;

    [JsonPropertyName("shadowBlur")]
    public float ShadowBlur { get; init; } = 28f;

    [JsonPropertyName("captionGlassBlur")]
    public float CaptionGlassBlur { get; init; } = 14f;

    [JsonPropertyName("keycastBg")]
    public string KeycastBg { get; init; } = "#1c1f2b";

    [JsonPropertyName("keycastFg")]
    public string KeycastFg { get; init; } = "#f4f6fb";

    [JsonIgnore]
    public string Surface => KeycastBg;

    [JsonIgnore]
    public string Accent2 => Accent;

    [JsonIgnore]
    public string Ok => Success;

    [JsonIgnore]
    public string FontBody => FontUi;

    public static SKColor ParseColor(string hex, byte? alphaOverride = null)
    {
        if (string.IsNullOrWhiteSpace(hex)) return SKColors.White;
        var s = hex.Trim().TrimStart('#');
        if (s.Length == 6 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            var r = (byte)((rgb >> 16) & 0xFF);
            var g = (byte)((rgb >> 8) & 0xFF);
            var b = (byte)(rgb & 0xFF);
            return new SKColor(r, g, b, alphaOverride ?? 255);
        }
        if (s.Length == 8 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgba))
        {
            var r = (byte)((rgba >> 24) & 0xFF);
            var g = (byte)((rgba >> 16) & 0xFF);
            var b = (byte)((rgba >> 8) & 0xFF);
            var a = alphaOverride ?? (byte)(rgba & 0xFF);
            return new SKColor(r, g, b, a);
        }
        return SKColor.TryParse(hex, out var parsed)
            ? (alphaOverride is { } ao ? parsed.WithAlpha(ao) : parsed)
            : SKColors.White;
    }

    public static readonly IReadOnlyDictionary<string, RenderTheme> BuiltIn =
        new Dictionary<string, RenderTheme>(StringComparer.OrdinalIgnoreCase)
        {
            ["midnight"] = new RenderTheme
            {
                Name = "midnight",
                Accent = "#7c5cff",
                Ink = "#f4f6fb",
                Paper = "#0e1017",
                Muted = "#8b92a8",
                Danger = "#ef4444",
                Success = "#22c55e",
                KeycastBg = "#1c1f2b",
                KeycastFg = "#f4f6fb",
            },
            ["daylight"] = new RenderTheme
            {
                Name = "daylight",
                Accent = "#4f46e5",
                Ink = "#111827",
                Paper = "#f8fafc",
                Muted = "#64748b",
                Danger = "#dc2626",
                Success = "#16a34a",
                KeycastBg = "#ffffff",
                KeycastFg = "#111827",
            },
            ["mono"] = new RenderTheme
            {
                Name = "mono",
                Accent = "#e5e7eb",
                Ink = "#fafafa",
                Paper = "#09090b",
                Muted = "#71717a",
                Danger = "#f87171",
                Success = "#a1a1aa",
                KeycastBg = "#18181b",
                KeycastFg = "#fafafa",
            },
            ["sakura"] = new RenderTheme
            {
                Name = "sakura",
                Accent = "#ec4899",
                Ink = "#fdf2f8",
                Paper = "#1f121c",
                Muted = "#f472b6",
                Danger = "#fb7185",
                Success = "#34d399",
                KeycastBg = "#331c2e",
                KeycastFg = "#fdf2f8",
            },
            ["phosphor"] = new RenderTheme
            {
                Name = "phosphor",
                Accent = "#10b981",
                Ink = "#ecfdf5",
                Paper = "#05140f",
                Muted = "#6ee7b7",
                Danger = "#f43f5e",
                Success = "#34d399",
                KeycastBg = "#0b291f",
                KeycastFg = "#ecfdf5",
            },
        };

    public static RenderTheme Resolve(string? nameOrPath)
    {
        if (string.IsNullOrWhiteSpace(nameOrPath))
        {
            return BuiltIn["midnight"];
        }
        if (BuiltIn.TryGetValue(nameOrPath.Trim(), out var theme))
        {
            return theme;
        }
        if (File.Exists(nameOrPath))
        {
            var loaded = JsonSerializer.Deserialize<RenderTheme>(File.ReadAllText(nameOrPath));
            if (loaded is not null) return loaded;
        }
        return BuiltIn["midnight"];
    }
}
