namespace Stagecraft.Render.Camera;

/// <summary>
/// One channel (centre x, centre y or log-scale) moving from its state at the move start to a target in exactly
/// <c>d</c> seconds. Default motion is a critically damped spring with ω = 6.64 / d (99 % at d, keeping the incoming
/// velocity so interrupted moves stay smooth) whose 1 % residual is blended out with a smoothstep, so the move lands
/// on time. An explicit <c>ease</c> uses that curve instead.
/// </summary>
public readonly struct CameraMove(double from, double velocity, double to, double duration, Func<double, double>? ease)
{
    public double From { get; } = from;
    public double To { get; } = to;
    public double Duration { get; } = Math.Max(1e-3, duration);

    public double At(double tau)
    {
        if (tau <= 0) return From;
        if (tau >= Duration) return To;
        var u = tau / Duration;
        if (ease is not null) return From + (To - From) * ease(u);
        var omega = 6.64 / Duration;
        var to = To;
        var a = From - to;
        var b = velocity + omega * a;
        double Raw(double t) => to + (a + b * t) * Math.Exp(-omega * t);
        var residual = Raw(Duration) - to;
        return Raw(tau) - residual * u * u * (3 - 2 * u);
    }
}
