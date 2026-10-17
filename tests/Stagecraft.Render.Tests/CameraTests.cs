using Stagecraft.Render.Camera;
using Stagecraft.Render.Cursor;
using Stagecraft.Render.Directives;
using Stagecraft.Render.Tests.Support;
using Stagecraft.Render.Themes;
using Stagecraft.Render.Timing;
using Stagecraft.Timeline.Events;
using Xunit;

namespace Stagecraft.Render.Tests;

/// <summary>Spec 03 §5, against events from the real runner.</summary>
public class CameraTests
{
    const int W = 960, H = 600;

    static (CameraSimulator Camera, IReadOnlyList<TakeEvent> Events) Camera(string body, CameraSettings? settings = null)
    {
        var events = RealTake.Run("target \"app\" { attach }\n" + body, (r, _) =>
        {
            r.At("button:\"Save\"", 800, 40, 120, 40, "Button");
            r.At("button:\"Middle\"", 420, 280, 120, 40, "Button");
            r.At("button:\"Corner\"", 20, 540, 60, 40, "Button");
        });
        var index = new TakeIndex(events);
        var directives = DirectiveReader.Read(index);
        var cursor = new CursorTrack(index, directives, new CursorSettings(), W, H);
        return (new CameraSimulator(index, directives, cursor, settings ?? new CameraSettings(), W, H), events);
    }

    static double At(IReadOnlyList<TakeEvent> events, string name) => events.OfType<DirectiveEvent>().First(d => d.Name == name).T;

    static void AssertInsideFootage(CameraSampleState s)
    {
        var hw = W / s.Scale / 2;
        var hh = H / s.Scale / 2;
        Assert.InRange(s.CenterX, hw - 0.5, W - hw + 0.5);
        Assert.InRange(s.CenterY, hh - 0.5, H - hh + 0.5);
    }

    [Fact]
    public void A_zoom_lands_exactly_at_its_authored_duration()
    {
        var (cam, events) = Camera("""
            scene "s" {
              zoom to button:"Middle" 1.5x 0.8s
              wait 1s
            }
            """);
        var t0 = At(events, "zoom to");
        var end = cam.SampleAt(t0 + 0.8);
        Assert.Equal(1.5, end.Scale, 2);
        Assert.Equal(480, end.CenterX, 0);
        Assert.Equal(300, end.CenterY, 0);
        var mid = cam.SampleAt(t0 + 0.4);
        Assert.InRange(mid.Scale, 1.1, 1.45);
        Assert.Equal(1.5, cam.SampleAt(t0 + 1.2).Scale, 3);
    }

    [Fact]
    public void Centre_and_scale_arrive_together_even_near_an_edge()
    {
        var (cam, events) = Camera("""
            scene "s" {
              zoom to button:"Save" 2x 0.8s
              wait 1s
            }
            """);
        var t0 = At(events, "zoom to");
        for (var t = t0; t <= t0 + 1.0; t += 1 / 240.0) AssertInsideFootage(cam.SampleAt(t));
        var end = cam.SampleAt(t0 + 0.8);
        Assert.Equal(2.0, end.Scale, 2);
        Assert.Equal(W - W / 4.0, end.CenterX, 0); // clamped against the target scale, reached on time
        Assert.Equal(H / 4.0, end.CenterY, 0);
        Assert.True(cam.SampleAt(t0 + 0.6).CenterX > 600, "the centre must not wait for the zoom to grow");
    }

    [Fact]
    public void Scale_moves_in_log_space_and_interruptions_stay_continuous()
    {
        var (cam, events) = Camera("""
            scene "s" {
              zoom to button:"Middle" 3x 1s async
              wait 500ms
              zoom out 0.6s
              wait 1s
            }
            """);
        var t0 = At(events, "zoom to");
        for (var t = t0; t < t0 + 1.4; t += 1 / 240.0)
        {
            var a = cam.SampleAt(t);
            var b = cam.SampleAt(t + 1 / 240.0);
            Assert.True(Math.Abs(Math.Log(b.Scale) - Math.Log(a.Scale)) < 0.03, $"jump at {t}");
            Assert.True(Math.Abs(b.CenterX - a.CenterX) < 6, $"centre jump at {t}");
        }
        Assert.Equal(1.0, cam.SampleAt(t0 + 0.5 + 0.6).Scale, 3);
    }

    [Fact]
    public void Pan_moves_the_centre_and_zoom_by_keeps_its_point_still()
    {
        var (cam, events) = Camera("""
            scene "s" {
              zoom to button:"Middle" 2x 0.5s
              pan 0.6s to button:"Corner"
              zoom by 1.5x 0.5s around button:"Corner"
              wait 600ms
            }
            """);
        var pan = At(events, "pan");
        var afterPan = cam.SampleAt(pan + 0.6);
        Assert.True(afterPan.CenterX < 300 && afterPan.CenterY > 400, $"centre ({afterPan.CenterX}, {afterPan.CenterY})");
        var by = At(events, "zoom by");
        Assert.Equal(3.0, cam.SampleAt(by + 0.5).Scale, 2);
    }

    [Fact]
    public void Follow_cursor_moves_only_when_the_cursor_leaves_the_dead_zone()
    {
        var (cam, events) = Camera("""
            scene "s" {
              move to (480, 300) 0.3s
              follow cursor 2x deadzone 30% lag 150ms
              wait 1s
              move to (500, 310) 0.3s
              wait 500ms
              move to (850, 500) 0.5s
              wait 1s
            }
            """);
        var follow = At(events, "follow cursor");
        var settled = cam.SampleAt(follow + 1.0);
        Assert.Equal(2.0, settled.Scale, 2);
        var small = cam.SampleAt(follow + 1.0 + 0.8);
        Assert.Equal(settled.CenterX, small.CenterX, 0); // a 20 px nudge stays inside the dead zone
        var far = cam.SampleAt(follow + 1.0 + 0.8 + 1.2);
        Assert.True(far.CenterX > settled.CenterX + 100, "the camera followed the cursor out of the dead zone");
        AssertInsideFootage(far);
    }

    [Fact]
    public void Auto_zoom_zooms_in_on_a_click_cluster_and_back_out_after_idle()
    {
        var (cam, events) = Camera("""
            scene "s" {
              click button:"Middle"
              wait 500ms
              click (500, 330)
              wait 3s
            }
            """, new CameraSettings { AutoZoom = true });
        var clicks = events.OfType<PointerDownEvent>().ToList();
        Assert.InRange(cam.SampleAt(clicks[0].T).Scale, 1.45, 1.61);
        Assert.Equal(1.6, cam.SampleAt(clicks[1].T + 0.5).Scale, 2);
        Assert.Equal(1.0, cam.SampleAt(clicks[1].T + AutoZoomPlanner.Idle + AutoZoomPlanner.OutSeconds + 0.05).Scale, 3);
    }

    [Fact]
    public void Auto_zoom_yields_only_during_an_explicit_zoom_span()
    {
        var (cam, events) = Camera("""
            scene "s" {
              zoom to button:"Save" 2x 0.5s
              click button:"Save"
              zoom out 0.5s
              wait 1s
              click button:"Middle"
              wait 3s
            }
            """, new CameraSettings { AutoZoom = true });
        var clicks = events.OfType<PointerDownEvent>().ToList();
        Assert.Equal(2.0, cam.SampleAt(clicks[0].T).Scale, 2); // the explicit zoom, not 1.6
        Assert.InRange(cam.SampleAt(clicks[1].T + 0.3).Scale, 1.55, 1.61); // auto-zoom still works later
    }

    [Fact]
    public void Shake_uses_its_amount_and_decays()
    {
        var (cam, events) = Camera("""
            scene "s" {
              shake 20px 400ms
              wait 500ms
            }
            """);
        var t0 = At(events, "shake");
        var peak = Enumerable.Range(0, 40).Select(i => cam.SampleAt(t0 + i / 400.0)).Max(s => Math.Abs(s.ShakeOffsetX));
        Assert.InRange(peak, 8, 20);
        Assert.Equal(0, cam.SampleAt(t0 + 0.45).ShakeOffsetX, 6);
    }
}
