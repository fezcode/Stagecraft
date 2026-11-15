using System.Globalization;
using Stagecraft.Slides.Model;

namespace Stagecraft.Slides.Animations;

/// <summary>The combined property values of an element at one instant. Offsets are in canvas pixels.</summary>
public sealed record ElementAnimationState(
    float Opacity,
    float OffsetX,
    float OffsetY,
    float ScaleX,
    float ScaleY,
    float RotationDegrees,
    float BlurSigma,
    float MaskProgress,
    float TextRevealProgress,
    double CountUpFactor,
    float ShineProgress,
    float HighlightSweepProgress,
    string Kind)
{
    public float Glow { get; init; }

    /// <summary>Count-up start value (<c>from n</c>).</summary>
    public double CountFrom { get; init; }

    public static ElementAnimationState Rest { get; } = new(1, 0, 0, 1, 1, 0, 0, 1, 1, 1, 0, 0, "none");

    public bool IsVisible => Opacity > 0.004f && MaskProgress > 0.001f && ScaleY > 0.001f;
}

/// <summary>What an animation rule can address: a role (<c>title</c>), extra names (<c>bullets</c>, <c>stats</c>) and an id.</summary>
public sealed record AnimationTarget(string Role, IReadOnlyList<string> Names, string? Id = null)
{
    public static AnimationTarget Of(string role, string? id = null, params string[] names) => new(role, [role, .. names], id);

    public bool Matches(string ruleTarget)
    {
        if (Id is not null && string.Equals(Id, ruleTarget, StringComparison.OrdinalIgnoreCase)) return true;
        var t = Singular(ruleTarget);
        return Names.Any(n => string.Equals(Singular(n), t, StringComparison.OrdinalIgnoreCase));
    }

    static string Singular(string s) => s.Length > 3 && s.EndsWith('s') ? s[..^1] : s;
}

/// <summary>Position of the thing being animated inside its element, for staggering.</summary>
public readonly record struct StaggerIndex(int Item = 0, int Line = 0, int Word = 0, int Char = 0);

/// <summary>
/// Deterministic element animation (spec 04 §4): every matching rule contributes keyframed property values —
/// entrances (or the role's designed default), emphases and exits (explicit, or the automatic 250 ms fade) combine
/// multiplicatively (opacity, scale, mask) or additively (offsets, rotation, blur).
/// </summary>
public static class SlideAnimationEngine
{
    public const double AutoExitSeconds = 0.25;

    /// <summary>Compatibility entry: a slot name, optional id and item stagger index.</summary>
    public static ElementAnimationState Evaluate(
        SlideDefinition slide,
        string slotName,
        string? elementId,
        double elapsedSeconds,
        double slideDurationSeconds,
        int staggerIndex = 0) =>
        Evaluate(slide, AnimationTarget.Of(slotName, elementId), elapsedSeconds, slideDurationSeconds, new StaggerIndex(Item: staggerIndex));

    public static ElementAnimationState Evaluate(
        SlideDefinition slide,
        AnimationTarget target,
        double t,
        double slideDuration,
        StaggerIndex index,
        float unit = 1f,
        bool suppressExit = false,
        bool skipEntrance = false)
    {
        ArgumentNullException.ThrowIfNull(slide);
        ArgumentNullException.ThrowIfNull(target);
        var rules = RulesFor(slide, target);
        var acc = new Accumulator();

        var entrances = rules.Where(r => r.Phase == AnimationPhase.Entrance).ToList();
        if (entrances.Count == 0) entrances = DefaultEntrances(target.Role).ToList();
        if (!skipEntrance)
        {
            foreach (var r in entrances)
            {
                var start = r.DelaySeconds + StaggerOffset(r, index);
                var p = SlideEasing.Evaluate(r.Easing, Progress(t, start, r.DurationSeconds), r.DurationSeconds);
                acc.Apply(AnimationPresets.Entrance(r.Kind), p);
                acc.Kind ??= r.Kind;
                acc.CountFrom = r.CountFrom ?? acc.CountFrom;
            }
        }

        foreach (var r in rules.Where(r => r.Phase == AnimationPhase.Emphasis))
        {
            var start = r.DelaySeconds + StaggerOffset(r, index);
            var raw = (t - start) / Math.Max(0.01, r.DurationSeconds);
            if (raw <= 0 || (raw >= 1 && !AnimationPresets.HoldsAfterEnd(r.Kind))) continue;
            acc.Apply(AnimationPresets.Emphasis(r.Kind), SlideEasing.Evaluate(r.Easing, raw, r.DurationSeconds));
        }

        if (!suppressExit)
        {
            var exits = rules.Where(r => r.Phase == AnimationPhase.Exit).ToList();
            if (exits.Count == 0 && slideDuration > 0.6)
            {
                exits.Add(new SlideAnimationRule(target.Role, "fade", AutoExitSeconds, 0, "none", 0, "ease-in") { Phase = AnimationPhase.Exit });
            }
            foreach (var r in exits)
            {
                // Exits end at the slide end (minus `delay`); staggered items leave in order.
                var end = slideDuration - r.DelaySeconds;
                var start = end - r.DurationSeconds - StaggerOffset(r, index) * 0.5;
                var raw = Math.Clamp((t - start) / Math.Max(0.01, r.DurationSeconds), 0, 1);
                if (raw <= 0) continue;
                acc.Apply(AnimationPresets.Entrance(r.Kind), 1.0 - SlideEasing.Evaluate(r.Easing, raw, r.DurationSeconds));
            }
        }

        return acc.ToState(unit);
    }

    /// <summary>Text stagger unit the element's entrance asks for: <c>words</c>, <c>chars</c>, <c>lines</c> or <c>none</c>.</summary>
    public static string TextStagger(SlideDefinition slide, AnimationTarget target)
    {
        ArgumentNullException.ThrowIfNull(slide);
        var entrances = RulesFor(slide, target).Where(r => r.Phase == AnimationPhase.Entrance).ToList();
        if (entrances.Count == 0) entrances = DefaultEntrances(target.Role).ToList();
        return entrances.Select(r => r.StaggerMode).FirstOrDefault(m => m is "words" or "chars" or "lines") ?? "none";
    }

    /// <summary>When every entrance of the target (with <paramref name="index"/> as its last stagger position) has finished.</summary>
    public static double SettledTime(SlideDefinition slide, AnimationTarget target, StaggerIndex index)
    {
        ArgumentNullException.ThrowIfNull(slide);
        var rules = RulesFor(slide, target);
        var relevant = rules.Where(r => r.Phase == AnimationPhase.Entrance).ToList();
        if (relevant.Count == 0) relevant = DefaultEntrances(target.Role).ToList();
        relevant.AddRange(rules.Where(r => r.Phase == AnimationPhase.Emphasis && AnimationPresets.HoldsAfterEnd(r.Kind)));
        return relevant.Count == 0 ? 0 : relevant.Max(r => r.DelaySeconds + StaggerOffset(r, index) + r.DurationSeconds);
    }

    static List<SlideAnimationRule> RulesFor(SlideDefinition slide, AnimationTarget target) =>
        slide.Animations.Where(a => target.Matches(a.Target)).ToList();

    static double StaggerOffset(SlideAnimationRule r, StaggerIndex i) => r.StaggerMode switch
    {
        "items" => i.Item * r.StaggerStepSeconds,
        "words" => (i.Word + i.Item) * r.StaggerStepSeconds,
        "chars" => (i.Char + i.Item) * r.StaggerStepSeconds,
        "lines" => (i.Line + i.Item) * r.StaggerStepSeconds,
        _ => 0,
    };

    static double Progress(double t, double start, double duration) =>
        Math.Clamp((t - start) / Math.Max(0.01, duration), 0.0, 1.0);

    /// <summary>The designed default choreography per role when the script gives no entrance.</summary>
    public static IEnumerable<SlideAnimationRule> DefaultEntrances(string role) => role switch
    {
        "kicker" => [new("kicker", "rise", 0.6, 0.0, "none", 0, "expo-out")],
        "title" => [new("title", "rise", 0.8, 0.12, "words", 0.055, "expo-out")],
        "subtitle" or "body" => [new(role, "rise", 0.7, 0.4, "none", 0, "expo-out")],
        "bullet" => [new("bullet", "rise", 0.6, 0.45, "items", 0.1, "expo-out")],
        "icon" or "logo" => [new(role, "pop", 0.6, 0.0, "none", 0, "back-out")],
        "chip" => [new("chip", "pop", 0.5, 0.75, "items", 0.08, "back-out")],
        "media" => [new("media", "scale-in", 0.9, 0.3, "items", 0.12, "expo-out"), new("media", "rise", 0.9, 0.3, "items", 0.12, "expo-out")],
        "stat" => [new("stat", "count-up", 1.2, 0.25, "items", 0.14, "expo-out"), new("stat", "rise", 0.7, 0.25, "items", 0.14, "expo-out")],
        "card" => [new("card", "rise", 0.7, 0.3, "items", 0.11, "expo-out")],
        "keycard" => [new("keycard", "swoop", 0.65, 0.25, "items", 0.12, "expo-out")],
        "qr" => [new("qr", "scale-in", 0.7, 0.5, "none", 0, "expo-out")],
        "divider" or "connector" => [new(role, "draw", 0.9, 0.35, "none", 0, "ease-in-out")],
        "quote" => [new("quote", "rise", 0.8, 0.1, "words", 0.035, "expo-out")],
        "author" => [new("author", "rise", 0.6, 0.75, "none", 0, "expo-out")],
        "code" => [new("code", "rise", 0.6, 0.25, "lines", 0.05, "expo-out")],
        "label" => [new("label", "rise", 0.6, 0.2, "none", 0, "expo-out")],
        "background" or "decor" => [new(role, "fade", 1.2, 0.2, "none", 0, "ease-out")],
        "overlay" => [new("overlay", "rise", 0.6, 0, "none", 0, "expo-out")],
        _ => [new(role, "fade", 0.5, 0.15, "none", 0, "ease-out")],
    };

    /// <summary>Text for typewriter (prefix) and scramble (resolved prefix + deterministic noise) reveals.</summary>
    public static string FormatAnimatedText(string text, ElementAnimationState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (string.IsNullOrEmpty(text)) return "";
        if (state.TextRevealProgress >= 0.999f) return text;
        if (state.Kind == "typewriter")
        {
            var count = Math.Clamp((int)Math.Round(text.Length * state.TextRevealProgress), 0, text.Length);
            return text[..count];
        }
        if (state.Kind == "scramble")
        {
            var resolved = Math.Clamp((int)Math.Floor(text.Length * state.TextRevealProgress), 0, text.Length);
            const string glyphs = "ABCDEFGHJKLMNPQRSTUVWXYZ0123456789#$%&*";
            var chars = text.ToCharArray();
            var tick = (int)(state.TextRevealProgress * 30);
            for (var i = resolved; i < chars.Length; i++)
            {
                if (!char.IsWhiteSpace(chars[i])) chars[i] = glyphs[(i * 31 + tick * 17) % glyphs.Length];
            }
            return new string(chars);
        }
        return text;
    }

    /// <summary>Counts the first number in <paramref name="rawStat"/> up from <paramref name="from"/>, keeping prefix, suffix and decimals.</summary>
    public static string FormatCountUpStat(string rawStat, double factor, double from = 0)
    {
        ArgumentNullException.ThrowIfNull(rawStat);
        if (factor >= 0.999) return rawStat;
        var start = rawStat.IndexOfAny("0123456789".ToCharArray());
        if (start < 0) return rawStat;
        var end = start;
        while (end < rawStat.Length && (char.IsDigit(rawStat[end]) || rawStat[end] is '.' or ',')) end++;
        var numberText = rawStat[start..end].TrimEnd('.', ',');
        end = start + numberText.Length;
        if (!double.TryParse(numberText.Replace(",", "", StringComparison.Ordinal), NumberStyles.Float, CultureInfo.InvariantCulture, out var target)) return rawStat;
        var value = from + (target - from) * Math.Clamp(factor, 0, 1);
        var dot = numberText.IndexOf('.', StringComparison.Ordinal);
        var decimals = dot < 0 ? 0 : numberText.Length - dot - 1;
        var format = (numberText.Contains(',', StringComparison.Ordinal) ? "#,0" : "0") + (decimals > 0 ? "." + new string('0', decimals) : "");
        var shown = Math.Round(value, decimals, MidpointRounding.AwayFromZero).ToString(format, CultureInfo.InvariantCulture);
        return rawStat[..start] + shown + rawStat[end..];
    }

    sealed class Accumulator
    {
        double opacity = 1, tx, ty, scale = 1, scaleY = 1, rotate, blur, mask = 1, reveal = 1, count = 1, shine, glow, highlight;
        public string? Kind;
        public double CountFrom;

        public void Apply(IReadOnlyList<PropertyTrack> tracks, double p)
        {
            foreach (var track in tracks)
            {
                var v = track.Evaluate(p);
                switch (track.Property)
                {
                    case AnimProperty.Opacity: opacity *= v; break;
                    case AnimProperty.TranslateX: tx += v; break;
                    case AnimProperty.TranslateY: ty += v; break;
                    case AnimProperty.Scale: scale *= v; break;
                    case AnimProperty.ScaleY: scaleY *= v; break;
                    case AnimProperty.Rotate: rotate += v; break;
                    case AnimProperty.Blur: blur += v; break;
                    case AnimProperty.Mask: mask *= v; break;
                    case AnimProperty.Reveal: reveal = Math.Min(reveal, v); break;
                    case AnimProperty.CountUp: count = Math.Min(count, v); break;
                    case AnimProperty.Shine: shine = Math.Max(shine, v); break;
                    case AnimProperty.Glow: glow = Math.Max(glow, v); break;
                    case AnimProperty.Highlight: highlight = Math.Max(highlight, v); break;
                }
            }
        }

        public ElementAnimationState ToState(float unit) => new(
            (float)Math.Clamp(opacity, 0, 1), (float)(tx * unit), (float)(ty * unit), (float)scale, (float)(scale * scaleY),
            (float)rotate, (float)(blur * unit), (float)Math.Clamp(mask, 0, 1), (float)Math.Clamp(reveal, 0, 1), Math.Clamp(count, 0, 1),
            (float)shine, (float)highlight, Kind ?? "none")
        {
            Glow = (float)glow,
            CountFrom = CountFrom,
        };
    }
}
