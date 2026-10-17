using System.Text.Json;
using System.Text.Json.Serialization;

namespace Stagecraft.Render.Themes;

/// <summary>
/// Render preset bundling theme, framing, cursor style/tilt, camera behaviour, keycast style, and default transition (spec 03 §12).
/// </summary>
public sealed record RenderPreset
{
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("theme")]
    public string Theme { get; init; } = "midnight";

    [JsonPropertyName("backgroundKind")]
    public string BackgroundKind { get; init; } = "gradient"; // solid | gradient | studio | full-bleed

    [JsonPropertyName("backgroundColorA")]
    public string BackgroundColorA { get; init; } = "#1e1b4b";

    [JsonPropertyName("backgroundColorB")]
    public string BackgroundColorB { get; init; } = "#0f172a";

    [JsonPropertyName("framePaddingPercent")]
    public double FramePaddingPercent { get; init; } = 6.0;

    [JsonPropertyName("frameCornerRadius")]
    public float FrameCornerRadius { get; init; } = 14f;

    [JsonPropertyName("frameShadow")]
    public bool FrameShadow { get; init; } = true;

    [JsonPropertyName("cursorStyle")]
    public string CursorStyle { get; init; } = "arrow-modern";

    [JsonPropertyName("cursorSize")]
    public float CursorSize { get; init; } = 1.6f;

    [JsonPropertyName("cursorTilt")]
    public string CursorTilt { get; init; } = "natural"; // off | natural | full

    [JsonPropertyName("cursorRipple")]
    public bool CursorRipple { get; init; } = true;

    [JsonPropertyName("autoCursor")]
    public bool AutoCursor { get; init; } = true;

    [JsonPropertyName("autoZoom")]
    public bool AutoZoom { get; init; } = true;

    [JsonPropertyName("dramaticCamera")]
    public bool DramaticCamera { get; init; }

    [JsonPropertyName("keycastStyle")]
    public string KeycastStyle { get; init; } = "pill"; // pill | bar | minimal | off

    [JsonPropertyName("defaultTransition")]
    public string DefaultTransition { get; init; } = "fade";

    [JsonPropertyName("defaultTransitionDuration")]
    public double DefaultTransitionDuration { get; init; } = 0.4;

    [JsonPropertyName("letterbox")]
    public bool Letterbox { get; init; }

    [JsonPropertyName("spotlightOnClicks")]
    public bool SpotlightOnClicks { get; init; }

    public static readonly IReadOnlyDictionary<string, RenderPreset> BuiltIn =
        new Dictionary<string, RenderPreset>(StringComparer.OrdinalIgnoreCase)
        {
            ["screen-studio"] = new RenderPreset
            {
                Name = "screen-studio",
                Theme = "midnight",
                BackgroundKind = "studio",
                BackgroundColorA = "#1e1b4b",
                BackgroundColorB = "#0f172a",
                FramePaddingPercent = 6.0,
                FrameCornerRadius = 14f,
                FrameShadow = true,
                CursorStyle = "arrow-modern",
                CursorSize = 1.7f,
                CursorTilt = "natural",
                CursorRipple = true,
                AutoCursor = true,
                AutoZoom = true,
                KeycastStyle = "pill",
                DefaultTransition = "fade",
                DefaultTransitionDuration = 0.4,
            },
            ["minimal"] = new RenderPreset
            {
                Name = "minimal",
                Theme = "mono",
                BackgroundKind = "full-bleed",
                FramePaddingPercent = 0.0,
                FrameCornerRadius = 0f,
                FrameShadow = false,
                CursorStyle = "arrow-classic",
                CursorSize = 1.3f,
                CursorTilt = "off",
                CursorRipple = false,
                AutoCursor = false,
                AutoZoom = false,
                KeycastStyle = "minimal",
                DefaultTransition = "cut",
                DefaultTransitionDuration = 0.0,
            },
            ["presentation"] = new RenderPreset
            {
                Name = "presentation",
                Theme = "daylight",
                BackgroundKind = "gradient",
                BackgroundColorA = "#e0e7ff",
                BackgroundColorB = "#f8fafc",
                FramePaddingPercent = 5.0,
                FrameCornerRadius = 16f,
                FrameShadow = true,
                CursorStyle = "dot",
                CursorSize = 1.8f,
                CursorTilt = "off",
                CursorRipple = true,
                AutoCursor = false,
                AutoZoom = false,
                SpotlightOnClicks = true,
                KeycastStyle = "pill",
                DefaultTransition = "dip-to-black",
                DefaultTransitionDuration = 0.5,
            },
            ["docs-gif"] = new RenderPreset
            {
                Name = "docs-gif",
                Theme = "midnight",
                BackgroundKind = "solid",
                BackgroundColorA = "#0f172a",
                BackgroundColorB = "#0f172a",
                FramePaddingPercent = 3.0,
                FrameCornerRadius = 10f,
                FrameShadow = false,
                CursorStyle = "arrow-modern",
                CursorSize = 1.8f,
                CursorTilt = "natural",
                CursorRipple = true,
                AutoCursor = true,
                AutoZoom = false,
                KeycastStyle = "bar",
                DefaultTransition = "cut",
                DefaultTransitionDuration = 0.0,
            },
            ["cinematic"] = new RenderPreset
            {
                Name = "cinematic",
                Theme = "midnight",
                BackgroundKind = "gradient",
                BackgroundColorA = "#18181b",
                BackgroundColorB = "#09090b",
                FramePaddingPercent = 7.0,
                FrameCornerRadius = 16f,
                FrameShadow = true,
                CursorStyle = "arrow-modern",
                CursorSize = 1.6f,
                CursorTilt = "natural",
                CursorRipple = true,
                AutoCursor = true,
                AutoZoom = true,
                DramaticCamera = true,
                Letterbox = true,
                KeycastStyle = "pill",
                DefaultTransition = "whip-pan",
                DefaultTransitionDuration = 0.45,
            },
        };

    public static RenderPreset Resolve(string? nameOrPath)
    {
        if (string.IsNullOrWhiteSpace(nameOrPath))
        {
            return BuiltIn["screen-studio"];
        }
        if (BuiltIn.TryGetValue(nameOrPath.Trim(), out var preset))
        {
            return preset;
        }
        if (File.Exists(nameOrPath))
        {
            var loaded = JsonSerializer.Deserialize<RenderPreset>(File.ReadAllText(nameOrPath));
            if (loaded is not null) return loaded;
        }
        return BuiltIn["screen-studio"];
    }
}
