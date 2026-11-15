namespace Stagecraft.Slides.Model;

/// <summary>
/// A slide background (spec 04 §5). <see cref="Kind"/> is one of <c>auto</c> (the theme's designed default), <c>solid</c>,
/// <c>gradient</c>, <c>mesh</c>, <c>particles</c>, <c>noise</c>, <c>grid</c>, <c>image</c>, <c>video</c>, <c>footage-blurred</c>
/// or <c>lottie</c>.
/// </summary>
public sealed record SlideBackgroundSpec(
    string Kind = "auto",
    IReadOnlyList<string>? Colors = null,
    string? AnimationMode = null)
{
    /// <summary><c>linear</c> or <c>radial</c> for gradients.</summary>
    public string GradientShape { get; init; } = "linear";

    public double AngleDegrees { get; init; } = 135.0;
    public int ParticleCount { get; init; } = 48;
    public double Speed { get; init; } = 1.0;

    /// <summary>File for <c>image</c>, <c>video</c> and <c>lottie</c> backgrounds, as written in the script.</summary>
    public string? AssetPath { get; init; }

    /// <summary>Blur radius in 1080p pixels (<c>blur 8</c>); 0 = sharp.</summary>
    public double BlurRadius { get; init; }

    public bool KenBurns { get; init; }
    public bool Loop { get; init; } = true;

    /// <summary>Film grain on top of any background (<c>grain</c> flag, or <c>noise grain</c>).</summary>
    public bool Grain { get; init; }
}

/// <summary>Which part of an element's life an animation rule shapes (spec 04 §4).</summary>
public enum AnimationPhase
{
    Entrance,
    Emphasis,
    Exit,
}

/// <summary>One <c>animate &lt;element&gt; &lt;kind&gt; [d] [delay d] [stagger …] [ease …]</c> rule.</summary>
public sealed record SlideAnimationRule(
    string Target,
    string Kind = "rise",
    double DurationSeconds = 0.55,
    double DelaySeconds = 0.0,
    string StaggerMode = "none",
    double StaggerStepSeconds = 0.08,
    string Easing = "ease-out")
{
    public AnimationPhase Phase { get; init; } = SlideAnimationKinds.PhaseOf(Kind);

    /// <summary><c>count-up from &lt;n&gt;</c>.</summary>
    public double? CountFrom { get; init; }
}

/// <summary>Known animation preset names, grouped by phase (spec 04 §4).</summary>
public static class SlideAnimationKinds
{
    public static IReadOnlySet<string> Entrances { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "fade", "rise", "drop", "slide-left", "slide-right", "scale-in", "pop", "blur-in", "wipe", "mask-reveal",
        "typewriter", "scramble", "draw", "count-up", "flip", "swoop", "none",
    };

    public static IReadOnlySet<string> Emphases { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "pulse", "shine", "wiggle", "glow", "highlight",
    };

    public static AnimationPhase PhaseOf(string kind) =>
        Emphases.Contains(kind) ? AnimationPhase.Emphasis : AnimationPhase.Entrance;

    public static bool IsKnown(string kind) => Entrances.Contains(kind) || Emphases.Contains(kind);
}

/// <summary>Media inside a slide: <c>frame at take t</c>, <c>image "…"</c>, <c>video "…"</c>, <c>screenshot of &lt;target&gt; at take t</c>, <c>clip from take a to b</c>.</summary>
public sealed record SlideMediaSpec
{
    /// <summary><c>frame</c>, <c>screenshot</c>, <c>clip</c>, <c>image</c> or <c>video</c>.</summary>
    public string Kind { get; init; } = "frame";

    public double? TakeSeconds { get; init; }
    public double? TakeEndSeconds { get; init; }
    public double Speed { get; init; } = 1.0;
    public string? Path { get; init; }

    /// <summary>Selector text of <c>crop rect(&lt;target&gt;)</c> / <c>screenshot of &lt;target&gt;</c>, resolved from the take's events.</summary>
    public string? CropTarget { get; init; }

    /// <summary>Explicit crop <c>[x, y, w, h]</c> in take pixels.</summary>
    public IReadOnlyList<int>? CropRect { get; init; }

    /// <summary><c>contain</c> (whole frame, card shrinks to its aspect) or <c>cover</c> (fills the slot, crops).</summary>
    public string Fit { get; init; } = "contain";

    /// <summary>Corner radius in 1080p pixels.</summary>
    public float Rounded { get; init; } = 14f;

    /// <summary><c>none</c>, <c>soft</c> or <c>hard</c>.</summary>
    public string Shadow { get; init; } = "soft";

    public bool Loop { get; init; }
    public bool Muted { get; init; } = true;
}

/// <summary>Free placement: <c>at (x%, y%) size (w%, h%) align center rotate 4deg z 2</c> (spec 04 §2).</summary>
public sealed record SlidePlacement
{
    public double? XPercent { get; init; }
    public double? YPercent { get; init; }
    public double? WidthPercent { get; init; }
    public double? HeightPercent { get; init; }

    /// <summary>Which point of the box sits at (x, y): <c>center</c> (default), <c>top-left</c>, <c>left</c>, …</summary>
    public string Align { get; init; } = "center";

    public float RotateDegrees { get; init; }
    public int Z { get; init; }

    public bool HasPosition => XPercent is not null && YPercent is not null;
}

public sealed record SlideElement
{
    public required string Verb { get; init; }
    public string? Id { get; init; }
    public string Text { get; init; } = "";
    public IReadOnlyList<string> Items { get; init; } = [];
    public string? Label { get; init; }

    /// <summary><c>set:name</c>, e.g. <c>lucide:git-merge</c>, <c>phosphor:rocket</c>, <c>svg:path/to.svg</c>.</summary>
    public string? Icon { get; init; }

    public string? KeysChord { get; init; }
    public string? CodeLanguage { get; init; }
    public IReadOnlyList<int> HighlightLines { get; init; } = [];
    public SlideMediaSpec? Media { get; init; }
    public SlidePlacement? Placement { get; init; }

    /// <summary><c>rect</c>, <c>circle</c>, <c>line</c> or <c>arrow</c>.</summary>
    public string? ShapeKind { get; init; }

    public string? FillColor { get; init; }
    public string? StrokeColor { get; init; }
    public float StrokeWidth { get; init; } = 3f;

    /// <summary>Text colour token or hex for <c>text</c> elements.</summary>
    public string? Color { get; init; }

    /// <summary>Text size role for free <c>text</c>: <c>display</c>, <c>title</c>, <c>subtitle</c>, <c>body</c>, <c>small</c>.</summary>
    public string? SizeRole { get; init; }

    /// <summary><c>stat "3" from 0</c>: where a count-up starts.</summary>
    public double? CountFrom { get; init; }

    /// <summary>Bare words left over after parsing (e.g. <c>loop</c>, <c>muted</c>).</summary>
    public IReadOnlyList<string> Flags { get; init; } = [];

    public IReadOnlyList<SlideElement> Children { get; init; } = [];

    public bool HasFlag(string flag) => Flags.Any(f => string.Equals(f, flag, StringComparison.OrdinalIgnoreCase));

    public SlideElement? Child(string verb) =>
        Children.FirstOrDefault(c => string.Equals(c.Verb, verb, StringComparison.OrdinalIgnoreCase));
}

public sealed record SlideDefinition
{
    public string Layout { get; init; } = "hero";
    public double DurationSeconds { get; init; } = 3.0;
    public string? TransitionKind { get; init; }
    public double TransitionDurationSeconds { get; init; } = 0.4;
    public bool IsOverlay { get; init; }
    public string OverlayPosition { get; init; } = "bottom";
    public double OverlayHeightPercent { get; init; } = 34.0;

    /// <summary>Overlay card width as a share of the canvas; null = full width minus margins.</summary>
    public double? OverlayWidthPercent { get; init; }

    public bool MorphFromPrevious { get; init; }

    /// <summary>Optional slide id (<c>id "intro"</c>).</summary>
    public string? Id { get; init; }

    /// <summary>Folder that relative asset paths (logo, image, lottie) resolve against: the script's folder.</summary>
    public string? BaseDirectory { get; init; }

    public SlideBackgroundSpec Background { get; init; } = new();
    public IReadOnlyList<SlideElement> Elements { get; init; } = [];
    public IReadOnlyList<SlideAnimationRule> Animations { get; init; } = [];

    /// <summary>Problems found while parsing (unknown words, missing files); surfaced by the CLI.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    public SlideElement? FirstElement(string verb) =>
        Elements.FirstOrDefault(e => string.Equals(e.Verb, verb, StringComparison.OrdinalIgnoreCase));

    public IEnumerable<SlideElement> ElementsOf(string verb) =>
        Elements.Where(e => string.Equals(e.Verb, verb, StringComparison.OrdinalIgnoreCase));

    /// <summary>Resolves an asset path written in the script against <see cref="BaseDirectory"/>.</summary>
    public string ResolveAssetPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (Path.IsPathRooted(path) || string.IsNullOrEmpty(BaseDirectory)) return path;
        return Path.GetFullPath(Path.Combine(BaseDirectory, path));
    }
}
