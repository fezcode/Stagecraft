using Stagecraft.Render.Directives;

namespace Stagecraft.Render.Cursor;

/// <summary>
/// Direction-aware tilt (spec 03 §4.3): the arrow leans into its motion like a pointer being pulled and settles
/// upright at rest. Angles are degrees, positive = clockwise on screen (y down).
/// </summary>
public static class CursorTilt
{
    /// <summary>Where the arrow art points at rest: up-left, the tip leads.</summary>
    public const double RestAngleDegrees = -135.0;

    public const double ThetaMax = 28.0;
    public const double K = 0.6;
    public const double SpeedLow = 40.0;
    public const double SpeedHigh = 900.0;
    public const double Omega = 18.0;

    /// <summary><c>tilt full</c>: full alignment of the tip with travel, limited to ±90° so the art never turns upside down.</summary>
    public const double FullThetaMax = 90.0;

    public static double SmoothStep(double edge0, double edge1, double x)
    {
        var u = Math.Clamp((x - edge0) / (edge1 - edge0), 0.0, 1.0);
        return u * u * (3.0 - 2.0 * u);
    }

    /// <summary>The rotation that would align the tip with the travel direction, in (-180, 180].</summary>
    public static double SignedAngle(double vx, double vy)
    {
        var a = Math.Atan2(vy, vx) * 180.0 / Math.PI - RestAngleDegrees;
        while (a > 180) a -= 360;
        while (a <= -180) a += 360;
        return a;
    }

    /// <summary>
    /// θ* = clamp(±θmax, k · signedAngle(rest, v̂) · w(s)), w = smoothstep(40, 900, |v|). Near ±180° (moving away from
    /// the tip, e.g. down-right) the sign is ambiguous; <paramref name="current"/> keeps the lean on its current side.
    /// </summary>
    public static double Target(double vx, double vy, TiltMode mode, double current = 0)
    {
        if (mode == TiltMode.Off) return 0;
        var speed = Math.Sqrt(vx * vx + vy * vy);
        var w = SmoothStep(SpeedLow, SpeedHigh, speed);
        if (w <= 0) return 0;
        var signed = SignedAngle(vx, vy);
        if (Math.Abs(signed) > 150 && Math.Abs(current) > 0.5 && Math.Sign(signed) != Math.Sign(current))
        {
            signed -= 360 * Math.Sign(signed);
        }
        var (k, max) = mode == TiltMode.Full ? (1.0, FullThetaMax) : (K, ThetaMax);
        return Math.Clamp(k * signed * w, -max, max);
    }

    /// <summary>
    /// Pre-simulates θ(t) at 1 kHz with a critically damped spring (ω = 18 rad/s) toward θ*(t), so sampling any frame
    /// is a pure lookup and the cursor eases back upright when it stops.
    /// </summary>
    public static float[] Simulate(double duration, Func<double, (double Vx, double Vy)> velocity, Func<double, TiltMode> mode)
    {
        ArgumentNullException.ThrowIfNull(velocity);
        ArgumentNullException.ThrowIfNull(mode);
        const double dt = 0.001;
        var steps = Math.Max(2, (int)Math.Ceiling(duration / dt) + 2);
        var result = new float[steps];
        double theta = 0, vel = 0;
        for (var i = 0; i < steps; i++)
        {
            var time = i * dt;
            var (vx, vy) = velocity(time);
            var target = Target(vx, vy, mode(time), theta);
            var accel = Omega * Omega * (target - theta) - 2 * Omega * vel;
            vel += accel * dt;
            theta += vel * dt;
            result[i] = (float)theta;
        }
        return result;
    }

    public static double Sample(float[] simulated, double time)
    {
        ArgumentNullException.ThrowIfNull(simulated);
        if (simulated.Length == 0 || time <= 0) return 0;
        var idx = time * 1000.0;
        var i0 = Math.Clamp((int)idx, 0, simulated.Length - 1);
        var i1 = Math.Min(simulated.Length - 1, i0 + 1);
        return simulated[i0] + (simulated[i1] - simulated[i0]) * (idx - i0);
    }
}
