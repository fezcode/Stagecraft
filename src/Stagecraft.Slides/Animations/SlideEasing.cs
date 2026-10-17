using System.Globalization;

namespace Stagecraft.Slides.Animations;

/// <summary>
/// The language's easing registry (spec 01 §7.1) — <c>linear</c>, <c>ease-in</c>, <c>ease-out</c>, <c>ease-in-out</c>,
/// <c>smoothstep</c>, <c>expo-out</c>, <c>back-out</c> and <c>spring(stiffness, damping)</c> — with the same curves as the
/// runner's pointer easing so slides and motion feel alike.
/// </summary>
public static class SlideEasing
{
    const double BackC1 = 1.70158;
    const double BackC3 = BackC1 + 1.0;

    public static IReadOnlyList<string> Names { get; } =
        ["linear", "ease-in", "ease-out", "ease-in-out", "smoothstep", "expo-out", "back-out"];

    public static bool IsKnown(string name) =>
        Names.Contains(name, StringComparer.OrdinalIgnoreCase) || TryParseSpring(name, out _, out _) ||
        string.Equals(name, "spring", StringComparison.OrdinalIgnoreCase);

    /// <summary>Eased progress for <paramref name="t"/> in [0, 1]; <paramref name="durationSeconds"/> sets a spring's physical time scale.</summary>
    public static double Evaluate(string? name, double t, double durationSeconds = 0.5)
    {
        var u = Math.Clamp(t, 0.0, 1.0);
        if (u <= 0.0) return 0.0;
        if (u >= 1.0) return 1.0;
        var n = (name ?? "ease-out").Trim().ToLowerInvariant();
        if (n == "spring") n = "spring(170,26)";
        if (TryParseSpring(n, out var stiffness, out var damping))
        {
            return Spring(u, durationSeconds, stiffness, damping);
        }
        return n switch
        {
            "linear" => u,
            "ease-in" => u * u * u,
            "ease-out" => 1.0 - Math.Pow(1.0 - u, 3),
            "ease-in-out" => u < 0.5 ? 4.0 * u * u * u : 1.0 - Math.Pow(-2.0 * u + 2.0, 3) / 2.0,
            "smoothstep" => u * u * (3.0 - 2.0 * u),
            "expo-out" => 1.0 - Math.Pow(2.0, -10.0 * u),
            "back-out" => 1.0 + BackC3 * Math.Pow(u - 1.0, 3) + BackC1 * Math.Pow(u - 1.0, 2),
            _ => 1.0 - Math.Pow(1.0 - u, 3),
        };
    }

    /// <summary><c>spring(170, 26)</c> → stiffness 170, damping 26.</summary>
    public static bool TryParseSpring(string text, out double stiffness, out double damping)
    {
        stiffness = 0;
        damping = 0;
        var s = text.Replace(" ", "", StringComparison.Ordinal);
        if (!s.StartsWith("spring(", StringComparison.OrdinalIgnoreCase) || !s.EndsWith(')')) return false;
        var parts = s[7..^1].Split(',');
        return parts.Length == 2 &&
               double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out stiffness) &&
               double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out damping) &&
               stiffness > 0 && damping >= 0;
    }

    /// <summary>
    /// A unit-mass damped spring released from 0 towards 1, evaluated at physical time <c>u · duration</c>.
    /// The residual at the end of the duration is blended out with a smoothstep so the curve ends exactly at 1.
    /// </summary>
    static double Spring(double u, double duration, double k, double c)
    {
        var d = Math.Max(0.05, duration);
        var x = SpringPosition(u * d, k, c);
        var residual = 1.0 - SpringPosition(d, k, c);
        return x + residual * (u * u * (3.0 - 2.0 * u));
    }

    static double SpringPosition(double t, double k, double c)
    {
        var w0 = Math.Sqrt(k);
        var zeta = c / (2.0 * w0);
        if (zeta < 1.0)
        {
            var wd = w0 * Math.Sqrt(1.0 - zeta * zeta);
            return 1.0 - Math.Exp(-zeta * w0 * t) * (Math.Cos(wd * t) + zeta * w0 / wd * Math.Sin(wd * t));
        }
        if (Math.Abs(zeta - 1.0) < 1e-9)
        {
            return 1.0 - Math.Exp(-w0 * t) * (1.0 + w0 * t);
        }
        var s = Math.Sqrt(zeta * zeta - 1.0);
        var r1 = -w0 * (zeta - s);
        var r2 = -w0 * (zeta + s);
        var a = r2 / (r2 - r1);
        var b = -r1 / (r2 - r1);
        return 1.0 - (a * Math.Exp(r1 * t) + b * Math.Exp(r2 * t));
    }
}
