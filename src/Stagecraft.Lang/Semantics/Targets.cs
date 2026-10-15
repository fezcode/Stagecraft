using Stagecraft.Lang.Syntax;

namespace Stagecraft.Lang.Semantics;

public enum CoordUnit { Px, Dp, Percent }

/// <summary>A window-relative coordinate: physical px (default), logical dp, or percent of the window.</summary>
public readonly record struct Coord(double Value, CoordUnit Unit);

public abstract record NameMatch;

public sealed record ExactName(StringLiteral Text) : NameMatch;

public sealed record RegexName(string Pattern) : NameMatch;

/// <summary><c>{name}</c> in a <c>role</c> template, filled with the string given at the use site.</summary>
public sealed record ParameterName(string Parameter) : NameMatch;

public abstract record Selector;

/// <summary>
/// <c>tab:"web"</c> (Kind = role, Name = "web") or <c>ui[type=Button, name="Close"]</c> (Kind = "ui", Attributes).
/// </summary>
public sealed record SimpleSelector(string Kind, NameMatch? Name, IReadOnlyDictionary<string, NameMatch> Attributes, int? Index) : Selector;

public sealed record ChainSelector(Selector Ancestor, bool DirectChild, Selector Descendant) : Selector;

/// <summary><c>.at(fx, fy)</c> sets <see cref="Fractions"/>; <c>.bottom(25%)</c> sets <see cref="Inset"/>.</summary>
public sealed record Anchor(string Name, IReadOnlyList<double> Fractions, Coord? Inset)
{
    public bool Equals(Anchor? other) =>
        other is not null && Name == other.Name && Inset == other.Inset && Fractions.SequenceEqual(other.Fractions);

    public override int GetHashCode() => HashCode.Combine(Name, Inset, Fractions.Count);
}

public abstract record TargetExpr;

public sealed record SelectorTarget(Selector Selector) : TargetExpr;

public sealed record WindowPointTarget(Coord X, Coord Y) : TargetExpr;

public sealed record ScreenPointTarget(double X, double Y) : TargetExpr;

public sealed record MarkerTarget(string Name) : TargetExpr;

public sealed record CursorTarget : TargetExpr;

public sealed record FocusedTarget : TargetExpr;

public sealed record WindowTarget : TargetExpr;

public sealed record AnchoredTarget(TargetExpr Inner, Anchor Anchor) : TargetExpr;

/// <summary>An offset with its sign already applied.</summary>
public sealed record OffsetTarget(TargetExpr Inner, Coord Dx, Coord Dy) : TargetExpr;

public sealed record BetweenTarget(TargetExpr A, TargetExpr B, double Fraction) : TargetExpr;

public abstract record RectExpr;

public sealed record TargetRect(TargetExpr Target) : RectExpr;

public sealed record PaddedRect(RectExpr Inner, double Padding) : RectExpr;

public sealed record UnionRect(IReadOnlyList<RectExpr> Parts) : RectExpr;

public sealed record LiteralRect(Coord X, Coord Y, int Width, int Height) : RectExpr;

public sealed record WindowRect : RectExpr;

/// <summary>Built-in selector kinds and UI Automation control types (spec 01 §5.1–5.2).</summary>
public static class SelectorVocabulary
{
    public static IReadOnlyList<string> BuiltinRoles { get; } =
        ["button", "tab", "item", "menu", "field", "check", "radio", "combo", "link", "text", "pane", "header", "slider", "window", "ui"];

    public static IReadOnlyList<string> Attributes { get; } = ["name", "id", "type", "class", "help"];

    public static IReadOnlyList<string> ControlTypes { get; } =
    [
        "AppBar", "Button", "Calendar", "CheckBox", "ComboBox", "Custom", "DataGrid", "DataItem", "Document", "Edit", "Group",
        "Header", "HeaderItem", "Hyperlink", "Image", "List", "ListItem", "Menu", "MenuBar", "MenuItem", "Pane", "ProgressBar",
        "RadioButton", "ScrollBar", "SemanticZoom", "Separator", "Slider", "Spinner", "SplitButton", "StatusBar", "Tab",
        "TabItem", "Table", "Text", "Thumb", "TitleBar", "ToolBar", "ToolTip", "Tree", "TreeItem", "Window",
    ];

    /// <summary>Role shorthand → UIA control types (spec 01 §5.2).</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> RoleControlTypes { get; } = new Dictionary<string, IReadOnlyList<string>>
    {
        ["button"] = ["Button"],
        ["tab"] = ["TabItem"],
        ["item"] = ["ListItem", "TreeItem", "MenuItem", "DataItem"],
        ["menu"] = ["MenuItem"],
        ["field"] = ["Edit"],
        ["check"] = ["CheckBox"],
        ["radio"] = ["RadioButton"],
        ["combo"] = ["ComboBox"],
        ["link"] = ["Hyperlink"],
        ["text"] = ["Text"],
        ["pane"] = ["Pane", "Group", "Custom"],
        ["header"] = ["Header", "HeaderItem"],
        ["slider"] = ["Slider"],
        ["window"] = ["Window"],
    };
}
