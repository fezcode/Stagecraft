namespace Stagecraft.Lang.Planning;

/// <summary>A time estimate in seconds: at least <see cref="Lo"/>, at most <see cref="Hi"/>.</summary>
public readonly record struct Estimate(double Lo, double Hi)
{
    /// <summary>Not scaled by the script's <c>speed</c> (e.g. <c>wait until</c> timeouts).</summary>
    public bool Unscaled { get; init; }

    public static Estimate Zero => default;

    public static Estimate Exactly(double seconds) => new(seconds, seconds);

    public static Estimate operator +(Estimate a, Estimate b) => new(a.Lo + b.Lo, a.Hi + b.Hi) { Unscaled = a.Unscaled && b.Unscaled };

    public Estimate Max(Estimate other) => new(Math.Max(Lo, other.Lo), Math.Max(Hi, other.Hi));

    public Estimate Times(double k) => new(Lo * k, Hi * k) { Unscaled = Unscaled };

    public bool IsExact => Lo == Hi;
}

public sealed record EstimateContext(double Fps);

public enum PlanNodeKind { Root, Scene, Sequence, Together, Repeat, Action }

/// <summary>A statement placed on the take's timeline with estimated start and end (seconds from the take start).</summary>
public sealed record PlanNode
{
    /// <summary>"root", then "s1", "s2", … depth-first in source order; stable for an unchanged script.</summary>
    public required string Id { get; init; }

    public required PlanNodeKind Kind { get; init; }
    public Binding.BoundStatement? Statement { get; init; }
    public required Estimate Start { get; init; }
    public required Estimate End { get; init; }

    /// <summary>The statement's own duration, also for non-blocking statements.</summary>
    public Estimate Own { get; init; }

    /// <summary>Does not advance the enclosing sequence: explicit async, slide … over, or a lifetime directive.</summary>
    public bool Async { get; init; }

    public int Repeat { get; init; } = 1;

    /// <summary><c>scene "…" hidden</c>: runs live, cut from the render.</summary>
    public bool Hidden { get; init; }

    public IReadOnlyList<PlanNode> Children { get; init; } = [];
}

public sealed class Plan
{
    public required Checking.BoundScript Script { get; init; }
    public required PlanNode Root { get; init; }

    /// <summary>Diagnostics found while planning (late pins); the check's own diagnostics are not repeated here.</summary>
    public required IReadOnlyList<Diagnostics.Diagnostic> Diagnostics { get; init; }

    public Estimate Duration => Root.End;

    /// <summary>Depth-first pre-order.</summary>
    public IEnumerable<PlanNode> Walk() => Walk(Root);

    static IEnumerable<PlanNode> Walk(PlanNode node) => node.Children.SelectMany(Walk).Prepend(node);
}
