using System.Globalization;
using Stagecraft.Render.Directives;
using Stagecraft.Render.Themes;

namespace Stagecraft.Render.Effects;

/// <summary>Global look at one instant: the preset's effects with active <c>effect â€¦</c> directives applied in order.</summary>
public sealed record EffectState
{
    public double Vignette { get; init; }
    public double FilmGrain { get; init; }
    public double Letterbox { get; init; }
    public string? ColorGrade { get; init; }
    public bool ProgressBar { get; init; }
    public string? Watermark { get; init; }
    public bool MotionBlur { get; init; }
    public required BackgroundSettings Background { get; init; }
    public required FrameSettings Frame { get; init; }

    /// <summary>Frame padding in canvas px from <c>effect frame â€¦ padding &lt;px&gt;</c>; null = the preset's percentage.</summary>
    public double? PaddingPx { get; init; }

    /// <summary>
    /// Folds the effect directives active at <paramref name="t"/> over the preset. Parameters follow the language:
    /// <c>vignette 0.4</c>, <c>film-grain 0.05</c>, <c>color-grade warm</c>, <c>letterbox 2.39</c>, <c>progress-bar</c>,
    /// <c>watermark "logo.svg"</c>, <c>motion-blur on</c>, <c>background studio|solid #hex|linear #a #b|radial|mesh</c>,
    /// <c>frame rounded 14 shadow soft padding 40</c>; <c>off</c> turns an effect off.
    /// </summary>
    public static EffectState At(RenderPreset preset, IReadOnlyList<EffectDirective> effects, double t, string? sceneBackground = null)
    {
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentNullException.ThrowIfNull(effects);
        var e = preset.Effects;
        var s = new EffectState
        {
            Vignette = e.Vignette,
            FilmGrain = e.FilmGrain,
            Letterbox = e.Letterbox,
            ColorGrade = e.ColorGrade,
            ProgressBar = e.ProgressBar,
            MotionBlur = preset.Cursor.MotionBlur,
            Background = sceneBackground is { } bg ? new BackgroundSettings { Kind = "linear", Colors = [bg, bg + "-dark"], Angle = 150, Noise = preset.Background.Noise } : preset.Background,
            Frame = preset.Frame,
        };
        foreach (var d in effects)
        {
            if (t < d.T - 1e-9 || t >= d.End) continue;
            var p = d.Params;
            double Num(int i, double fallback) =>
                i < p.Count && double.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;
            s = d.Name switch
            {
                "vignette" => s with { Vignette = d.Off ? 0 : Num(0, 0.35) },
                "film-grain" => s with { FilmGrain = d.Off ? 0 : Num(0, 0.05) },
                "letterbox" => s with { Letterbox = d.Off ? 0 : Num(0, 2.39) },
                "color-grade" => s with { ColorGrade = d.Off ? null : p.Count > 0 ? p[0] : "warm" },
                "progress-bar" => s with { ProgressBar = !d.Off },
                "watermark" => s with { Watermark = d.Off ? null : p.Count > 0 ? p[0].Trim('"') : null },
                "motion-blur" => s with { MotionBlur = !d.Off },
                "background" => s with { Background = ParseBackground(p, s.Background) },
                "frame" => ParseFrame(s, p),
                _ => s,
            };
        }
        return s;
    }

    static BackgroundSettings ParseBackground(IReadOnlyList<string> p, BackgroundSettings current)
    {
        if (p.Count == 0) return current;
        var kind = p[0];
        var colors = p.Skip(1).ToList();
        return kind switch
        {
            "studio" or "linear" or "radial" or "mesh" => current with { Kind = kind, Colors = colors.Count > 0 ? colors : current.Colors },
            "solid" => current with { Kind = "solid", Colors = colors.Count > 0 ? colors : ["paper"] },
            _ => current with { Kind = "solid", Colors = [kind] }, // `effect background #1e1b4b` or a theme token
        };
    }

    static EffectState ParseFrame(EffectState s, IReadOnlyList<string> p)
    {
        var frame = s.Frame;
        double? padding = s.PaddingPx;
        for (var i = 0; i < p.Count; i++)
        {
            var next = i + 1 < p.Count ? p[i + 1] : null;
            switch (p[i])
            {
                case "rounded" when next is not null && float.TryParse(next.TrimEnd('p', 'x'), NumberStyles.Float, CultureInfo.InvariantCulture, out var r):
                    frame = frame with { Radius = r };
                    i++;
                    break;
                case "shadow" when next is not null:
                    frame = frame with { Shadow = next };
                    i++;
                    break;
                case "padding" when next is not null && double.TryParse(next.TrimEnd('p', 'x', '%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var pad):
                    if (next.EndsWith('%')) frame = frame with { PaddingPercent = pad };
                    else padding = pad;
                    i++;
                    break;
                case "none" or "off" or "full-bleed":
                    frame = frame with { PaddingPercent = 0, Radius = 0, Shadow = "none", Border = false };
                    padding = 0;
                    break;
            }
        }
        return s with { Frame = frame, PaddingPx = padding };
    }
}
