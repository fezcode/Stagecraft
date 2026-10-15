using Stagecraft.Lang.Syntax;

namespace Stagecraft.Lang.Semantics;

public enum ElementState { Visible, Hidden, Enabled, Focused }

/// <summary>Conditions of <c>wait until</c> and <c>ready when</c> (spec 01 §7.5).</summary>
public abstract record Condition;

public sealed record ElementCondition(TargetExpr Target, ElementState State) : Condition;

public sealed record TextCondition(TargetExpr Target, bool IsRegex, StringLiteral Text) : Condition;

public sealed record WindowCondition(StringLiteral Title, bool Open) : Condition;

/// <summary>No repaint in the capture for <see cref="Seconds"/>.</summary>
public sealed record IdleCondition(double Seconds) : Condition;

public sealed record FileExistsCondition(StringLiteral Path) : Condition;

public sealed record NotCondition(Condition Inner) : Condition;

public sealed record AndCondition(Condition Left, Condition Right) : Condition;

public sealed record OrCondition(Condition Left, Condition Right) : Condition;
