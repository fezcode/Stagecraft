namespace Stagecraft.Slides.Model;

/// <summary>
/// <c>background solid c | gradient linear|radial c1 c2 [angle] | mesh c… [animate drift|breathe]
/// | particles [drift|warp|sparks|burst|constellation|comets] [count n] [speed s]
/// | noise grain | grid lines [animate scroll] | image "…" [blur r] [ken-burns] | video "…" [loop] | footage blurred | lottie "…"</c>
/// (spec 04 §5). Unknown words are reported, never silently turned into colours.
/// </summary>
static class SlideBackgroundParser
{
    static readonly IReadOnlySet<string> Kinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "auto", "solid", "gradient", "mesh", "particles", "noise", "grid", "image", "video", "footage", "lottie",
    };

    public static SlideBackgroundSpec Parse(IReadOnlyList<string> tokens, List<string> warnings)
    {
        if (tokens.Count == 0) return new SlideBackgroundSpec();
        var kind = tokens[0].ToLowerInvariant();
        if (!Kinds.Contains(kind))
        {
            warnings.Add($"Unknown background `{tokens[0]}` (use solid, gradient, mesh, particles, noise, grid, image, video, footage blurred, lottie); using the theme background.");
            return new SlideBackgroundSpec();
        }

        var spec = new SlideBackgroundSpec(kind);
        var colors = new List<string>();
        for (var i = 1; i < tokens.Count; i++)
        {
            var tok = tokens[i];
            var w = tok.ToLowerInvariant();
            var hasNext = i + 1 < tokens.Count;
            switch (w)
            {
                case "animate" when hasNext:
                    spec = spec with { AnimationMode = tokens[++i].ToLowerInvariant() };
                    continue;
                case "linear" or "radial" when kind == "gradient":
                    spec = spec with { GradientShape = w };
                    continue;
                case "angle" when hasNext:
                    spec = spec with { AngleDegrees = SlideTokens.Number(tokens[++i], 135) };
                    continue;
                case "count" when hasNext:
                    spec = spec with { ParticleCount = (int)Math.Clamp(SlideTokens.Number(tokens[++i], 48), 1, 400) };
                    continue;
                case "speed" when hasNext:
                    spec = spec with { Speed = Math.Max(0, SlideTokens.Number(tokens[++i], 1)) };
                    continue;
                case "blur" when hasNext:
                    spec = spec with { BlurRadius = Math.Max(0, SlideTokens.Number(tokens[++i], 0)) };
                    continue;
                case "ken-burns":
                    spec = spec with { KenBurns = true };
                    continue;
                case "loop":
                    spec = spec with { Loop = true };
                    continue;
                case "grain":
                    spec = spec with { Grain = true };
                    continue;
                case "blurred" when kind == "footage":
                    spec = spec with { Kind = "footage-blurred" };
                    continue;
                case "warp" or "sparks" or "burst" or "constellation" or "comets" when kind == "particles":
                    spec = spec with { AnimationMode = w };
                    continue;
                case "lines" when kind == "grid":
                case "drift" or "breathe" or "scroll":
                    if (w != "lines") spec = spec with { AnimationMode = w };
                    continue;
            }

            if (tok.EndsWith("deg", StringComparison.OrdinalIgnoreCase) && SlideTokens.IsNumber(tok[..^3]))
            {
                spec = spec with { AngleDegrees = SlideTokens.Number(tok, 135) };
            }
            else if (SlideTokens.IsString(tok) && spec.AssetPath is null && kind is "image" or "video" or "lottie")
            {
                spec = spec with { AssetPath = SlideTokens.Unquote(tok) };
            }
            else if (SlideTokens.IsColor(tok))
            {
                colors.Add(tok);
            }
            else if (kind == "particles" && SlideTokens.IsNumber(tok))
            {
                // `particles 60 0.5` — positional count then speed.
                spec = spec.ParticleCount == 48 && !colors.Any() && i == 1
                    ? spec with { ParticleCount = (int)Math.Clamp(SlideTokens.Number(tok, 48), 1, 400) }
                    : spec with { Speed = SlideTokens.Number(tok, 1) };
            }
            else
            {
                warnings.Add($"background {kind}: ignored `{tok}`.");
            }
        }

        if (kind == "noise") spec = spec with { Grain = true };
        if (kind == "footage" && spec.Kind == "footage") spec = spec with { Kind = "footage-blurred" };
        if (kind is "image" or "video" or "lottie" && spec.AssetPath is null)
        {
            warnings.Add($"background {kind} needs a file: background {kind} \"file\".");
        }
        if (kind == "video")
        {
            warnings.Add("background video: playback inside slides is not supported yet; its first frame is approximated by the theme background.");
        }
        return spec with { Colors = colors.Count > 0 ? colors : null };
    }
}
