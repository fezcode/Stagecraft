using System.Text.Json;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Stagecraft.Timeline.Queries;
using Xunit;

namespace Stagecraft.Timeline.Tests;

public class TakeTimelineQueryTests
{
    [Fact]
    public void CursorAt_interpolates_between_samples_and_clamps_at_ends()
    {
        var timeline = new TakeTimeline(
        [
            new PointerMoveEvent { T = 1.0, X = 100, Y = 200, Sx = 100, Sy = 200 },
            new PointerMoveEvent { T = 2.0, X = 300, Y = 400, Sx = 300, Sy = 400 },
            new PointerMoveEvent { T = 4.0, X = 300, Y = 100, Sx = 300, Sy = 100 },
        ]);

        Assert.Equal(new FractionalPoint(100, 200), timeline.CursorAt(0.2));
        Assert.Equal(new FractionalPoint(100, 200), timeline.CursorAt(1.0));
        Assert.Equal(new FractionalPoint(200, 300), timeline.CursorAt(1.5));
        Assert.Equal(new FractionalPoint(300, 250), timeline.CursorAt(3.0));
        Assert.Equal(new FractionalPoint(300, 100), timeline.CursorAt(9.0));
    }

    [Fact]
    public void Scenes_and_active_directives_respect_duration_scene_and_toggle_scopes()
    {
        var sceneScope = new Dictionary<string, JsonElement>
        {
            ["scope"] = JsonSerializer.SerializeToElement("scene"),
        };
        var onArgs = new Dictionary<string, JsonElement>
        {
            ["enabled"] = JsonSerializer.SerializeToElement(true),
        };
        var offArgs = new Dictionary<string, JsonElement>
        {
            ["enabled"] = JsonSerializer.SerializeToElement(false),
        };

        var timeline = new TakeTimeline(
        [
            new TakeBeginEvent { T = 0, Canvas = [1920, 1080], Fps = 60 },
            new SceneBeginEvent { T = 0.0, Name = "setup", Index = 0, Hidden = true },
            new SceneEndEvent { T = 2.0, Name = "setup", Index = 0 },
            new SceneBeginEvent { T = 2.0, Name = "Main", Index = 1 },
            new DirectiveEvent { T = 2.5, Step = "s1", Name = "caption", Duration = 2.0 },
            new DirectiveEvent { T = 3.0, Step = "s2", Name = "redact", Args = sceneScope, Rect = [0, 0, 200, 960] },
            new DirectiveEvent { T = 3.0, Step = "s3", Name = "keycast", Args = onArgs },
            new DirectiveEvent { T = 5.0, Step = "s4", Name = "keycast", Args = offArgs },
            new SceneEndEvent { T = 6.0, Name = "Main", Index = 1 },
            new TakeEndEvent { T = 6.0, Status = TakeStatus.Complete },
        ]);

        var scenes = timeline.Scenes();
        Assert.Equal(2, scenes.Count);
        Assert.True(scenes[0].Hidden);
        Assert.Equal("Main", scenes[1].Name);
        Assert.Equal(2.0, scenes[1].Start);
        Assert.Equal(6.0, scenes[1].End);

        var at35 = timeline.ActiveDirectives(3.5).Select(d => d.Event.Name).ToList();
        Assert.Equal(["caption", "redact", "keycast"], at35);

        var at48 = timeline.ActiveDirectives(4.8).Select(d => d.Event.Name).ToList();
        Assert.Equal(["redact", "keycast"], at48); // caption ended at 4.5

        var at55 = timeline.ActiveDirectives(5.5).Select(d => d.Event.Name).ToList();
        Assert.Equal(["redact"], at55); // keycast turned off at 5.0

        Assert.Empty(timeline.ActiveDirectives(6.1)); // scene ended at 6.0
    }
}
