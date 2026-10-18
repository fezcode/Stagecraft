using System.Text.Json;
using System.Text.Json.Serialization;

namespace Stagecraft.Render.Themes;

/// <summary>Background behind the framed window: <c>solid</c>, <c>linear</c>, <c>radial</c>, <c>mesh</c> or <c>studio</c> (soft gradient + noise).</summary>
public sealed record BackgroundSettings
{
    [JsonPropertyName("kind")] public string Kind { get; init; } = "studio";

    /// <summary>Colours as hex or theme tokens.</summary>
    [JsonPropertyName("colors")] public IReadOnlyList<string> Colors { get; init; } = ["#312e81", "#0f172a"];

    [JsonPropertyName("angle")] public double Angle { get; init; } = 135;

    /// <summary>Film-like noise amount 0–1 (studio look); cached, so it costs nothing per frame.</summary>
    [JsonPropertyName("noise")] public double Noise { get; init; }
}

/// <summary>Screen-Studio-style framing: padding, rounded corners, layered soft shadow, inner border.</summary>
public sealed record FrameSettings
{
    [JsonPropertyName("paddingPercent")] public double PaddingPercent { get; init; } = 6;
    [JsonPropertyName("radius")] public float Radius { get; init; } = 14;

    /// <summary><c>none</c>, <c>soft</c>, <c>deep</c>.</summary>
    [JsonPropertyName("shadow")] public string Shadow { get; init; } = "soft";

    [JsonPropertyName("border")] public bool Border { get; init; } = true;

    [JsonIgnore] public bool FullBleed => PaddingPercent <= 0.01;
}

public sealed record CursorSettings
{
    [JsonPropertyName("style")] public string Style { get; init; } = "arrow-modern";

    /// <summary>Multiplier on the natural size (≈ 26 px tall on a 1080 p canvas).</summary>
    [JsonPropertyName("size")] public double Size { get; init; } = 1.0;

    /// <summary><c>on</c>, <c>off</c> or <c>full</c>.</summary>
    [JsonPropertyName("tilt")] public string Tilt { get; init; } = "on";

    [JsonPropertyName("ripple")] public bool Ripple { get; init; } = true;
    [JsonPropertyName("trail")] public bool Trail { get; init; }
    [JsonPropertyName("stretch")] public bool Stretch { get; init; }
    [JsonPropertyName("hideWhenIdle")] public double HideWhenIdle { get; init; }
    [JsonPropertyName("autoCursor")] public bool AutoCursor { get; init; } = true;

    /// <summary>Show the hand over resolved buttons and links (part of auto-cursor).</summary>
    [JsonPropertyName("handOnHover")] public bool HandOnHover { get; init; } = true;

    [JsonPropertyName("scaleWithZoom")] public bool ScaleWithZoom { get; init; }
    [JsonPropertyName("color")] public string? Color { get; init; }

    /// <summary>Thicker outline for small, compressed outputs (GIF).</summary>
    [JsonPropertyName("highContrast")] public bool HighContrast { get; init; }

    /// <summary>Cheap cursor-only motion blur (sub-frame ghosts).</summary>
    [JsonPropertyName("motionBlur")] public bool MotionBlur { get; init; }
}

public sealed record CameraSettings
{
    [JsonPropertyName("autoZoom")] public bool AutoZoom { get; init; }
    [JsonPropertyName("autoZoomScale")] public double AutoZoomScale { get; init; } = 1.6;

    /// <summary>Anticipation dip and back-out overshoot on zooms.</summary>
    [JsonPropertyName("dramatic")] public bool Dramatic { get; init; }

    /// <summary>Radial blur proportional to the zoom speed.</summary>
    [JsonPropertyName("zoomBlur")] public bool ZoomBlur { get; init; }
}

public sealed record KeycastSettings
{
    [JsonPropertyName("enabled")] public bool Enabled { get; init; } = true;
    [JsonPropertyName("style")] public string Style { get; init; } = "pill";
    [JsonPropertyName("position")] public string Position { get; init; } = "bottom";
    [JsonPropertyName("showMouse")] public bool ShowMouse { get; init; }
    [JsonPropertyName("keyLabels")] public string KeyLabels { get; init; } = "words";
}

public sealed record CaptionSettings
{
    /// <summary>Text size multiplier (presentation: big captions).</summary>
    [JsonPropertyName("scale")] public double Scale { get; init; } = 1.0;
}

public sealed record TransitionSettings
{
    [JsonPropertyName("name")] public string Name { get; init; } = "fade";
    [JsonPropertyName("seconds")] public double Seconds { get; init; } = 0.4;
}

public sealed record EffectSettings
{
    [JsonPropertyName("vignette")] public double Vignette { get; init; }
    [JsonPropertyName("filmGrain")] public double FilmGrain { get; init; }

    /// <summary>Target aspect ratio of letterbox bars (e.g. 2.39); 0 = none.</summary>
    [JsonPropertyName("letterbox")] public double Letterbox { get; init; }

    /// <summary><c>warm</c>, <c>cool</c>, <c>teal-orange</c>, <c>mono</c>, <c>vivid</c>, or null.</summary>
    [JsonPropertyName("colorGrade")] public string? ColorGrade { get; init; }

    /// <summary>Briefly spotlight the element under every click (presentation).</summary>
    [JsonPropertyName("spotlightOnClicks")] public bool SpotlightOnClicks { get; init; }

    [JsonPropertyName("progressBar")] public bool ProgressBar { get; init; }
}

/// <summary>Output defaults a preset may impose (docs-gif: 960 px wide at 15 fps).</summary>
public sealed record OutputSettings
{
    [JsonPropertyName("maxWidth")] public int MaxWidth { get; init; }
    [JsonPropertyName("fps")] public double Fps { get; init; }
}

/// <summary>
/// A JSON bundle of render settings (spec 03 §12): theme, background, framing, cursor, camera, keycast, captions,
/// default transition, effects and output defaults. Built-ins live in <c>assets/presets/</c>; projects add their own in
/// a <c>presets/</c> folder next to the script.
/// </summary>
public sealed record RenderPreset
{
    [JsonPropertyName("name")] public required string Name { get; init; }
    [JsonPropertyName("description")] public string Description { get; init; } = "";
    [JsonPropertyName("theme")] public string Theme { get; init; } = "midnight";
    [JsonPropertyName("background")] public BackgroundSettings Background { get; init; } = new();
    [JsonPropertyName("frame")] public FrameSettings Frame { get; init; } = new();
    [JsonPropertyName("cursor")] public CursorSettings Cursor { get; init; } = new();
    [JsonPropertyName("camera")] public CameraSettings Camera { get; init; } = new();
    [JsonPropertyName("keycast")] public KeycastSettings Keycast { get; init; } = new();
    [JsonPropertyName("captions")] public CaptionSettings Captions { get; init; } = new();
    [JsonPropertyName("transition")] public TransitionSettings Transition { get; init; } = new();
    [JsonPropertyName("effects")] public EffectSettings Effects { get; init; } = new();
    [JsonPropertyName("output")] public OutputSettings Output { get; init; } = new();

    static readonly JsonSerializerOptions Json = new() { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>The bundled presets (screen-studio, minimal, presentation, docs-gif, cinematic).</summary>
    public static IReadOnlyDictionary<string, RenderPreset> BuiltIn { get; } = RenderAssets.Names("presets", ".json")
        .Select(n => Parse(RenderAssets.ReadText("presets", n, ".json")!, n))
        .ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);

    static RenderPreset Parse(string json, string source)
    {
        try
        {
            return JsonSerializer.Deserialize<RenderPreset>(json, Json)
                   ?? throw new RenderException(RenderErrorKind.Settings, $"Preset '{source}' is empty");
        }
        catch (JsonException ex)
        {
            throw new RenderException(RenderErrorKind.Settings, $"Preset '{source}' is not valid JSON: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// A preset by name (project <c>presets/</c> folders, then the installed and bundled ones) or by JSON file path.
    /// An unknown name is an error listing the available presets — never a silent fallback.
    /// </summary>
    public static RenderPreset Resolve(string? nameOrPath, IEnumerable<string>? projectDirs = null)
    {
        if (string.IsNullOrWhiteSpace(nameOrPath)) return BuiltIn["screen-studio"];
        var name = nameOrPath.Trim();
        if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && File.Exists(name)) return Parse(File.ReadAllText(name), name);
        if (RenderAssets.FindFile("presets", name, ".json", projectDirs) is { } file) return Parse(File.ReadAllText(file), file);
        if (BuiltIn.TryGetValue(name, out var preset)) return preset;
        throw new RenderException(RenderErrorKind.Settings,
            $"Unknown preset '{name}'. Available: {string.Join(", ", RenderAssets.Names("presets", ".json", projectDirs))}");
    }
}
