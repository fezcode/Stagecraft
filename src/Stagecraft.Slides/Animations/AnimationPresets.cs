namespace Stagecraft.Slides.Animations;

/// <summary>Animatable element properties (spec 04 §4 timeline model).</summary>
public enum AnimProperty
{
    Opacity,
    TranslateX,
    TranslateY,
    Scale,
    ScaleY,
    Rotate,
    Blur,
    Mask,
    Reveal,
    CountUp,
    Shine,
    Glow,
    Highlight,
}

/// <summary>A value at normalised (eased) progress <see cref="At"/> ∈ [0, 1]. Translations are in 1080p pixels.</summary>
public readonly record struct Keyframe(double At, double Value);

/// <summary>Piecewise-linear keyframes of one property.</summary>
public sealed record PropertyTrack(AnimProperty Property, IReadOnlyList<Keyframe> Keys)
{
    public double Evaluate(double progress)
    {
        if (Keys.Count == 0) return AnimationPresets.RestValue(Property);
        if (progress <= Keys[0].At) return Keys[0].Value;
        for (var i = 1; i < Keys.Count; i++)
        {
            if (progress <= Keys[i].At)
            {
                var a = Keys[i - 1];
                var b = Keys[i];
                var span = b.At - a.At;
                return span <= 1e-9 ? b.Value : a.Value + (b.Value - a.Value) * ((progress - a.At) / span);
            }
        }
        return Keys[^1].Value;
    }
}

/// <summary>
/// Animation presets as keyframe tracks. Entrances run from the hidden state (progress 0) to rest (progress 1); exits play
/// an entrance backwards (spec: exits mirror entrances); emphases start and end at rest.
/// </summary>
public static class AnimationPresets
{
    static PropertyTrack T(AnimProperty p, params (double At, double V)[] keys) =>
        new(p, keys.Select(k => new Keyframe(k.At, k.V)).ToList());

    static readonly Dictionary<string, PropertyTrack[]> Entrances = new(StringComparer.OrdinalIgnoreCase)
    {
        ["none"] = [],
        ["fade"] = [T(AnimProperty.Opacity, (0, 0), (1, 1))],
        ["rise"] =
        [
            T(AnimProperty.Opacity, (0, 0), (0.55, 1)), T(AnimProperty.TranslateY, (0, 36), (1, 0)),
            T(AnimProperty.Blur, (0, 6), (0.7, 0)),
        ],
        ["drop"] = [T(AnimProperty.Opacity, (0, 0), (0.55, 1)), T(AnimProperty.TranslateY, (0, -36), (1, 0))],
        ["slide-left"] = [T(AnimProperty.Opacity, (0, 0), (0.5, 1)), T(AnimProperty.TranslateX, (0, 72), (1, 0))],
        ["slide-right"] = [T(AnimProperty.Opacity, (0, 0), (0.5, 1)), T(AnimProperty.TranslateX, (0, -72), (1, 0))],
        ["scale-in"] = [T(AnimProperty.Opacity, (0, 0), (0.6, 1)), T(AnimProperty.Scale, (0, 0.9), (1, 1))],
        ["pop"] = [T(AnimProperty.Opacity, (0, 0), (0.3, 1)), T(AnimProperty.Scale, (0, 0.5), (1, 1))],
        ["blur-in"] = [T(AnimProperty.Opacity, (0, 0), (0.7, 1)), T(AnimProperty.Blur, (0, 18), (1, 0)), T(AnimProperty.Scale, (0, 1.04), (1, 1))],
        ["wipe"] = [T(AnimProperty.Mask, (0, 0), (1, 1))],
        ["mask-reveal"] = [T(AnimProperty.Mask, (0, 0), (1, 1)), T(AnimProperty.TranslateY, (0, 48), (1, 0))],
        ["typewriter"] = [T(AnimProperty.Reveal, (0, 0), (1, 1))],
        ["scramble"] = [T(AnimProperty.Reveal, (0, 0), (1, 1)), T(AnimProperty.Opacity, (0, 0), (0.1, 1))],
        ["draw"] = [T(AnimProperty.Mask, (0, 0), (1, 1))],
        ["count-up"] = [T(AnimProperty.CountUp, (0, 0), (1, 1)), T(AnimProperty.Opacity, (0, 0), (0.25, 1))],
        // A quick, weighty entrance from below: lifts 90 px while growing from 86 % and shedding a motion blur.
        ["swoop"] =
        [
            T(AnimProperty.Opacity, (0, 0), (0.35, 1)), T(AnimProperty.TranslateY, (0, 90), (1, 0)),
            T(AnimProperty.Scale, (0, 0.86), (1, 1)), T(AnimProperty.Blur, (0, 10), (0.55, 0)),
        ],
        ["flip"] = [T(AnimProperty.Opacity, (0, 0), (0.4, 1)), T(AnimProperty.ScaleY, (0, 0), (1, 1)), T(AnimProperty.TranslateY, (0, 12), (1, 0))],
    };

    static readonly Dictionary<string, PropertyTrack[]> Emphases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["pulse"] = [T(AnimProperty.Scale, (0, 1), (0.35, 1.08), (0.7, 0.99), (1, 1))],
        ["wiggle"] = [T(AnimProperty.Rotate, (0, 0), (0.15, -4), (0.35, 4), (0.55, -3), (0.75, 2), (1, 0))],
        ["shine"] = [T(AnimProperty.Shine, (0, 0), (1, 1))],
        ["glow"] = [T(AnimProperty.Glow, (0, 0), (0.35, 1), (1, 0))],
        ["highlight"] = [T(AnimProperty.Highlight, (0, 0), (1, 1))],
    };

    public static IReadOnlyList<PropertyTrack> Entrance(string kind) =>
        Entrances.TryGetValue(kind, out var tracks) ? tracks : Entrances["fade"];

    public static IReadOnlyList<PropertyTrack> Emphasis(string kind) =>
        Emphases.TryGetValue(kind, out var tracks) ? tracks : [];

    /// <summary>Whether an emphasis keeps its final value afterwards (a highlight marker stays drawn).</summary>
    public static bool HoldsAfterEnd(string kind) => string.Equals(kind, "highlight", StringComparison.OrdinalIgnoreCase);

    public static double RestValue(AnimProperty p) => p switch
    {
        AnimProperty.Opacity or AnimProperty.Scale or AnimProperty.ScaleY or AnimProperty.Mask or AnimProperty.Reveal or AnimProperty.CountUp => 1.0,
        _ => 0.0,
    };
}
