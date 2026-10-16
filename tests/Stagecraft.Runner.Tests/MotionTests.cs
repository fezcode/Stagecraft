using Stagecraft.Runner.Motion;
using Stagecraft.Timeline;
using Xunit;

namespace Stagecraft.Runner.Tests;

public class MotionTests
{
    [Theory]
    [InlineData(0, 0.35)]
    [InlineData(100, 0.35)]       // 0.25 + 100/2200 = 0.295 -> clamped to 0.35
    [InlineData(550, 0.50)]       // 0.25 + 550/2200 = 0.50
    [InlineData(1100, 0.75)]      // 0.25 + 1100/2200 = 0.75
    [InlineData(2500, 0.90)]      // 0.25 + 2500/2200 = 1.386 -> clamped to 0.90
    public void Auto_duration_follows_spec_formula(double distance, double expected)
    {
        var d = PathSampler.AutoDuration(new PixelPoint(0, 0), new PixelPoint((int)distance, 0));
        Assert.Equal(expected, d, 3);
    }

    [Theory]
    [InlineData("linear")]
    [InlineData("ease-in")]
    [InlineData("ease-out")]
    [InlineData("ease-in-out")]
    [InlineData("smoothstep")]
    [InlineData("expo-out")]
    [InlineData("back-out")]
    public void All_easings_map_zero_to_zero_and_one_to_one(string name)
    {
        Assert.Equal(0.0, Easings.Evaluate(name, 0.0), 6);
        Assert.Equal(1.0, Easings.Evaluate(name, 1.0), 6);
        var mid = Easings.Evaluate(name, 0.5);
        Assert.InRange(mid, 0.05, 1.15);
        if (name == "back-out")
        {
            // back-out overshoots 1.0 before settling at 1.0
            Assert.True(Easings.Evaluate("back-out", 0.75) > 1.0);
        }
    }

    [Fact]
    public void Straight_arc_and_human_paths_start_at_origin_and_land_on_exact_target()
    {
        var from = new PixelPoint(100, 200);
        var to = new PixelPoint(700, 200);

        var straight = PathSampler.Sample(from, to, 0.5, 240, "straight", "linear");
        Assert.Equal(121, straight.Count); // t=0 plus 120 ticks at 240 Hz
        Assert.Equal(from, straight[0].Point);
        Assert.Equal(to, straight[^1].Point);
        Assert.All(straight, s => Assert.Equal(200, s.Point.Y));

        var arc = PathSampler.Sample(from, to, 0.5, 240, "arc", "ease-in-out");
        Assert.Equal(from, arc[0].Point);
        Assert.Equal(to, arc[^1].Point);
        // Arc bows perpendicular to the horizontal chord (Y != 200 near midpoint)
        var midArc = arc[arc.Count / 2].Point;
        Assert.NotEqual(200, midArc.Y);

        var human1 = PathSampler.Sample(from, to, 0.5, 240, "human", "ease-in-out", seed: 42, stepIndex: 3);
        var human2 = PathSampler.Sample(from, to, 0.5, 240, "human", "ease-in-out", seed: 42, stepIndex: 3);
        var humanOtherSeed = PathSampler.Sample(from, to, 0.5, 240, "human", "ease-in-out", seed: 99, stepIndex: 3);
        Assert.Equal(from, human1[0].Point);
        Assert.Equal(to, human1[^1].Point);
        Assert.Equal(human1, human2); // deterministic for same seed + step
        Assert.NotEqual(human1, humanOtherSeed);
    }

    [Fact]
    public void Arc_chooses_side_that_stays_inside_window_bounds()
    {
        var bounds = new PixelRect(0, 0, 800, 600);
        // Very close to top edge (Y = 5): bowing upward (Y < 0) would cross the top edge, so it must bow downward (Y > 5)
        var samples = PathSampler.Sample(
            new PixelPoint(100, 5), new PixelPoint(700, 5), 0.5, 100, "arc", "linear", windowBounds: bounds);
        var mid = samples[samples.Count / 2].Point;
        Assert.True(mid.Y > 5, $"Expected arc to bow inward (> 5), got Y={mid.Y}");
    }
}
