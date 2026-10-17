using Stagecraft.Timeline;

namespace Stagecraft.Render.Cursor;

/// <summary>
/// The cursor's path (spec 03 §4.2): Catmull-Rom through the injected <c>pointer.move</c> samples (≈240 Hz, already
/// smooth), optionally one-euro filtered for human input (<c>cursor smooth</c>), velocity by central differences over
/// ±8 ms.
/// </summary>
public sealed class CursorMotion
{
    readonly double[] t;
    readonly double[] x;
    readonly double[] y;
    readonly double[] motionTimes;

    public CursorMotion(double[] times, double[] xs, double[] ys, Func<double, double>? smoothAt = null)
    {
        ArgumentNullException.ThrowIfNull(times);
        t = times;
        x = (double[])xs.Clone();
        y = (double[])ys.Clone();
        if (smoothAt is not null) OneEuro(smoothAt);
        var moving = new List<double>();
        for (var i = 1; i < t.Length; i++)
        {
            if (Math.Abs(x[i] - x[i - 1]) + Math.Abs(y[i] - y[i - 1]) > 0.5) moving.Add(t[i]);
        }
        motionTimes = [.. moving];
    }

    public bool IsEmpty => t.Length == 0;

    /// <summary>Unclamped position at <paramref name="time"/>.</summary>
    public FractionalPoint At(double time)
    {
        if (t.Length == 0) return new FractionalPoint(double.NaN, double.NaN);
        if (time <= t[0]) return new FractionalPoint(x[0], y[0]);
        if (time >= t[^1]) return new FractionalPoint(x[^1], y[^1]);
        var i1 = Timing.TakeIndex.LastAtOrBefore(t, time);
        var i2 = Math.Min(t.Length - 1, i1 + 1);
        var i0 = Math.Max(0, i1 - 1);
        var i3 = Math.Min(t.Length - 1, i2 + 1);
        var span = t[i2] - t[i1];
        if (span <= 1e-9) return new FractionalPoint(x[i2], y[i2]);
        var u = (time - t[i1]) / span;
        return new FractionalPoint(CatmullRom(x[i0], x[i1], x[i2], x[i3], u), CatmullRom(y[i0], y[i1], y[i2], y[i3], u));
    }

    static double CatmullRom(double p0, double p1, double p2, double p3, double u)
    {
        var u2 = u * u;
        var u3 = u2 * u;
        return 0.5 * (2 * p1 + (-p0 + p2) * u + (2 * p0 - 5 * p1 + 4 * p2 - p3) * u2 + (-p0 + 3 * p1 - 3 * p2 + p3) * u3);
    }

    /// <summary>Velocity in px/s by central differences over ±8 ms (spec 03 §4.3).</summary>
    public (double Vx, double Vy) Velocity(double time)
    {
        if (t.Length < 2) return (0, 0);
        const double h = 0.008;
        var a = At(time - h);
        var b = At(time + h);
        return ((b.X - a.X) / (2 * h), (b.Y - a.Y) / (2 * h));
    }

    /// <summary>Seconds since the pointer last moved (∞ before the first motion).</summary>
    public double IdleSeconds(double time)
    {
        var i = Timing.TakeIndex.LastAtOrBefore(motionTimes, time);
        return i < 0 ? double.PositiveInfinity : time - motionTimes[i];
    }

    /// <summary>One-euro filter (Casiez et al.): strong smoothing when slow, little lag when fast.</summary>
    void OneEuro(Func<double, double> amountAt)
    {
        if (t.Length < 2) return;
        double fx = x[0], fy = y[0], dx = 0, dy = 0;
        for (var i = 1; i < t.Length; i++)
        {
            var amount = Math.Clamp(amountAt(t[i]), 0, 1);
            if (amount <= 0)
            {
                fx = x[i];
                fy = y[i];
                continue;
            }
            var dt = Math.Max(1e-4, t[i] - t[i - 1]);
            var minCutoff = 8.0 + (0.4 - 8.0) * amount;
            const double beta = 0.02;
            var adx = Alpha(1.0, dt);
            dx += adx * ((x[i] - fx) / dt - dx);
            dy += adx * ((y[i] - fy) / dt - dy);
            var cutoff = minCutoff + beta * Math.Sqrt(dx * dx + dy * dy);
            var a = Alpha(cutoff, dt);
            fx += a * (x[i] - fx);
            fy += a * (y[i] - fy);
            x[i] = fx;
            y[i] = fy;
        }

        static double Alpha(double cutoff, double dt)
        {
            var tau = 1.0 / (2 * Math.PI * cutoff);
            return 1.0 / (1.0 + tau / dt);
        }
    }
}
