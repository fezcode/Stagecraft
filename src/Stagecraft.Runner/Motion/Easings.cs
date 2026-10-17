namespace Stagecraft.Runner.Motion;

/// <summary>Standard easing curves for pointer paths and animations (spec 01 §7.1).</summary>
public static class Easings
{
    const double BackOutC1 = 1.70158;
    const double BackOutC3 = BackOutC1 + 1.0;

    public static double Evaluate(string? name, double t)
    {
        var u = Math.Clamp(t, 0.0, 1.0);
        if (u <= 0.0) return 0.0;
        if (u >= 1.0) return 1.0;

        if (name is not null && name.StartsWith("spring(", StringComparison.Ordinal) && TryParseSpring(name, out var k, out var c))
        {
            return Spring(k, c, u);
        }

        return (name ?? "ease-in-out") switch
        {
            "linear" => u,
            "ease-in" => u * u * u,
            "ease-out" => 1.0 - Math.Pow(1.0 - u, 3),
            "ease-in-out" => u < 0.5 ? 4.0 * u * u * u : 1.0 - Math.Pow(-2.0 * u + 2.0, 3) / 2.0,
            "smoothstep" => u * u * (3.0 - 2.0 * u),
            "expo-out" => 1.0 - Math.Pow(2.0, -10.0 * u),
            "back-out" => 1.0 + BackOutC3 * Math.Pow(u - 1.0, 3) + BackOutC1 * Math.Pow(u - 1.0, 2),
            _ => u < 0.5 ? 4.0 * u * u * u : 1.0 - Math.Pow(-2.0 * u + 2.0, 3) / 2.0,
        };
    }

    /// <summary>
    /// <c>spring(stiffness, damping)</c>: a unit-mass damped spring released from 0 towards 1. The normalised time
    /// 0..1 maps to the spring's settling time (amplitude below 0.1%), so the motion still lasts the authored
    /// duration; under-damped springs overshoot and settle, over-damped ones approach without overshoot.
    /// </summary>
    static double Spring(double stiffness, double damping, double u)
    {
        var w0 = Math.Sqrt(Math.Max(1e-6, stiffness));
        var zeta = Math.Max(1e-3, damping / (2.0 * w0));
        double decay;
        if (zeta < 1.0) decay = zeta * w0;
        else if (zeta == 1.0) decay = w0 * 0.7;
        else decay = w0 * (zeta - Math.Sqrt(zeta * zeta - 1.0));
        var settle = Math.Log(1000.0) / Math.Max(1e-6, decay);
        var tau = u * settle;

        if (zeta < 1.0)
        {
            var wd = w0 * Math.Sqrt(1.0 - zeta * zeta);
            return 1.0 - Math.Exp(-zeta * w0 * tau) * (Math.Cos(wd * tau) + zeta * w0 / wd * Math.Sin(wd * tau));
        }
        if (zeta == 1.0)
        {
            return 1.0 - Math.Exp(-w0 * tau) * (1.0 + w0 * tau);
        }
        var s = Math.Sqrt(zeta * zeta - 1.0);
        var r1 = -w0 * (zeta - s);
        var r2 = -w0 * (zeta + s);
        return 1.0 - (r2 * Math.Exp(r1 * tau) - r1 * Math.Exp(r2 * tau)) / (r2 - r1);
    }

    static bool TryParseSpring(string text, out double stiffness, out double damping)
    {
        stiffness = damping = 0;
        var open = text.IndexOf('(', StringComparison.Ordinal);
        var close = text.LastIndexOf(')');
        if (open < 0 || close <= open) return false;
        var parts = text[(open + 1)..close].Split(',', StringSplitOptions.TrimEntries);
        return parts.Length == 2
               && double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out stiffness)
               && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out damping);
    }
}
