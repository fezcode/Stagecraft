using Stagecraft.Render.Directives;
using Stagecraft.Render.Tests.Support;
using Stagecraft.Render.Timeline;
using Stagecraft.Render.Timing;
using Stagecraft.Timeline.Events;
using Xunit;

namespace Stagecraft.Render.Tests;

/// <summary>Spec 03 §2 and spec 01 §4: what the output shows at each time.</summary>
public class EdlTests
{
    static (EdlTimeline Edl, IReadOnlyList<TakeEvent> Events) Edl(string script, string transition = "fade", double seconds = 0.4)
    {
        var events = RealTake.Run(script);
        var index = new TakeIndex(events);
        return (new EdlTimeline(index, DirectiveReader.Read(index), ScriptInfo.FromText(script), transition, seconds), events);
    }

    [Fact]
    public void An_inserted_slide_replaces_the_footage_recorded_while_it_was_shown()
    {
        var (edl, events) = Edl("""
            target "app" { attach }
            scene "s" {
              wait 1s
              slide hero "Hello" 2s
              wait 1s
            }
            """, "cut", 0);
        var slideAt = events.OfType<DirectiveEvent>().Single(d => d.Name == "slide").T;
        var slide = Assert.Single(edl.Segments, s => s.Kind == EdlSegmentKind.InsertedSlide);
        Assert.Equal(2.0, slide.OutputEnd - slide.OutputStart, 6);
        Assert.DoesNotContain(edl.Segments, s => s.Kind == EdlSegmentKind.LiveFootage && s.SourceStart < slideAt + 2 - 1e-6 && s.SourceEnd > slideAt + 1e-6);
        Assert.Equal(events.Max(e => e.T), edl.TotalOutputDuration, 3); // 1 s live + 2 s slide + 1 s live, no duplicate wait
        Assert.Equal(slideAt + 2, edl.SampleAtOutputTime(slide.OutputEnd + 0.01).SourceTimeSeconds, 1);
    }

    [Fact]
    public void Hidden_scenes_and_cuts_are_removed_and_speed_ramps_change_the_rate()
    {
        var (edl, events) = Edl("""
            target "app" { attach }
            scene "setup" hidden { wait 2s }
            scene "demo" {
              wait 1s
              cut 1s
              wait 1s
              speed-ramp 4x 2s
              wait 2s
              wait 1s
            }
            """, "cut", 0);
        var demo = events.OfType<SceneBeginEvent>().Single(s => s.Name == "demo").T;
        Assert.Equal(demo, edl.SampleAtOutputTime(0).SourceTimeSeconds, 3);
        // 1 s live, the next 1 s cut, 2 s at 4x (0.5 s), 1 s live; the hidden setup scene is gone.
        Assert.Equal(2.5, edl.TotalOutputDuration, 2);
        Assert.Equal(demo + 2.0, edl.SampleAtOutputTime(1.0 + 1e-3).SourceTimeSeconds, 2);
        var ramp = edl.Segments.Single(s => s.SpeedMultiplier == 4);
        Assert.Equal(0.5, ramp.OutputEnd - ramp.OutputStart, 3);
    }

    [Fact]
    public void A_transition_overlaps_two_live_segments_and_the_outgoing_one_keeps_playing()
    {
        var (edl, _) = Edl("""
            target "app" { attach }
            scene "one" { wait 2s }
            scene "two" transition dip-to-color #ff00ff 0.5s { wait 2s }
            """);
        var two = edl.Segments[1];
        Assert.Equal("dip-to-color", two.TransitionInName);
        var a = edl.SampleAtOutputTime(two.OutputStart + 0.1);
        var b = edl.SampleAtOutputTime(two.OutputStart + 0.3);
        Assert.Equal("dip-to-color", a.TransitionKind);
        Assert.Equal("#ff00ff", a.TransitionColor);
        Assert.True(b.FromSourceTimeSeconds > a.FromSourceTimeSeconds + 0.15, "the outgoing scene is live, not a frozen frame");
        Assert.True(b.TransitionProgress > a.TransitionProgress);
        Assert.Equal(3.5, edl.TotalOutputDuration, 2);
    }

    [Fact]
    public void A_transition_directive_inside_a_scene_and_the_preset_default_are_used()
    {
        var (edl, _) = Edl("""
            target "app" { attach }
            scene "one" { wait 1s }
            scene "two" {
              transition iris 0.3s
              wait 1s
            }
            scene "three" { wait 1s }
            """, "fade", 0.4);
        Assert.Equal(("iris", 0.3), (edl.Segments[1].TransitionInName, Math.Round(edl.Segments[1].TransitionInDuration, 3)));
        Assert.Equal(("fade", 0.4), (edl.Segments[2].TransitionInName, Math.Round(edl.Segments[2].TransitionInDuration, 3)));
    }

    [Fact]
    public void Chapters_start_at_zero_use_scene_names_and_explicit_chapters()
    {
        var (edl, _) = Edl("""
            target "app" { attach }
            scene "setup" hidden { wait 1s }
            scene "Intro" { wait 2s }
            scene "Merge tabs" {
              wait 1s
              chapter "Drop to merge"
              wait 2s
            }
            scene "Credits" chapter off { wait 1s }
            """, "cut", 0);
        Assert.Equal(["Intro", "Merge tabs", "Drop to merge"], edl.Chapters.Select(c => c.Title));
        Assert.Equal(0, edl.Chapters[0].OutputTimeSeconds);
        Assert.Equal(2, edl.Chapters[1].OutputTimeSeconds, 2);
        Assert.Equal(3, edl.Chapters[2].OutputTimeSeconds, 2);
        Assert.Equal("00:00 Intro\n00:02 Merge tabs\n00:03 Drop to merge\n", Compositor.RenderReport.FormatYouTubeChapters(edl.Chapters));
    }

    [Fact]
    public void The_poster_is_the_poster_beat_or_the_middle_of_the_first_scene()
    {
        var (withBeat, _) = Edl("""
            target "app" { attach }
            scene "a" {
              wait 1.5s
              beat "poster"
              wait 1s
            }
            """, "cut", 0);
        Assert.Equal(1.5, withBeat.PosterOutputTime, 2);
        var (plain, _) = Edl("""
            target "app" { attach }
            scene "a" { wait 2s }
            scene "b" { wait 2s }
            """, "cut", 0);
        Assert.Equal(1.0, plain.PosterOutputTime, 2);
    }
}
