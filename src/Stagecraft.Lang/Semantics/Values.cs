using Stagecraft.Lang.Syntax;

namespace Stagecraft.Lang.Semantics;

/// <summary><c>monitor 2</c>, <c>monitor primary</c> or a device name like <c>\\.\DISPLAY2</c>.</summary>
public sealed record MonitorRef(int? Index, bool Primary, string? Device);

/// <summary><c>fade 0.4s</c>, <c>dip-to-color #000 0.5s</c>.</summary>
public sealed record TransitionSpec(string Name, double? Seconds, string? Color);

/// <summary><c>title ~ "regex"</c> or <c>title = "exact"</c>.</summary>
public sealed record MatchString(bool IsRegex, StringLiteral Text);

/// <summary><c>env NAME = "value"</c>.</summary>
public sealed record Assignment(string Name, StringLiteral Value);

/// <summary>How long a lifetime directive stays active: a duration, or <c>scene</c>/<c>take</c>.</summary>
public sealed record LifeSpan(double? Seconds, string? Scope);

/// <summary><c>60ms/char</c>.</summary>
public sealed record Rate(double SecondsPerUnit, string Unit);

/// <summary><c>lucide:"git-merge"</c>.</summary>
public sealed record IconRef(string Set, string Name);

/// <summary><c>[take] &lt;duration&gt;</c>: from the scene start, or from the take start.</summary>
public sealed record TimePoint(double Seconds, bool FromTakeStart);
