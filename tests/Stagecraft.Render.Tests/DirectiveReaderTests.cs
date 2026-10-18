using Stagecraft.Lang.Registry;
using Stagecraft.Render.Directives;
using Stagecraft.Render.Tests.Support;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Timeline;
using Xunit;

namespace Stagecraft.Render.Tests;

/// <summary>Every directive is read from events produced by the real runner, never from hand-written names.</summary>
public class DirectiveReaderTests
{
    const string Save = "button:\"Save\"";

    static TakeDirectives Read(string body, Action<Runner.Fakes.FakeTargetResolver, Runner.Fakes.FakeClock>? setup = null)
    {
        var script = "target \"app\" { attach }\n" + body;
        var events = RealTake.Run(script, (r, c) =>
        {
            r.At(Save, 400, 200, 120, 40, "Button");
            setup?.Invoke(r, c);
        });
        var read = DirectiveReader.Read(events);
        Assert.Empty(read.Warnings);
        return read;
    }

    [Fact]
    public void Every_render_verb_in_the_language_catalog_is_understood()
    {
        var catalog = StatementRegistry.Default.Verbs.Where(v => v.Kind == StatementKind.Render).Select(v => v.FullName).Distinct().Order();
        Assert.Equal(catalog, DirectiveNames.All.Order());
    }

    [Fact]
    public void Cursor_options_are_all_read()
    {
        var d = Read("""
            cursor arrow-mac size 1.4 color #ff0000 tilt full trail on ripple off hide-when-idle 2s hotspot (3, 4) stretch on smooth 0.4 scale-with-zoom on
            scene "s" {
              cursor hand tilt off hide-when-idle off
              cursor hide 0.3s fade
              cursor show
            }
            """);
        var c = d.Cursors[0];
        Assert.Equal("arrow-mac", c.Style);
        Assert.Equal(1.4, c.Size);
        Assert.Equal("#ff0000", c.Color);
        Assert.Equal(TiltMode.Full, c.Tilt);
        Assert.True(c.Trail);
        Assert.False(c.Ripple);
        Assert.Equal(2.0, c.HideWhenIdle);
        Assert.Equal(new FractionalPoint(3, 4), c.Hotspot);
        Assert.True(c.Stretch);
        Assert.Equal(0.4, c.Smooth);
        Assert.True(c.ScaleWithZoom);
        Assert.Equal(TiltMode.Off, d.Cursors[1].Tilt);
        Assert.Equal(0.0, d.Cursors[1].HideWhenIdle);
        Assert.Equal([false, true], d.CursorVisibility.Select(v => v.Visible));
        Assert.Equal(0.3, d.CursorVisibility[0].FadeSeconds, 6);
    }

    [Fact]
    public void Camera_directives_keep_their_targets_scales_and_durations()
    {
        var d = Read($$"""
            scene "s" {
              zoom to {{Save}} 1.5x 0.7s ease back-out hold
              zoom by 2x 0.5s around {{Save}}
              pan 0.9s to {{Save}}
              follow cursor 1.4x deadzone 25% lag 300ms
              follow off
              zoom out 0.6s
              shake 8px 300ms
            }
            """);
        Assert.Equal([CameraKind.ZoomTo, CameraKind.ZoomBy, CameraKind.Pan, CameraKind.FollowCursor, CameraKind.FollowOff, CameraKind.ZoomOut],
            d.Camera.Select(c => c.Kind));
        var zoom = d.Camera[0];
        Assert.Equal(1.5, zoom.Scale);
        Assert.Equal(0.7, zoom.Duration, 6);
        Assert.Equal("back-out", zoom.Ease);
        Assert.True(zoom.Hold);
        Assert.Equal(new(400, 200, 120, 40), zoom.Rect);
        Assert.Equal(2.0, d.Camera[1].Scale);
        Assert.Equal(new FractionalPoint(460, 220), d.Camera[1].Point);
        Assert.Equal(new FractionalPoint(460, 220), d.Camera[2].Point);
        Assert.Equal(0.9, d.Camera[2].Duration, 6);
        Assert.Equal(1.4, d.Camera[3].Scale);
        Assert.Equal(25, d.Camera[3].DeadzonePercent);
        Assert.Equal(0.3, d.Camera[3].LagSeconds!.Value, 6);
        Assert.Equal(8, Assert.Single(d.Shakes).AmountPx);
    }

    [Fact]
    public void Captions_callouts_keycast_and_title_cards_keep_their_options()
    {
        var d = Read($$"""
            scene "s" {
              keycast on style bar position top show-mouse on key-labels words
              caption "top one" 2s at top style subtitle animate typewriter
              caption "on it" 1s at {{Save}}
              caption "plain"
              callout "look" pointing {{Save}} 1s side left
              title-card "Title" subtitle "Sub" 1s
              keycast off
            }
            """);
        var k = d.Keycasts[0];
        Assert.True(k.Enabled);
        Assert.Equal(("bar", "top", true, "words"), (k.Style, k.Position, k.ShowMouse, k.KeyLabels));
        Assert.False(d.Keycasts[1].Enabled);
        Assert.Equal((CaptionAnchor.Top, "subtitle", "typewriter"), (d.Captions[0].Anchor, d.Captions[0].Style, d.Captions[0].Animate));
        Assert.Equal(CaptionAnchor.Target, d.Captions[1].Anchor);
        Assert.Equal(new FractionalPoint(460, 220), d.Captions[1].TargetPoint);
        Assert.Equal((CaptionAnchor.Bottom, "lower-third", 2.5), (d.Captions[2].Anchor, d.Captions[2].Style, d.Captions[2].Duration));
        var callout = Assert.Single(d.Callouts);
        Assert.Equal(("look", "left", new FractionalPoint(460, 220)), (callout.Text, callout.Side, callout.Target));
        Assert.Equal(("Title", "Sub"), (d.TitleCards[0].Text, d.TitleCards[0].Subtitle));
    }

    [Fact]
    public void Region_effects_follow_their_track_and_end_per_their_lifespan()
    {
        var d = Read($$"""
            scene "s" {
              highlight {{Save}} 0.5s style glow color #00ff00
              redact pane:"moving" style bar sensitive
              blur {{Save}} 0.4s radius 20
              spotlight {{Save}} 0.5s dim 70%
              wait 0.8s
            }
            scene "next" { wait 0.2s }
            """, (r, clock) => r.RegisterDynamic("pane:\"moving\"", () =>
            {
                var x = 100 + (int)Math.Round(clock.Now * 200);
                var rect = new PixelRect(RealTake.CaptureBounds.X + x, RealTake.CaptureBounds.Y + 50, 80, 30);
                return new ResolvedTarget(new PixelPoint(rect.X + 40, rect.Y + 15), rect, "pane", null);
            }));

        var highlight = d.Regions.Single(r => r.Kind == RegionKind.Highlight);
        Assert.Equal(("glow", "#00ff00", 0.5), (highlight.Style, highlight.Color, highlight.Duration));
        var redact = d.Regions.Single(r => r.Kind == RegionKind.Redact);
        Assert.Equal("bar", redact.Style);
        Assert.True(redact.Sensitive);
        Assert.True(redact.Track.SampleCount >= 5);
        var later = redact.Track.At(redact.T + 0.5);
        Assert.InRange(later.X, redact.Track.At(redact.T).X + 80, redact.Track.At(redact.T).X + 120);
        var interpolated = redact.Track.At(redact.T + 0.15);
        Assert.InRange(interpolated.X, redact.Track.At(redact.T + 0.1).X, redact.Track.At(redact.T + 0.2).X);
        var sceneEnd = d.Regions.Max(r => r.End);
        Assert.Equal(sceneEnd, redact.End);
        var blur = d.Regions.Single(r => r.Kind == RegionKind.Blur);
        Assert.Equal((20.0, 0.4), (blur.Radius!.Value, Math.Round(blur.Duration, 6)));
        Assert.Equal(70, d.Regions.Single(r => r.Kind == RegionKind.Spotlight).DimPercent);
    }

    [Fact]
    public void Timeline_marks_transitions_effects_and_slides_are_read()
    {
        var d = Read("""
            scene "s" {
              transition dip-to-color #ff00ff 0.5s
              effect vignette 0.4 scene
              effect auto-zoom off
              effect frame rounded 14 shadow soft padding 40
              chapter "Intro part"
              beat "poster"
              cut 2s
              speed-ramp 4x 1s
              slide hero "Hello" 2s transition zoom-blur 0.3s
              slide feature 1s over { title "x" }
            }
            """);
        var transition = Assert.Single(d.Transitions).Value;
        Assert.Equal(("dip-to-color", 0.5, "#ff00ff"), (transition.Name, transition.Seconds, transition.Color));
        Assert.Equal(["0.4"], d.Effects[0].Params);
        Assert.True(d.Effects[1].Off);
        Assert.Equal(["rounded", "14", "shadow", "soft", "padding", "40"], d.Effects[2].Params);
        Assert.Equal("Intro part", Assert.Single(d.Chapters).Name);
        Assert.Equal("poster", Assert.Single(d.Beats).Name);
        Assert.Equal(2.0, Assert.Single(d.Cuts).Duration, 6);
        var ramp = Assert.Single(d.SpeedRamps);
        Assert.Equal((4.0, 1.0), (ramp.Factor, Math.Round(ramp.Duration, 6)));
        Assert.False(d.Slides[0].Over);
        Assert.Equal(("zoom-blur", 0.3), (d.Slides[0].Transition!.Name, d.Slides[0].Transition!.Seconds!.Value));
        Assert.True(d.Slides[1].Over);
    }
}
