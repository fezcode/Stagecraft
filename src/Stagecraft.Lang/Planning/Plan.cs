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
