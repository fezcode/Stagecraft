namespace Stagecraft.Lang.Registry;

/// <summary>Where a statement may appear.</summary>
[Flags]
public enum Ctx
{
    None = 0,

    /// <summary>Top level of a script file.</summary>
    File = 1,

    /// <summary>Inside <c>target "…" { }</c>.</summary>
    Target = 2,

    /// <summary>Inside scenes, groups and define bodies.</summary>
    Action = 4,

    /// <summary>Inside a slide body.</summary>
    Slide = 8,

    /// <summary>Actions are allowed at top level too: they form the implicit scene (spec 01 §3).</summary>
    Script = File | Action,
}

public enum StatementKind { Header, Structure, TargetSetting, Live, Render, SlideElement, Control }

/// <summary>The type of an argument or option value; drives binding and documentation.</summary>
public enum ValueType
{
    Flag, String, Number, Integer, Duration, Scale, Percent, Size, Point, Color, Word, Bool, Target, Rect,
    Condition, Chord, Easing, Time, Monitor, Icon, StringList, Transition, MatchString, Assignment, LifeSpan,
    Rate, WindowRef, Dimension, Any,
}
