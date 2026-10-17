namespace Stagecraft.Slides.Model;

public sealed record SlideBackgroundSpec(
    string Kind = "gradient",
    IReadOnlyList<string>? Colors = null,
    string? AnimationMode = null,
    double AngleDegrees = 135.0,
    int ParticleCount = 28,
    double Speed = 1.0,
    string? AssetPath = null,
    double BlurSigma = 18.0);

public sealed record SlideAnimationRule(
    string Target,
    string Kind = "rise",
    double DurationSeconds = 0.55,
    double DelaySeconds = 0.0,
    string StaggerMode = "none",
    double StaggerStepSeconds = 0.08,
    string Easing = "cubic-out");

public sealed record SlideElement
{
    public required string Verb { get; init; }
    public string? Id { get; init; }
    public string Text { get; init; } = "";
    public IReadOnlyList<string> Items { get; init; } = [];
    public string? Label { get; init; }
    public string? Icon { get; init; }
    public string? KeysChord { get; init; }
    public string? CodeLanguage { get; init; }
    public IReadOnlyList<int> HighlightLines { get; init; } = [];
    public double? TakeTimeSeconds { get; init; }
    public IReadOnlyList<int>? CropRect { get; init; }
    public float RoundedRadius { get; init; } = 12f;
    public bool SoftShadow { get; init; } = true;
    public double? FreeXPercent { get; init; }
    public double? FreeYPercent { get; init; }
    public double? FreeWidthPercent { get; init; }
    public double? FreeHeightPercent { get; init; }
    public float RotateDegrees { get; init; }
    public string? ShapeKind { get; init; }
    public string? FillColor { get; init; }
    public string? StrokeColor { get; init; }
    public IReadOnlyList<SlideElement> Children { get; init; } = [];
}

public sealed record SlideDefinition
{
    public string Layout { get; init; } = "hero";
    public double DurationSeconds { get; init; } = 3.5;
    public string? TransitionKind { get; init; }
    public double TransitionDurationSeconds { get; init; } = 0.4;
    public bool IsOverlay { get; init; }
    public string OverlayPosition { get; init; } = "bottom";
    public double OverlayHeightPercent { get; init; } = 34.0;
    public bool MorphFromPrevious { get; init; }
    public SlideBackgroundSpec Background { get; init; } = new();
    public IReadOnlyList<SlideElement> Elements { get; init; } = [];
    public IReadOnlyList<SlideAnimationRule> Animations { get; init; } = [];

    public SlideElement? FirstElement(string verb) =>
        Elements.FirstOrDefault(e => string.Equals(e.Verb, verb, StringComparison.OrdinalIgnoreCase));

    public IEnumerable<SlideElement> ElementsOf(string verb) =>
        Elements.Where(e => string.Equals(e.Verb, verb, StringComparison.OrdinalIgnoreCase));
}
