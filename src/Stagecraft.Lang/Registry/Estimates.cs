using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;

namespace Stagecraft.Lang.Registry;

/// <summary>Default duration estimates (before <c>speed</c>), used by the planner (spec 01 §4, §7).</summary>
public static class Estimates
{
    /// <summary>Auto pointer motion: clamp(0.35 s, 0.9 s, 0.25 s + distance / 2200 px/s); distance is unknown before a run.</summary>
    public static readonly Estimate AutoMotion = new(0.35, 0.9);

    public static Estimate Zero(BoundStatement s, EstimateContext c) => Estimate.Zero;

    static double? D(BoundStatement s, string name) => s.Values.Has(name) ? s.Values.Get<double>(name) : null;

    static Estimate Motion(BoundStatement s) => D(s, "duration") is { } d ? Estimate.Exactly(d) : AutoMotion;

    public static Estimate Move(BoundStatement s, EstimateContext c) => Motion(s);

    public static Estimate Click(BoundStatement s, EstimateContext c)
    {
        var move = s.Values.Has("target") ? Motion(s) : Estimate.Zero;
        var extra = 0.05 + (D(s, "hold") ?? 0) + (s.Verb == "double-click" ? 0.25 : 0);
        return move + Estimate.Exactly(extra);
    }

    public static Estimate PressRelease(BoundStatement s, EstimateContext c) =>
        (s.Values.Has("target") ? AutoMotion : Estimate.Zero) + Estimate.Exactly(0.02);

    public static Estimate Drag(BoundStatement s, EstimateContext c) =>
        (s.Values.Has("from") ? AutoMotion : Estimate.Zero)
        + Estimate.Exactly((D(s, "pause-before") ?? 0.15) + (D(s, "pause-after") ?? 0.15) + (D(s, "hold") ?? 0))
        + Motion(s);

    public static Estimate Hover(BoundStatement s, EstimateContext c) => AutoMotion + Estimate.Exactly(D(s, "duration") ?? 0.6);

    public static Estimate Scroll(BoundStatement s, EstimateContext c) => Estimate.Exactly(D(s, "duration") ?? 0.3);

    public static Estimate Keys(BoundStatement s, EstimateContext c)
    {
        var n = s.Values.GetOrDefault<IReadOnlyList<KeyChord>>("chords")?.Count ?? 1;
        return Estimate.Exactly(n * 0.03 + Math.Max(0, n - 1) * (D(s, "gap") ?? 0.12));
    }

    public static Estimate Type(BoundStatement s, EstimateContext c)
    {
        var text = s.Values.GetOrDefault<StringLiteral>("text")?.Display ?? "";
        var rate = s.Values.GetOrDefault<Rate>("rate")?.SecondsPerUnit ?? 0.04;
        return Estimate.Exactly(text.Length * rate);
    }

    public static Estimate HoldKey(BoundStatement s, EstimateContext c) => Estimate.Exactly(D(s, "for") ?? 0);

    public static Estimate WindowOp(BoundStatement s, EstimateContext c) => new(0.05, 1);

    public static Estimate Launch(BoundStatement s, EstimateContext c) => new(0, 20);

    public static Estimate Run(BoundStatement s, EstimateContext c) =>
        s.Values.GetOrDefault<bool>("wait") ? new Estimate(0, D(s, "timeout") ?? 60) { Unscaled = true } : Estimate.Zero;

    public static Estimate Wait(BoundStatement s, EstimateContext c) => Estimate.Exactly(D(s, "duration") ?? 0);

    public static Estimate WaitUntil(BoundStatement s, EstimateContext c) => new(0, D(s, "timeout") ?? 10) { Unscaled = true };

    /// <summary>A directive's own duration: the authored one or <paramref name="seconds"/>.</summary>
    public static EstimateFn DurationOr(double seconds) => (s, c) => Estimate.Exactly(D(s, "duration") ?? seconds);
}
