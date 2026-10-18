using System.Text.Json;
using Stagecraft.Render.Tests.Support;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Xunit;

namespace Stagecraft.Render.Tests;

/// <summary>The directive event contract the renderer relies on, checked against the real runner.</summary>
public class DirectiveContractTests
{
    [Fact]
    public void Tracked_directives_carry_a_take_unique_track_id_that_track_rect_updates_use()
    {
        var events = RealTake.Run("""
            target "app" { attach }
            scene "s" {
              repeat 2 {
                redact pane:"secret" 0.3s
                wait 0.4s
              }
            }
            """, (r, _) => r.At("pane:\"secret\"", 10, 20, 100, 40));

        var redacts = events.OfType<DirectiveEvent>().Where(d => d.Name == "redact").ToList();
        Assert.Equal(2, redacts.Count);
        var ids = redacts.Select(d => d.Args["trackId"].GetString()).ToList();
        Assert.Equal(2, ids.Distinct().Count());
        foreach (var redact in redacts)
        {
            var id = redact.Args["trackId"].GetString();
            var updates = events.OfType<TrackRectEvent>().Where(e => e.Id == id).ToList();
            Assert.NotEmpty(updates);
            Assert.All(updates, u => Assert.InRange(u.T, redact.T, redact.T + 0.3 + 1e-6));
        }
    }

    [Fact]
    public void A_tracker_whose_element_disappears_warns_once_and_never_fails_the_run()
    {
        var events = RealTake.Run("""
            target "app" { attach }
            scene "s" {
              redact pane:"secret" 0.6s
              wait 0.7s
            }
            """, (r, clock) => r.RegisterDynamic("pane:\"secret\"", () => clock.Now < 0.25
                ? new ResolvedTarget(new PixelPoint(160, 140), new PixelRect(110, 120, 100, 40), "pane", null)
                : throw new RunnerException("STG2101", "pane \"secret\" not found")));

        var warning = Assert.Single(events.OfType<WarningEvent>(), w => w.Code == DirectiveLogger.TrackLostCode);
        Assert.True(warning.T >= 0.25);
        var updates = events.OfType<TrackRectEvent>().ToList();
        Assert.NotEmpty(updates);
        Assert.All(updates, u => Assert.True(u.T < 0.25 + 1e-6));
        Assert.Contains(events, e => e is SceneEndEvent);
    }

    [Fact]
    public void A_cursor_hotspot_is_logged_as_literal_art_coordinates_not_resolved_on_screen()
    {
        var events = RealTake.Run("""
            target "app" { attach }
            cursor custom "pen.svg" hotspot (3, 4)
            scene "s" { wait 0.1s }
            """);

        var cursor = Assert.Single(events.OfType<DirectiveEvent>(), d => d.Name == "cursor");
        Assert.Equal(JsonValueKind.Array, cursor.Args["hotspot"].ValueKind);
        Assert.Equal([3.0, 4.0], cursor.Args["hotspot"].EnumerateArray().Select(e => e.GetDouble()));
        Assert.Null(cursor.Point);
        Assert.DoesNotContain(events.OfType<TargetResolvedEvent>(), t => t.Step == cursor.Step);
    }
}
