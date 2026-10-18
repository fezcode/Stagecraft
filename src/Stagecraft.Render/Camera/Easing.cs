namespace Stagecraft.Render.Camera;

/// <summary>Easing curves by language name (<c>NameSets.Easings</c>) plus <c>spring(stiffness, damping)</c>.</summary>
public static class Easing
{
    public static Func<double, double>? ByName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        return name switch
        {
            "linear" => u => u,
            "ease-in" => u => u * u * u,
            "ease-out" => u => 1 - Math.Pow(1 - u, 3),
            "ease-in-out" => u => u < 0.5 ? 4 * u * u * u : 1 - Math.Pow(-2 * u + 2, 3) / 2,
            "smoothstep" => u => u * u * (3 - 2 * u),
            "expo-out" => u => u >= 1 ? 1 : 1 - Math.Pow(2, -10 * u),
            "back-out" => BackOut,
            _ when name.StartsWith("spring", StringComparison.Ordinal) => Spring(name),
            _ => null,
        };
    }

    public static double BackOut(double u)
    {
        const double c1 = 1.70158;
        const double c3 = c1 + 1;
        return 1 + c3 * Math.Pow(u - 1, 3) + c1 * Math.Pow(u - 1, 2);
    }

    /// <summary><c>spring(stiffness, damping)</c>: a damped spring response normalised to land on 1 at u = 1.</summary>
    static Func<double, double> Spring(string text)
    {
        var inner = text[(text.IndexOf('(', StringComparison.Ordinal) + 1)..].TrimEnd(')');
        var parts = inner.Split(',');
        var k = parts.Length > 0 && double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var s) ? s : 170;
        var c = parts.Length > 1 && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dmp) ? dmp : 26;
        var omega = Math.Sqrt(Math.Max(1, k));
        var zeta = Math.Clamp(c / (2 * omega), 0.05, 4);
        double Raw(double u)
        {
            var t = u * 1.6; // the response settles within about 1.6 s of spring time
            if (zeta < 1)
            {
                var wd = omega * Math.Sqrt(1 - zeta * zeta);
                return 1 - Math.Exp(-zeta * omega * t) * (Math.Cos(wd * t) + zeta * omega / wd * Math.Sin(wd * t));
            }
            return 1 - (1 + omega * t) * Math.Exp(-omega * t);
        }
        var end = Raw(1);
        return u => u >= 1 ? 1 : Raw(u) + (1 - end) * u * u * (3 - 2 * u);
    }
}
