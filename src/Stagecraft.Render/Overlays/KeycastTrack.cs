using Stagecraft.Render.Directives;
using Stagecraft.Render.Themes;
using Stagecraft.Render.Timing;

namespace Stagecraft.Render.Overlays;

public enum KeycastKind { Chord, Typed, Mouse }

/// <summary>Style options in force for an entry (from the preset, then <c>keycast …</c> directives).</summary>
public sealed record KeycastStyle(string Style, string Position, bool ShowMouse, string KeyLabels);

/// <summary>One thing the keycast shows: a chord, a typed string, or a mouse action.</summary>
public sealed record KeycastEntry(double Start, double End, KeycastKind Kind, KeycastStyle Style)
{
    /// <summary>Key labels of a chord (<c>["Ctrl", "Shift", "P"]</c>) or the mouse label.</summary>
    public IReadOnlyList<string> Keys { get; init; } = [];

    /// <summary>Typed characters with their times (the string grows as they are typed).</summary>
    public IReadOnlyList<(double T, string Text)> Typed { get; init; } = [];

    public bool Secret { get; init; }

    /// <summary>Mouse button for mouse entries (<c>left</c>, <c>right</c>, <c>middle</c>).</summary>
    public string? Button { get; init; }

    /// <summary>When the next entry replaced this one (crossfade), or null.</summary>
    public double? ReplacedAt { get; init; }

    public string TextAt(double t)
    {
        if (Kind != KeycastKind.Typed) return string.Join(" + ", Keys);
        if (Secret) return "•••";
        var sb = new System.Text.StringBuilder();
        foreach (var (time, text) in Typed)
        {
            if (time <= t + 1e-9) sb.Append(text);
        }
        return sb.ToString();
    }
}

/// <summary>
/// Keycast entries over the take (spec 03 §6): keys of one chord shown together; typed text shown as a growing string,
/// cleared 1.2 s after the last key; secrets as •••; mouse actions with <c>show-mouse on</c>. A new entry replaces the
/// previous one with a crossfade. Entries only appear while keycast is on.
/// </summary>
public sealed class KeycastTrack
{
    public const double Linger = 1.2;
    public const double Fade = 0.16;

    readonly List<KeycastEntry> entries = [];

    public KeycastTrack(TakeIndex index, TakeDirectives directives, KeycastSettings preset, bool? scriptSetting = null)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(directives);
        ArgumentNullException.ThrowIfNull(preset);
        var defaults = (Enabled: scriptSetting ?? preset.Enabled, Style: new KeycastStyle(preset.Style, preset.Position, preset.ShowMouse, preset.KeyLabels));
        var switches = directives.Keycasts.OrderBy(k => k.T).ToList();

        (bool On, KeycastStyle Style) At(double t)
        {
            var (on, style) = defaults;
            foreach (var k in switches)
            {
                if (k.T > t + 1e-9) break;
                on = k.Enabled;
                style = new KeycastStyle(k.Style ?? style.Style, k.Position ?? style.Position, k.ShowMouse ?? style.ShowMouse, k.KeyLabels ?? style.KeyLabels);
            }
            return (on, style);
        }

        var raw = new List<KeycastEntry>();

        // Chords: every key.down of one chord press (same step and chord, within 50 ms) is one entry.
        foreach (var group in index.KeyDowns.Where(k => k.Chord is not null)
                     .GroupBy(k => (k.Step, k.Chord, Bucket: Math.Round(k.T * 20))))
        {
            var first = group.First();
            var lastUp = index.KeyUps.Where(u => u.Step == first.Step && u.Chord == first.Chord && u.T >= first.T).Select(u => u.T).DefaultIfEmpty(first.T).Max();
            var (on, style) = At(first.T);
            if (!on) continue;
            var keys = first.Chord!.Split('+', StringSplitOptions.RemoveEmptyEntries).Select(k => Label(k, style.KeyLabels)).ToList();
            raw.Add(new KeycastEntry(first.T, Math.Min(lastUp, first.T + 2) + Linger, KeycastKind.Chord, style) { Keys = keys });
        }

        // Typed text: consecutive characters (no chord) form one growing string.
        KeycastEntry? typing = null;
        foreach (var k in index.KeyDowns.Where(k => k.Chord is null))
        {
            var text = k.Display switch { "space" => " ", "enter" => "↵", "tab" => "⇥", _ => k.Display.Length == 1 || k.Key.Length == 1 ? k.Display : $" {k.Display} " };
            var secret = k.Key == "•" || k.Display == "•";
            if (typing is not null && k.T - typing.Typed[^1].T <= Linger && typing.Secret == secret)
            {
                typing = typing with { Typed = [.. typing.Typed, (k.T, text)], End = k.T + Linger };
                raw[^1] = typing;
                continue;
            }
            var (on, style) = At(k.T);
            if (!on)
            {
                typing = null;
                continue;
            }
            typing = new KeycastEntry(k.T, k.T + Linger, KeycastKind.Typed, style) { Typed = [(k.T, text)], Secret = secret };
            raw.Add(typing);
        }

        // Mouse cast.
        for (var i = 0; i < index.Downs.Count; i++)
        {
            var d = index.Downs[i];
            var (on, style) = At(d.T);
            if (!on || !style.ShowMouse) continue;
            var up = index.Ups.FirstOrDefault(u => u.T >= d.T && u.Button == d.Button);
            var dragged = up is not null && Math.Abs(up.X - d.X) + Math.Abs(up.Y - d.Y) > 12;
            var isDouble = i > 0 && d.T - index.Downs[i - 1].T <= 0.45 && index.Downs[i - 1].Button == d.Button;
            var label = dragged ? "Drag" : isDouble ? "Double-click" : d.Button switch { "right" => "Right-click", "middle" => "Middle-click", _ => "Click" };
            if (isDouble && raw.Count > 0 && raw[^1].Kind == KeycastKind.Mouse) raw.RemoveAt(raw.Count - 1);
            raw.Add(new KeycastEntry(d.T, (up?.T ?? d.T) + 0.8, KeycastKind.Mouse, style) { Keys = [label], Button = d.Button });
        }

        raw.Sort((a, b) => a.Start.CompareTo(b.Start));
        for (var i = 0; i < raw.Count; i++)
        {
            var e = raw[i];
            if (i + 1 < raw.Count && raw[i + 1].Start < e.End) e = e with { ReplacedAt = raw[i + 1].Start, End = raw[i + 1].Start + Fade };
            entries.Add(e);
        }
    }

    public IReadOnlyList<KeycastEntry> Entries => entries;

    /// <summary>Entries visible at <paramref name="t"/> with their opacity (0–1) and rise progress (0–1).</summary>
    public IEnumerable<(KeycastEntry Entry, double Opacity, double Rise)> VisibleAt(double t)
    {
        var i = TakeIndex.LastAtOrBefore(entries, e => e.Start, t);
        for (var j = Math.Max(0, i - 1); j <= i; j++)
        {
            if (j < 0) continue;
            var e = entries[j];
            if (t < e.Start || t > e.End) continue;
            var enter = Math.Clamp((t - e.Start) / Fade, 0, 1);
            var exitStart = e.ReplacedAt ?? e.End - Fade;
            var exit = Math.Clamp(1 - (t - exitStart) / Fade, 0, 1);
            var opacity = Math.Min(Ease(enter), Ease(exit));
            if (opacity > 0.004) yield return (e, opacity, Ease(enter));
        }

        static double Ease(double u) => 1 - Math.Pow(1 - u, 3);
    }

    static string Label(string key, string labels)
    {
        var k = key.Trim().ToLowerInvariant();
        if (labels == "symbols")
        {
            var sym = k switch
            {
                "ctrl" => "⌃",
                "shift" => "⇧",
                "alt" => "⌥",
                "win" => "⊞",
                "enter" => "↵",
                "tab" => "⇥",
                "backspace" => "⌫",
                "escape" or "esc" => "⎋",
                "up" => "↑",
                "down" => "↓",
                "left" => "←",
                "right" => "→",
                _ => null,
            };
            if (sym is not null) return sym;
        }
        return k switch
        {
            "ctrl" => "Ctrl",
            "shift" => "Shift",
            "alt" => "Alt",
            "win" => "Win",
            "escape" or "esc" => "Esc",
            "enter" => "Enter",
            "backspace" => "Backspace",
            "delete" => "Del",
            "pageup" => "PgUp",
            "pagedown" => "PgDn",
            "space" => "Space",
            "up" => "↑",
            "down" => "↓",
            "left" => "←",
            "right" => "→",
            _ when k.Length == 1 => k.ToUpperInvariant(),
            _ => char.ToUpperInvariant(k[0]) + k[1..],
        };
    }
}
