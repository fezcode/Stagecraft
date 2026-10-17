using System.Globalization;
using Stagecraft.Slides.Model;

namespace Stagecraft.Slides.Animations;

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
    string Kind);

/// <summary>
/// Evaluates deterministic element animations (entrance, emphasis, automatic exit, and stagger) at elapsed slide time <c>t</c> (spec 04 §4).
/// </summary>
public static class SlideAnimationEngine
{
    public static ElementAnimationState Evaluate(
        SlideDefinition slide,
        string slotName,
        string? elementId,
        double elapsedSeconds,
        double slideDurationSeconds,
        int staggerIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(slide);
        var rule = slide.Animations.FirstOrDefault(a =>
                       (!string.IsNullOrEmpty(elementId) && string.Equals(a.Target, elementId, StringComparison.OrdinalIgnoreCase)) ||
                       string.Equals(a.Target, slotName, StringComparison.OrdinalIgnoreCase) ||
                       (slotName == "stat" && string.Equals(a.Target, "stats", StringComparison.OrdinalIgnoreCase)))
                   ?? DefaultRuleForSlot(slotName);

        var startDelay = rule.DelaySeconds + staggerIndex * (rule.StaggerMode != "none" ? rule.StaggerStepSeconds : 0.0);
        var dur = Math.Max(0.05, rule.DurationSeconds);
        var rawProgress = Math.Clamp((elapsedSeconds - startDelay) / dur, 0.0, 1.0);
        var eased = ApplyEasing(rawProgress, rule.Easing, rule.Kind);

        // Automatic 250 ms exit fade at slide end (spec 04 §4)
        var exitFade = 1.0f;
        var remaining = slideDurationSeconds - elapsedSeconds;
        if (slideDurationSeconds > 0.6 && remaining < 0.25 && remaining >= 0)
        {
            exitFade = (float)Math.Clamp(remaining / 0.25, 0.0, 1.0);
        }

        var opacity = (float)Math.Clamp(rawProgress * 1.5, 0.0, 1.0);
        var offsetX = 0f;
        var offsetY = 0f;
        var scaleX = 1f;
        var scaleY = 1f;
        var rotDeg = 0f;
        var blur = 0f;
        var maskProg = 1f;
        var textProg = 1f;
        var countUp = 1.0;
        var shine = 0f;
        var highlightSweep = 0f;

        switch (rule.Kind.ToLowerInvariant())
        {
            case "fade":
                opacity = (float)eased;
                break;

            case "rise":
                opacity = (float)Math.Clamp(rawProgress * 1.6, 0.0, 1.0);
                offsetY = (float)((1.0 - eased) * 28.0);
                break;

            case "drop":
                opacity = (float)Math.Clamp(rawProgress * 1.6, 0.0, 1.0);
                offsetY = (float)(-(1.0 - eased) * 28.0);
                break;

            case "slide-left":
                opacity = (float)Math.Clamp(rawProgress * 1.6, 0.0, 1.0);
                offsetX = (float)((1.0 - eased) * 48.0);
                break;

            case "slide-right":
                opacity = (float)Math.Clamp(rawProgress * 1.6, 0.0, 1.0);
                offsetX = (float)(-(1.0 - eased) * 48.0);
                break;

            case "scale-in":
                opacity = (float)eased;
                scaleX = scaleY = (float)(0.78 + 0.22 * eased);
                break;

            case "pop":
            {
                opacity = (float)Math.Clamp(rawProgress * 2.0, 0.0, 1.0);
                var popScale = BackOut(rawProgress);
                scaleX = scaleY = (float)(0.65 + 0.35 * popScale);
                break;
            }

            case "blur-in":
                opacity = (float)eased;
                blur = (float)((1.0 - eased) * 16.0);
                break;

            case "wipe":
            case "mask-reveal":
            case "draw":
                opacity = 1f;
                maskProg = (float)eased;
                break;

            case "typewriter":
            case "scramble":
                opacity = 1f;
                textProg = (float)rawProgress;
                break;

            case "count-up":
                opacity = (float)Math.Clamp(rawProgress * 2.5, 0.0, 1.0);
                countUp = eased;
                break;

            case "flip":
                opacity = (float)Math.Clamp(rawProgress * 1.8, 0.0, 1.0);
                scaleY = (float)Math.Max(0.08, eased);
                break;

            case "pulse":
                opacity = 1f;
                scaleX = scaleY = 1f + 0.06f * (float)Math.Sin(rawProgress * Math.PI * 2.0);
                break;

            case "wiggle":
                opacity = 1f;
                rotDeg = 4.5f * (float)Math.Sin(rawProgress * Math.PI * 4.0) * (float)(1.0 - rawProgress);
                break;

            case "shine":
            case "glow":
                opacity = 1f;
                shine = (float)rawProgress;
                break;

            case "highlight":
                opacity = 1f;
                highlightSweep = (float)eased;
                break;
        }

        if (elapsedSeconds < startDelay)
        {
            opacity = 0f;
            maskProg = 0f;
            textProg = 0f;
            countUp = 0.0;
        }

        return new ElementAnimationState(
            Opacity: Math.Clamp(opacity * exitFade, 0f, 1f),
            OffsetX: offsetX,
            OffsetY: offsetY,
            ScaleX: scaleX,
            ScaleY: scaleY,
            RotationDegrees: rotDeg,
            BlurSigma: blur,
            MaskProgress: maskProg,
            TextRevealProgress: textProg,
            CountUpFactor: countUp,
            ShineProgress: shine,
            HighlightSweepProgress: highlightSweep,
            Kind: rule.Kind.ToLowerInvariant());
    }

    public static string FormatAnimatedText(string text, ElementAnimationState state)
    {
        if (string.IsNullOrEmpty(text)) return "";
        if (state.Kind == "typewriter")
        {
            var count = Math.Clamp((int)Math.Round(text.Length * state.TextRevealProgress), 0, text.Length);
            return text[..count];
        }
        if (state.Kind == "scramble" && state.TextRevealProgress < 0.999f)
        {
            var resolvedCount = Math.Clamp((int)Math.Floor(text.Length * state.TextRevealProgress), 0, text.Length);
            const string glyphs = "ABCDEFGHJKLMNPQRSTUVWXYZ0123456789#$%&*";
            var chars = text.ToCharArray();
            for (var i = resolvedCount; i < chars.Length; i++)
            {
                if (!char.IsWhiteSpace(chars[i]))
                {
                    var idx = Math.Abs((i * 31 + (int)(state.TextRevealProgress * 100)) % glyphs.Length);
                    chars[i] = glyphs[idx];
                }
            }
            return new string(chars);
        }
        return text;
    }

    public static string FormatCountUpStat(string rawStat, double factor)
    {
        if (factor >= 0.999) return rawStat;
        var clean = rawStat.Trim();
        var numericPrefix = new string(clean.TakeWhile(c => char.IsDigit(c) || c == '.' || c == '-').ToArray());
        var suffix = clean[numericPrefix.Length..];
        if (double.TryParse(numericPrefix, NumberStyles.Float, CultureInfo.InvariantCulture, out var targetVal))
        {
            var current = targetVal * Math.Clamp(factor, 0.0, 1.0);
            var formatted = numericPrefix.Contains('.', StringComparison.Ordinal)
                ? current.ToString("0.0", CultureInfo.InvariantCulture)
                : Math.Round(current).ToString("0", CultureInfo.InvariantCulture);
            return formatted + suffix;
        }
        return rawStat;
    }

    static SlideAnimationRule DefaultRuleForSlot(string slot) => slot switch
    {
        "kicker" => new SlideAnimationRule("kicker", "fade", 0.35, 0.0),
        "title" => new SlideAnimationRule("title", "rise", 0.50, 0.05),
        "subtitle" => new SlideAnimationRule("subtitle", "fade", 0.45, 0.18),
        "bullets" => new SlideAnimationRule("bullets", "rise", 0.45, 0.22, "items", 0.10),
        "stat" => new SlideAnimationRule("stat", "count-up", 0.65, 0.15, "items", 0.08),
        _ => new SlideAnimationRule(slot, "fade", 0.40, 0.10),
    };

    static double ApplyEasing(double t, string easing, string kind)
    {
        if (string.Equals(kind, "pop", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(easing, "spring", StringComparison.OrdinalIgnoreCase))
        {
            return BackOut(t);
        }
        if (string.Equals(easing, "linear", StringComparison.OrdinalIgnoreCase))
        {
            return t;
        }
        // Default cubic-out
        var inv = 1.0 - t;
        return 1.0 - inv * inv * inv;
    }

    static double BackOut(double t)
    {
        const double c1 = 1.70158;
        const double c3 = c1 + 1.0;
        var p = t - 1.0;
        return 1.0 + c3 * p * p * p + c1 * p * p;
    }
}
