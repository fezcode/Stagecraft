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
}
