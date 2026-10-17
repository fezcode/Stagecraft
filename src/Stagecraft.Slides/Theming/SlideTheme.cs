using SkiaSharp;
using Stagecraft.Render.Themes;

namespace Stagecraft.Slides.Theming;

/// <summary>
/// Slide-side design tokens derived from a <see cref="RenderTheme"/> (spec 04 §6): a second accent, layered surfaces,
/// hairline borders, contrast-safe text colours, the type scale and the 8-pt spacing scale — all scaled to the canvas
/// (<see cref="Unit"/> = min(width, height) / 1080). Keyed by theme name so RenderTheme stays untouched.
/// </summary>
public sealed class SlideTheme
{
    static readonly Dictionary<string, string> SecondAccents = new(StringComparer.OrdinalIgnoreCase)
    {
        ["midnight"] = "#22d3ee",
        ["daylight"] = "#0ea5e9",
        ["mono"] = "#a1a1aa",
        ["sakura"] = "#a78bfa",
        ["phosphor"] = "#22d3ee",
    };

    SlideTheme(RenderTheme theme, int width, int height)
    {
        Render = theme;
        Width = width;
        Height = height;
        Unit = Math.Max(0.2f, Math.Min(width, height) / 1080f);
        Aspect = height <= 0 ? 16f / 9f : (float)width / height;

        Paper = RenderTheme.ParseColor(theme.Paper);
        Ink = RenderTheme.ParseColor(theme.Ink);
        Accent = RenderTheme.ParseColor(theme.Accent);
        Accent2 = SecondAccents.TryGetValue(theme.Name, out var a2) ? RenderTheme.ParseColor(a2) : Rotate(Accent);
        Danger = RenderTheme.ParseColor(theme.Danger);
        Success = RenderTheme.ParseColor(theme.Success);
        IsDark = Luminance(Paper) < 0.4;

        Surface = IsDark ? Mix(Paper, Ink, 0.055f) : SKColors.White;
        SurfaceRaised = IsDark ? Mix(Paper, Ink, 0.09f) : Mix(SKColors.White, Paper, 0.35f);
        Border = Ink.WithAlpha((byte)(IsDark ? 30 : 26));
        BorderStrong = Ink.WithAlpha((byte)(IsDark ? 56 : 46));
        Muted = EnsureContrast(RenderTheme.ParseColor(theme.Muted), Paper, 4.6);

        // Accent used as text: lifted towards ink on dark themes so it never sits accent-on-accent.
        AccentText = EnsureContrast(IsDark ? Mix(Accent, Ink, 0.28f) : Mix(Accent, Ink, 0.12f), Paper, 4.6);
        OnAccent = Contrast(SKColors.White, Accent) >= Contrast(new SKColor(10, 10, 14), Accent) ? SKColors.White : new SKColor(10, 10, 14);
    }

    public RenderTheme Render { get; }
    public string Name => Render.Name;
    public int Width { get; }
    public int Height { get; }

    /// <summary>Pixels per 1080p pixel.</summary>
    public float Unit { get; }

    public float Aspect { get; }
    public bool IsPortrait => Aspect < 0.8f;
    public bool IsSquare => Aspect is >= 0.8f and <= 1.25f;
    public bool IsDark { get; }

    public SKColor Paper { get; }
    public SKColor Ink { get; }
    public SKColor Muted { get; }
    public SKColor Accent { get; }
    public SKColor Accent2 { get; }
    public SKColor AccentText { get; }
    public SKColor OnAccent { get; }
    public SKColor Danger { get; }
    public SKColor Success { get; }
    public SKColor Surface { get; }
    public SKColor SurfaceRaised { get; }
    public SKColor Border { get; }
    public SKColor BorderStrong { get; }

    // ---- type scale (1080p pixels, multiplied by Unit) ------------------------------------------------------------
    public float Display => 124f * Unit;
    public float TitleSize => 84f * Unit;
    public float Heading => 56f * Unit;
    public float SubtitleSize => 36f * Unit;
    public float BodySize => 30f * Unit;
    public float SmallSize => 24f * Unit;
    public float KickerSize => 22f * Unit;
    public float CodeSize => 26f * Unit;

    /// <summary>8-pt grid step <paramref name="n"/> × 8 px, scaled to the canvas.</summary>
    public float Space(float n) => n * 8f * Unit;

    public float Radius => 28f * Unit;
    public float RadiusSmall => 14f * Unit;

    /// <summary>Margin from the canvas edge to content.</summary>
    public float Margin => IsPortrait ? Space(9) : Space(14);

    public static SlideTheme For(RenderTheme theme, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(theme);
        return new SlideTheme(theme, width, height);
    }

    /// <summary>Resolves a colour word (<c>accent</c>, <c>accent2</c>, <c>ink</c>, …) or <c>#hex</c>.</summary>
    public SKColor Resolve(string? nameOrHex, SKColor fallback)
    {
        if (string.IsNullOrWhiteSpace(nameOrHex)) return fallback;
        return nameOrHex.Trim().ToLowerInvariant() switch
        {
            "accent" => Accent,
            "accent2" => Accent2,
            "ink" => Ink,
            "paper" => Paper,
            "muted" => Muted,
            "danger" => Danger,
            "success" or "ok" => Success,
            "surface" => Surface,
            "white" => SKColors.White,
            "black" => SKColors.Black,
            var s when s.StartsWith('#') => RenderTheme.ParseColor(s),
            _ => fallback,
        };
    }

    public bool IsKnownColor(string? nameOrHex) =>
        nameOrHex is not null && (nameOrHex.StartsWith('#') || Resolve(nameOrHex, SKColors.Transparent) != SKColors.Transparent);

    // ---- colour maths ---------------------------------------------------------------------------------------------
    public static SKColor Mix(SKColor a, SKColor b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new SKColor(
            (byte)Math.Round(a.Red + (b.Red - a.Red) * t),
            (byte)Math.Round(a.Green + (b.Green - a.Green) * t),
            (byte)Math.Round(a.Blue + (b.Blue - a.Blue) * t),
            (byte)Math.Round(a.Alpha + (b.Alpha - a.Alpha) * t));
    }

    /// <summary>WCAG relative luminance.</summary>
    public static double Luminance(SKColor c)
    {
        static double Ch(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Ch(c.Red) + 0.7152 * Ch(c.Green) + 0.0722 * Ch(c.Blue);
    }

    /// <summary>WCAG contrast ratio (1–21).</summary>
    public static double Contrast(SKColor a, SKColor b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>Moves <paramref name="fg"/> towards white or black until it reaches <paramref name="min"/> contrast on <paramref name="bg"/>.</summary>
    public static SKColor EnsureContrast(SKColor fg, SKColor bg, double min)
    {
        if (Contrast(fg, bg) >= min) return fg;
        var target = Luminance(bg) < 0.4 ? SKColors.White : SKColors.Black;
        for (var t = 0.05f; t <= 1f; t += 0.05f)
        {
            var c = Mix(fg, target, t);
            if (Contrast(c, bg) >= min) return c;
        }
        return target;
    }

    static SKColor Rotate(SKColor c)
    {
        c.ToHsl(out var h, out var s, out var l);
        return SKColor.FromHsl((h + 50f) % 360f, s, l);
    }
}
