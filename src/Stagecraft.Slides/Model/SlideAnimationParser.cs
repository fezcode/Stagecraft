namespace Stagecraft.Slides.Model;

/// <summary>
/// <c>animate &lt;element&gt; [in|exit] &lt;kind&gt; [d] [delay d] [stagger words|lines|chars|items [d]] [ease &lt;easing&gt;] [from n]</c> (spec 04 §4).
/// </summary>
static class SlideAnimationParser
{
    public static SlideAnimationRule Parse(string target, IReadOnlyList<string> tokens, List<string> warnings)
    {
        var phase = (AnimationPhase?)null;
        string? kind = null;
        double? duration = null;
        var delay = 0.0;
        var staggerMode = "none";
        var staggerStep = 0.06;
        string? easing = null;
        double? countFrom = null;

        for (var i = 0; i < tokens.Count; i++)
        {
            var tok = tokens[i];
            var w = tok.ToLowerInvariant();
            var hasNext = i + 1 < tokens.Count;
            switch (w)
            {
                case "in" or "enter" or "entrance":
                    phase = AnimationPhase.Entrance;
                    continue;
                case "exit" or "out":
                    phase = AnimationPhase.Exit;
                    continue;
                case "delay" when hasNext:
                    delay = SlideTokens.Seconds(tokens[++i], 0);
                    continue;
                case "duration" when hasNext:
                    duration = SlideTokens.Seconds(tokens[++i], 0.5);
                    continue;
                case "ease" when hasNext:
                    easing = tokens[++i].ToLowerInvariant().Replace(" ", "", StringComparison.Ordinal);
                    if (!Animations.SlideEasing.IsKnown(easing))
                    {
                        warnings.Add($"animate {target}: unknown easing `{tokens[i]}`, using ease-out.");
                        easing = null;
                    }
                    continue;
                case "from" when hasNext:
                    countFrom = SlideTokens.Number(tokens[++i], 0);
                    continue;
                case "stagger":
                {
                    staggerMode = "items";
                    if (hasNext && tokens[i + 1].ToLowerInvariant() is "words" or "lines" or "chars" or "items" or "word" or "line" or "char" or "item")
                    {
                        staggerMode = tokens[++i].ToLowerInvariant().TrimEnd('s') + "s";
                    }
                    if (i + 1 < tokens.Count && SlideTokens.IsDuration(tokens[i + 1]))
                    {
                        staggerStep = SlideTokens.Seconds(tokens[++i], staggerStep);
                    }
                    else if (staggerMode == "chars")
                    {
                        staggerStep = 0.025;
                    }
                    continue;
                }
                case "by" when hasNext:
                    staggerMode = tokens[++i].ToLowerInvariant().TrimEnd('s') + "s";
                    continue;
            }

            if (SlideTokens.IsDuration(tok))
            {
                duration ??= SlideTokens.Seconds(tok, 0.5);
            }
            else if (kind is null && SlideAnimationKinds.IsKnown(w))
            {
                kind = w;
            }
            else if (kind is null)
            {
                warnings.Add($"animate {target}: unknown animation `{tok}`, using fade.");
                kind = "fade";
            }
            else
            {
                warnings.Add($"animate {target}: ignored `{tok}`.");
            }
        }

        kind ??= "fade";
        var resolvedPhase = phase ?? SlideAnimationKinds.PhaseOf(kind);
        var defaultDuration = kind switch
        {
            "count-up" => 0.9,
            "typewriter" or "scramble" => 0.9,
            "shine" => 0.9,
            "highlight" => 0.6,
            "pulse" or "wiggle" or "glow" => 0.8,
            _ => resolvedPhase == AnimationPhase.Exit ? 0.3 : 0.55,
        };
        var defaultEase = kind switch
        {
            "pop" => "back-out",
            "fade" or "blur-in" => "ease-out",
            "shine" or "highlight" or "wipe" or "mask-reveal" or "draw" => "ease-in-out",
            "count-up" => "expo-out",
            "typewriter" or "scramble" => "linear",
            _ => resolvedPhase == AnimationPhase.Exit ? "ease-in" : "expo-out",
        };

        return new SlideAnimationRule(target, kind, duration ?? defaultDuration, delay, staggerMode, staggerStep, easing ?? defaultEase)
        {
            Phase = resolvedPhase,
            CountFrom = countFrom,
        };
    }
}
