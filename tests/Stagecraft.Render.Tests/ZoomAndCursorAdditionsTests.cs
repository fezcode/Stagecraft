using Stagecraft.Lang.Registry;
using Stagecraft.Render.Camera;
using Stagecraft.Render.Cursor;
using Stagecraft.Render.Directives;
using Stagecraft.Render.Tests.Support;
using Stagecraft.Render.Themes;
using Stagecraft.Render.Timing;
using Stagecraft.Timeline.Events;
using Xunit;

namespace Stagecraft.Render.Tests;

/// <summary><c>zoom punch</c>, <c>zoom drift</c>, <c>zoom pulse</c>, <c>effect click-pulse</c> and the added cursor art.</summary>
public class ZoomAndCursorAdditionsTests
{
    const int W = 960, H = 600;

    static (CameraSimulator Camera, IReadOnlyList<TakeEvent> Events, TakeDirectives Directives) Camera(string body)
    {
        var events = RealTake.Run("target \"app\" { attach }\n" + body, (r, _) =>
        {
            r.At("button:\"Middle\"", 420, 280, 120, 40, "Button");
        });
        var index = new TakeIndex(events);
        var directives = DirectiveReader.Read(index);
        var cursor = new CursorTrack(index, directives, new CursorSettings(), W, H);
        return (new CameraSimulator(index, directives, cursor, new CameraSettings(), W, H), events, directives);
    }

    static double At(IReadOnlyList<TakeEvent> events, string name) => events.OfType<DirectiveEvent>().First(d => d.Name == name).T;

    [Fact]
    public void A_punch_snaps_in_holds_and_zooms_back_out_by_itself()
    {
        var (cam, events, directives) = Camera("""
            scene "s" {
              zoom punch button:"Middle" 2x 0.3s hold 1s
              wait 2s
            }
            """);
        Assert.Empty(directives.Warnings);
        var t0 = At(events, "zoom punch");
        Assert.Equal(2, cam.SampleAt(t0 + 0.3).Scale, 1);
        Assert.Equal(2, cam.SampleAt(t0 + 1.2).Scale, 2);
        Assert.Equal(1, cam.SampleAt(t0 + 0.3 + 1 + 0.45 + 0.05).Scale, 2);
        // The back-out ease overshoots on the way in, which is what makes it a punch.
        var peak = Enumerable.Range(0, 72).Select(i => cam.SampleAt(t0 + i / 240.0).Scale).Max();
        Assert.True(peak > 2.0, $"expected an overshoot past 2x, peak {peak:0.000}");
    }

    [Fact]
    public void A_drift_is_a_slow_push_that_does_not_block_the_script()
    {
        var (cam, events, _) = Camera("""
            scene "s" {
              zoom drift 1.2x 4s around button:"Middle"
              chapter "after"
              wait 4.2s
            }
            """);
        var t0 = At(events, "zoom drift");
        Assert.True(At(events, "chapter") - t0 < 0.1, "drift should not wait for its duration");
        Assert.InRange(cam.SampleAt(t0 + 1).Scale, 1.0, 1.06);
        Assert.Equal(1.2, cam.SampleAt(t0 + 4).Scale, 2);
    }

    [Fact]
    public void A_pulse_bumps_the_zoom_and_leaves_the_camera_where_it_was()
    {
        var (cam, events, directives) = Camera("""
            scene "s" {
              zoom pulse 1.2x 0.5s at button:"Middle"
              wait 1s
            }
            """);
        Assert.Single(directives.Pulses);
        var t0 = At(events, "zoom pulse");
        Assert.True(cam.SampleAt(t0 + 0.125).Scale > 1.15);
        var after = cam.SampleAt(t0 + 0.6);
        Assert.Equal(1, after.Scale, 6);
        Assert.Equal(W / 2.0, after.CenterX, 3);
    }

    [Fact]
    public void Click_pulse_bumps_on_each_click_while_it_is_on()
    {
        var (cam, events, _) = Camera("""
            scene "s" {
              effect click-pulse 1.1x
              click button:"Middle"
              wait 500ms
              effect click-pulse off
              click button:"Middle"
              wait 500ms
            }
            """);
        var downs = events.OfType<PointerDownEvent>().Select(d => d.T).ToList();
        Assert.Equal(2, downs.Count);
        Assert.True(cam.SampleAt(downs[0] + CameraSimulator.ClickPulseSeconds * 0.25).Scale > 1.08);
        Assert.Equal(1, cam.SampleAt(downs[1] + CameraSimulator.ClickPulseSeconds * 0.25).Scale, 6);
    }

    [Fact]
    public void The_pulse_envelope_rises_fast_and_settles_to_zero()
    {
        Assert.Equal(0, CameraSimulator.PulseEnvelope(0));
        Assert.Equal(1, CameraSimulator.PulseEnvelope(0.25), 6);
        Assert.Equal(0, CameraSimulator.PulseEnvelope(1));
        Assert.True(CameraSimulator.PulseEnvelope(0.1) > CameraSimulator.PulseEnvelope(0.9));
    }

    [Fact]
    public void Every_built_in_cursor_loads_and_the_language_knows_it()
    {
        foreach (var style in CursorLibrary.BuiltInStyles)
        {
            Assert.True(NameSets.CursorStyles.Contains(style), $"{style} missing from the language");
            var art = CursorLibrary.Get(style);
            Assert.True(art.Bounds.Contains(art.Hotspot), $"{style}: hotspot outside the art");
            // Picture() hands out the shared cached picture that renders draw with: never dispose it here.
            var picture = art.Picture(SkiaSharp.SKColors.White, RenderTheme.Resolve("midnight"), false);
            Assert.False(picture.CullRect.IsEmpty, $"{style} draws nothing");
        }
        Assert.Contains("arrow-neon", CursorLibrary.BuiltInStyles);
        Assert.All(CursorLibrary.FixedStyles.Where(s => s != "custom"), s => Assert.Contains(s, CursorLibrary.BuiltInStyles));
    }
}
