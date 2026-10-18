using Stagecraft.Render.Cursor;
using Stagecraft.Render.Directives;
using Stagecraft.Render.Tests.Support;
using Stagecraft.Render.Themes;
using Stagecraft.Render.Timing;
using Xunit;

namespace Stagecraft.Render.Tests;

/// <summary>Spec 03 §4.3: θ* = clamp(±28°, 0.6 · signedAngle(rest, v̂) · smoothstep(40, 900, |v|)), spring ω = 18.</summary>
public class CursorTiltTests
{
    const double Fast = 2000;

    [Theory]
    [InlineData(1, 0, 28)]       // right: tip swings clockwise towards the travel
    [InlineData(-1, 0, -27)]     // left: counter-clockwise, 0.6 × -45°
    [InlineData(0, -1, 27)]      // up: 0.6 × 45°
    [InlineData(0, 1, -28)]      // down: the short way round is counter-clockwise
    [InlineData(-1, -1, 0)]      // up-left: already pointing that way
    [InlineData(1, -1, 28)]      // up-right
    [InlineData(-1, 1, -28)]     // down-left
    public void Target_angle_follows_the_spec_for_each_direction(double dx, double dy, double expected)
    {
        var len = Math.Sqrt(dx * dx + dy * dy);
        Assert.Equal(expected, CursorTilt.Target(dx / len * Fast, dy / len * Fast, TiltMode.On), 1);
    }

    [Fact]
    public void Slow_moves_barely_tilt_and_medium_moves_tilt_partly()
    {
        Assert.Equal(0, CursorTilt.Target(30, 0, TiltMode.On), 6);
        var medium = CursorTilt.Target(300, 0, TiltMode.On);
        Assert.InRange(medium, 3, 20);
        Assert.Equal(0, CursorTilt.Target(Fast, 0, TiltMode.Off), 6);
    }

    [Fact]
    public void Moving_directly_away_from_the_tip_keeps_its_lean_instead_of_flipping()
    {
        // Down-right is ±180° from the rest direction: noise must not flip the lean from one side to the other.
        Assert.Equal(28, CursorTilt.Target(Fast, Fast + 1, TiltMode.On, current: 20), 1);
        Assert.Equal(-28, CursorTilt.Target(Fast + 1, Fast, TiltMode.On, current: -20), 1);
    }

    [Fact]
    public void Tilt_full_aligns_further_but_never_turns_the_arrow_upside_down()
    {
        Assert.Equal(45, CursorTilt.Target(0, -Fast, TiltMode.Full), 1);
        Assert.Equal(90, CursorTilt.Target(Fast, 0, TiltMode.Full), 1);
        Assert.Equal(-90, CursorTilt.Target(0, Fast, TiltMode.Full), 1);
    }

    [Fact]
    public void The_spring_eases_in_and_settles_back_upright_after_the_cursor_stops()
    {
        var sim = CursorTilt.Simulate(2.0, t => t < 0.6 ? (Fast, 0) : (0, 0), _ => TiltMode.On);
        Assert.InRange(CursorTilt.Sample(sim, 0.02), 0, 10);       // eases in, no snap
        Assert.InRange(CursorTilt.Sample(sim, 0.55), 26, 28.5);   // has caught up while moving
        Assert.InRange(CursorTilt.Sample(sim, 0.9), 0, 8);        // easing back
        Assert.InRange(Math.Abs(CursorTilt.Sample(sim, 1.4)), 0, 0.3); // settled upright
        Assert.True(sim.All(v => v <= 28.6), "critically damped: no overshoot past the limit");
    }

    [Fact]
    public void A_real_rightward_move_leans_clockwise_then_settles()
    {
        var events = RealTake.Run("""
            target "app" { attach }
            scene "s" {
              move to (100, 300) 0.3s
              wait 200ms
              move to (800, 300) 0.6s path straight
              wait 800ms
            }
            """);
        var track = new CursorTrack(new TakeIndex(events), null, new CursorSettings(), 960, 600);
        var start = events.OfType<Stagecraft.Timeline.Events.StepBeginEvent>().Where(s => s.Verb.StartsWith("move", StringComparison.Ordinal)).ElementAt(1).T;
        var mid = track.SampleAt(start + 0.35);
        Assert.True(mid.SpeedPxPerSec > 900);
        Assert.InRange(mid.TiltDegrees, 15, 28.5);
        Assert.InRange(Math.Abs(track.SampleAt(start + 0.6 + 0.7).TiltDegrees), 0, 1);
    }
}
