using Stagecraft.Lang.Semantics;

namespace Stagecraft.Lang.Registry;

/// <summary>A named registry of words (cursor styles, easings, …); new entries never need grammar changes.</summary>
public sealed class NameSet(string what, IEnumerable<string> names)
{
    public string What { get; } = what;
    public IReadOnlySet<string> Names { get; } = new HashSet<string>(names, StringComparer.Ordinal);
    public bool Contains(string name) => Names.Contains(name);
}

public static class NameSets
{
    public static NameSet Roles { get; } = new("selector kind", SelectorVocabulary.BuiltinRoles);
    public static NameSet Easings { get; } = new("easing", ["linear", "ease-in", "ease-out", "ease-in-out", "smoothstep", "expo-out", "back-out"]);
    public static NameSet Paths { get; } = new("path", ["straight", "arc", "human"]);
    public static NameSet Buttons { get; } = new("mouse button", ["left", "right", "middle"]);
    public static NameSet ThemeTokens { get; } = new("theme colour", ["accent", "ink", "paper", "muted", "danger", "success"]);

    public static NameSet CursorStyles { get; } = new("cursor style",
        ["arrow-modern", "arrow-classic", "arrow-mac", "arrow-dark", "arrow-neon", "arrow-sharp", "hand", "grab", "grabbing", "ibeam",
         "crosshair", "dot", "ring", "spotlight", "halo", "target", "magnifier", "pen", "move", "custom"]);

    public static NameSet Transitions { get; } = new("transition",
    [
        "cut", "fade", "dip-to-black", "dip-to-color", "slide-left", "slide-right", "slide-up", "slide-down",
        "push-left", "push-right", "push-up", "push-down", "zoom-in", "zoom-out", "zoom-blur", "whip-pan", "iris",
        "wipe-left", "wipe-right", "wipe-up", "wipe-down", "morph",
    ]);

    public static NameSet Effects { get; } = new("effect",
        ["vignette", "film-grain", "motion-blur", "color-grade", "background", "frame", "auto-zoom", "click-pulse", "progress-bar", "watermark", "letterbox"]);

    public static NameSet CaptionStyles { get; } = new("caption style", ["lower-third", "bubble", "tag", "subtitle"]);
    public static NameSet CalloutSides { get; } = new("callout side", ["auto", "left", "right", "top", "bottom"]);
    public static NameSet KeycastStyles { get; } = new("keycast style", ["pill", "bar", "minimal"]);
    public static NameSet KeycastPositions { get; } = new("keycast position", ["bottom", "top", "cursor"]);
    public static NameSet HighlightStyles { get; } = new("highlight style", ["ring", "glow", "box", "underline"]);
    public static NameSet RedactStyles { get; } = new("redact style", ["blur", "pixelate", "bar"]);
    public static NameSet AnnotateStyles { get; } = new("annotation style", ["hand-drawn", "clean"]);
    public static NameSet Layouts { get; } = new("slide layout",
        ["hero", "title", "feature", "split", "steps", "grid", "cards", "code", "quote", "stats", "timeline", "end", "blank"]);
    public static NameSet ControlTypes { get; } = new("control type", SelectorVocabulary.ControlTypes);
    public static NameSet Anchors { get; } = new("anchor",
        ["center", "middle", "top", "bottom", "left", "right", "top-left", "top-right", "bottom-left", "bottom-right", "at", "header", "title"]);
    public static NameSet IconSets { get; } = new("icon set", ["lucide", "phosphor", "svg"]);

    public static IReadOnlyList<NameSet> All { get; } =
    [
        Roles, Easings, Paths, Buttons, ThemeTokens, CursorStyles, Transitions, Effects, CaptionStyles, CalloutSides,
        KeycastStyles, KeycastPositions, HighlightStyles, RedactStyles, AnnotateStyles, Layouts, ControlTypes, Anchors, IconSets,
    ];
}
