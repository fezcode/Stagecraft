using Stagecraft.Timeline;

namespace Stagecraft.Runner.Motion;

public readonly record struct PathSample(double OffsetSeconds, PixelPoint Point);

/// <summary>Generates pointer path samples along <c>straight</c>, <c>arc</c>, and <c>human</c> curves (spec 01 §7.1).</summary>
public static class PathSampler
{
    /// <summary><c>clamp(0.35 s, 0.9 s, 0.25 s + distance_px / 2200 px/s)</c> (spec 01 §7.1).</summary>
    public static double AutoDuration(PixelPoint from, PixelPoint to)
    {
        var dx = (double)(to.X - from.X);
        var dy = (double)(to.Y - from.Y);
        var distance = Math.Sqrt(dx * dx + dy * dy);
        return Math.Clamp(0.25 + distance / 2200.0, 0.35, 0.90);
    }

    public static IReadOnlyList<PathSample> Sample(
        PixelPoint from,
        PixelPoint to,
        double durationSeconds,
        int sampleRateHz = 240,
        string? pathKind = "arc",
        string? easingName = "ease-in-out",
        int seed = 42,
        int stepIndex = 0,
        PixelRect? windowBounds = null)
    {
        var rate = Math.Max(10, sampleRateHz);
        if (durationSeconds <= 0)
        {
            return [new PathSample(0, to)];
        }

        var steps = Math.Max(1, (int)Math.Round(durationSeconds * rate));
        var samples = new List<PathSample>(steps + 1);

        var dx = (double)(to.X - from.X);
        var dy = (double)(to.Y - from.Y);
        var dist = Math.Sqrt(dx * dx + dy * dy);
        var kind = (pathKind ?? "arc").ToLowerInvariant();
        var control = ComputeArcControlPoint(from, to, dist, windowBounds);

        // Deterministic PRNG state for human path
        var rng = MixSeed((uint)seed, (uint)stepIndex);
        var freq1 = 2.0 + NextUnit(ref rng) * 2.0;
        var freq2 = 3.0 + NextUnit(ref rng) * 2.0;
        var phase1 = NextUnit(ref rng) * Math.PI * 2.0;
        var phase2 = NextUnit(ref rng) * Math.PI * 2.0;
        var overshootScale = 0.02 + NextUnit(ref rng) * 0.015; // 2%..3.5% of distance

        for (var i = 0; i <= steps; i++)
        {
            if (i == 0)
            {
                samples.Add(new PathSample(0.0, from));
                continue;
            }
            if (i == steps)
            {
                samples.Add(new PathSample(durationSeconds, to));
                continue;
            }

            var tNorm = (double)i / steps;
            var u = Easings.Evaluate(easingName, tNorm);
            double x;
            double y;

            if (kind == "straight" || dist < 1e-3)
            {
                x = from.X + dx * u;
                y = from.Y + dy * u;
            }
            else
            {
                // Quadratic Bézier: B(u) = (1-u)^2 P0 + 2(1-u)u C + u^2 P1
                var om = 1.0 - u;
                x = om * om * from.X + 2.0 * om * u * control.X + u * u * to.X;
                y = om * om * from.Y + 2.0 * om * u * control.Y + u * u * to.Y;

                if (kind == "human")
                {
                    // Envelope that vanishes at u=0 and u=1: sin(pi * u)
                    var envelope = Math.Sin(Math.PI * tNorm);
                    // Slight overshoot-and-settle concentrated around tNorm in [0.65, 0.95]
                    var overshootWave = Math.Sin(Math.PI * Math.Pow(tNorm, 2.5));
                    var ux = dx / dist;
                    var uy = dy / dist;
                    var overshootPx = Math.Min(12.0, dist * overshootScale) * overshootWave * (1.0 - tNorm);

                    // Smooth micro-jitter <= 1.5 px
                    var jx = Math.Sin(tNorm * Math.PI * 2.0 * freq1 + phase1) * 1.2 * envelope;
                    var jy = Math.Cos(tNorm * Math.PI * 2.0 * freq2 + phase2) * 1.2 * envelope;

                    x += ux * overshootPx + jx;
                    y += uy * overshootPx + jy;
                }
            }

            var pt = new PixelPoint((int)Math.Round(x), (int)Math.Round(y));
            samples.Add(new PathSample(tNorm * durationSeconds, pt));
        }

        return samples;
    }

    static (double X, double Y) ComputeArcControlPoint(PixelPoint from, PixelPoint to, double dist, PixelRect? bounds)
    {
        var midX = (from.X + to.X) * 0.5;
        var midY = (from.Y + to.Y) * 0.5;
        if (dist < 1e-3) return (midX, midY);

        var dx = (to.X - from.X) / dist;
        var dy = (to.Y - from.Y) / dist;
        // Perpendicular unit vector
        var px = -dy;
        var py = dx;

        // Quadratic Bézier midpoint is 0.5 * mid + 0.5 * C, so to bow the curve midpoint by 8% of dist,
        // the control point C is offset by 16% of dist.
        var offset = dist * 0.16;
        var c1 = (X: midX + px * offset, Y: midY + py * offset);
        var c2 = (X: midX - px * offset, Y: midY - py * offset);

        if (bounds is { } rect)
        {
            var m1 = (X: midX + px * offset * 0.5, Y: midY + py * offset * 0.5);
            var m2 = (X: midX - px * offset * 0.5, Y: midY - py * offset * 0.5);
            if (!rect.Contains(m1.X, m1.Y) && rect.Contains(m2.X, m2.Y))
            {
                return c2;
            }
        }

        return c1;
    }

    static ulong MixSeed(uint seed, uint step)
    {
        var z = ((ulong)seed << 32) | (step + 0x9E3779B9u);
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31) | 1UL;
    }

    static double NextUnit(ref ulong state)
    {
        state ^= state >> 12;
        state ^= state << 25;
        state ^= state >> 27;
        var val = state * 2685821657736338717UL;
        return (val >> 11) * (1.0 / (1UL << 53));
    }
}
