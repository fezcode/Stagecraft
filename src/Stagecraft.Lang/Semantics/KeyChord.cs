using System.Globalization;

namespace Stagecraft.Lang.Semantics;

/// <summary>A key chord such as <c>ctrl+shift+p</c>: modifiers in canonical order plus one key.</summary>
public sealed record KeyChord
{
    static readonly string[] ModifierOrder = ["ctrl", "shift", "alt", "win"];

    KeyChord(IReadOnlyList<string> modifiers, string key)
    {
        Modifiers = modifiers;
        Key = key;
        Canonical = string.Join('+', modifiers.Append(key));
        Display = string.Join('+', modifiers.Append(key).Select(KeyNames.Display));
    }

    public IReadOnlyList<string> Modifiers { get; }
    public string Key { get; }

    /// <summary><c>ctrl+shift+p</c></summary>
    public string Canonical { get; }

    /// <summary><c>Ctrl+Shift+P</c></summary>
    public string Display { get; }

    public bool Equals(KeyChord? other) => other is not null && Canonical == other.Canonical;

    public override int GetHashCode() => Canonical.GetHashCode(StringComparison.Ordinal);

    public override string ToString() => Canonical;

    /// <summary>
    /// Parses a chord. On failure <paramref name="error"/> says why; <paramref name="forbidden"/> is true for the
    /// secure attention sequence (Ctrl+Alt+Delete), which Windows never lets a program inject.
    /// </summary>
    public static bool TryParse(string text, out KeyChord? chord, out string? error, out bool forbidden)
    {
        ArgumentNullException.ThrowIfNull(text);
        chord = null;
        error = null;
        forbidden = false;
        var modifiers = new HashSet<string>();
        var keys = new List<string>();
        foreach (var raw in text.Split('+'))
        {
            if (raw.Length == 0)
            {
                error = $"`{text}` has an empty key; write `plus` for the + key";
                return false;
            }
            var name = KeyNames.Canonicalize(raw);
            if (name is null)
            {
                error = $"Unknown key `{raw}` in `{text}`";
                return false;
            }
            if (KeyNames.IsModifier(name)) modifiers.Add(name);
            else keys.Add(name);
        }
        if (keys.Count > 1)
        {
            error = $"`{text}` presses {keys.Count} keys; a chord has modifiers and one key (use `keys a b` for a sequence)";
            return false;
        }
        string key;
        if (keys.Count == 1)
        {
            key = keys[0];
        }
        else if (modifiers.Count == 1)
        {
            key = modifiers.First();
            modifiers.Clear();
        }
        else
        {
            error = $"`{text}` has only modifiers; add a key";
            return false;
        }
        if (modifiers.Contains("ctrl") && modifiers.Contains("alt") && key == "delete")
        {
            forbidden = true;
            error = $"`{text}` cannot be injected: Windows reserves Ctrl+Alt+Delete";
            return false;
        }
        chord = new KeyChord([.. ModifierOrder.Where(modifiers.Contains)], key);
        return true;
    }
}

/// <summary>Key names accepted in chords (spec 01 §7.4).</summary>
public static class KeyNames
{
    static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["esc"] = "escape", ["del"] = "delete", ["control"] = "ctrl", ["windows"] = "win", ["return"] = "enter",
        [","] = "comma", ["."] = "period", ["/"] = "slash", ["-"] = "minus", ["="] = "equals", [";"] = "semicolon",
        ["'"] = "quote", ["`"] = "backquote", ["["] = "lbracket", ["]"] = "rbracket", ["\\"] = "backslash",
    };

    static readonly Dictionary<string, string> Displays = new(StringComparer.Ordinal)
    {
        ["ctrl"] = "Ctrl", ["shift"] = "Shift", ["alt"] = "Alt", ["win"] = "Win",
        ["enter"] = "Enter", ["tab"] = "Tab", ["space"] = "Space", ["backspace"] = "Backspace", ["delete"] = "Delete",
        ["escape"] = "Escape", ["insert"] = "Insert", ["home"] = "Home", ["end"] = "End", ["pageup"] = "PageUp",
        ["pagedown"] = "PageDown", ["up"] = "Up", ["down"] = "Down", ["left"] = "Left", ["right"] = "Right",
        ["capslock"] = "CapsLock", ["printscreen"] = "PrintScreen", ["pause"] = "Pause", ["menu"] = "Menu",
        ["comma"] = ",", ["period"] = ".", ["slash"] = "/", ["minus"] = "-", ["plus"] = "+", ["equals"] = "=",
        ["semicolon"] = ";", ["quote"] = "'", ["backquote"] = "`", ["lbracket"] = "[", ["rbracket"] = "]", ["backslash"] = "\\",
        ["volumeup"] = "VolumeUp", ["volumedown"] = "VolumeDown", ["volumemute"] = "VolumeMute", ["medianext"] = "MediaNext",
        ["mediaprev"] = "MediaPrev", ["mediastop"] = "MediaStop", ["mediaplay"] = "MediaPlay",
    };

    static readonly HashSet<string> Names = BuildNames();

    public static IReadOnlySet<string> All => Names;

    public static bool IsModifier(string name) => name is "ctrl" or "shift" or "alt" or "win";

    /// <summary>The canonical lower-case name, or null for an unknown key.</summary>
    public static string? Canonicalize(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (Aliases.TryGetValue(name, out var alias)) return alias;
        var lower = name.ToLowerInvariant();
        return Names.Contains(lower) ? lower : null;
    }

    public static string Display(string canonical)
    {
        ArgumentNullException.ThrowIfNull(canonical);
        if (Displays.TryGetValue(canonical, out var d)) return d;
        return canonical.ToUpperInvariant(); // letters, digits, F-keys
    }

    static HashSet<string> BuildNames()
    {
        var names = new HashSet<string>(Displays.Keys, StringComparer.Ordinal);
        for (var c = 'a'; c <= 'z'; c++) names.Add(c.ToString());
        for (var c = '0'; c <= '9'; c++) names.Add(c.ToString());
        for (var i = 1; i <= 24; i++) names.Add("f" + i.ToString(CultureInfo.InvariantCulture));
        return names;
    }
}
