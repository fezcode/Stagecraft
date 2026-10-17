using Stagecraft.Render.Directives;
using Stagecraft.Render.Overlays;
using Stagecraft.Render.Tests.Support;
using Stagecraft.Render.Themes;
using Stagecraft.Render.Timing;
using Stagecraft.Timeline.Events;
using Xunit;

namespace Stagecraft.Render.Tests;

/// <summary>Spec 03 §6, from real key and pointer events.</summary>
public class KeycastTests
{
    static (KeycastTrack Track, IReadOnlyList<TakeEvent> Events) Keycast(string body, KeycastSettings? settings = null)
    {
        var events = RealTake.Run("target \"app\" { attach }\n" + body, (r, _) => r.At("button:\"Save\"", 400, 200, 120, 40, "Button"));
        var index = new TakeIndex(events);
        return (new KeycastTrack(index, DirectiveReader.Read(index), settings ?? new KeycastSettings()), events);
    }

    [Fact]
    public void Typed_text_is_one_growing_string_that_stays_visible_while_typing()
    {
        var (track, events) = Keycast("""
            scene "s" {
              type "merge" 80ms/char
              wait 2s
            }
            """);
        var entry = Assert.Single(track.Entries);
        Assert.Equal(KeycastKind.Typed, entry.Kind);
        var keys = events.OfType<KeyDownEvent>().ToList();
        Assert.Equal("me", entry.TextAt(keys[1].T + 0.01));
        Assert.Equal("merge", entry.TextAt(keys[^1].T + 0.01));
        // No fade restart per key: fully opaque between keystrokes once in.
        foreach (var k in keys.Skip(2)) Assert.Equal(1.0, track.VisibleAt(k.T + 0.03).Single().Opacity, 3);
        Assert.Empty(track.VisibleAt(keys[^1].T + KeycastTrack.Linger + 0.01));
    }

    [Fact]
    public void A_chord_is_shown_as_its_keys_together()
    {
        var (track, _) = Keycast("""
            scene "s" {
              keys ctrl+shift+p
              wait 500ms
              keys escape
              wait 2s
            }
            """);
        Assert.Equal(2, track.Entries.Count);
        Assert.Equal(["Ctrl", "Shift", "P"], track.Entries[0].Keys);
        Assert.Equal(["Esc"], track.Entries[1].Keys);
        Assert.NotNull(track.Entries[0].ReplacedAt); // crossfades into the next entry
        Assert.Equal(["⌃", "⇧", "P"], Keycast("""
            scene "s" {
              keycast on key-labels symbols
              keys ctrl+shift+p
            }
            """).Track.Entries[0].Keys);
    }

    [Fact]
    public void Secrets_show_as_dots()
    {
        var (track, events) = Keycast("""
            scene "s" {
              type secret "hunter2"
              wait 1s
            }
            """);
        var entry = Assert.Single(track.Entries);
        Assert.Equal("•••", entry.TextAt(events.OfType<KeyDownEvent>().Last().T));
        Assert.DoesNotContain(events.OfType<KeyDownEvent>(), k => k.Display.Contains('h', StringComparison.Ordinal));
    }

    [Fact]
    public void Show_mouse_labels_clicks_double_clicks_right_clicks_and_drags()
    {
        var (track, _) = Keycast("""
            scene "s" {
              keycast on show-mouse on style bar position top
              click button:"Save"
              wait 1.5s
              double-click (300, 300)
              wait 1.5s
              right-click (300, 300)
              wait 1.5s
              drag from (100, 100) to (400, 300) 0.5s
              wait 1s
            }
            """);
        Assert.Equal(["Click", "Double-click", "Right-click", "Drag"], track.Entries.Select(e => e.Keys[0]));
        Assert.All(track.Entries, e => Assert.Equal(("bar", "top"), (e.Style.Style, e.Style.Position)));
    }

    [Fact]
    public void Keycast_off_hides_keys_and_the_preset_decides_the_default()
    {
        var (off, _) = Keycast("""
            scene "s" {
              keycast off
              keys ctrl+s
              keycast on
              keys ctrl+z
            }
            """);
        Assert.Equal(["Ctrl", "Z"], Assert.Single(off.Entries).Keys);
        var (disabled, _) = Keycast("""
            scene "s" { keys ctrl+s }
            """, new KeycastSettings { Enabled = false });
        Assert.Empty(disabled.Entries);
    }
}
