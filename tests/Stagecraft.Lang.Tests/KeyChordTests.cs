using Stagecraft.Lang.Semantics;
using Xunit;

public class KeyChordTests
{
    [Theory]
    [InlineData("ctrl+shift+p", "ctrl+shift+p", "Ctrl+Shift+P")]
    [InlineData("Shift+Ctrl+P", "ctrl+shift+p", "Ctrl+Shift+P")]
    [InlineData("alt+f4", "alt+f4", "Alt+F4")]
    [InlineData("esc", "escape", "Escape")]
    [InlineData("ctrl+,", "ctrl+comma", "Ctrl+,")]
    [InlineData("win+d", "win+d", "Win+D")]
    [InlineData("pagedown", "pagedown", "PageDown")]
    [InlineData("shift", "shift", "Shift")]
    public void Parses_and_canonicalises(string text, string canonical, string display)
    {
        Assert.True(KeyChord.TryParse(text, out var c, out var err, out var forbidden), err);
        Assert.False(forbidden);
        Assert.Equal(canonical, c!.Canonical);
        Assert.Equal(display, c.Display);
    }

    [Theory]
    [InlineData("ctrl+alt+delete")]
    [InlineData("alt+ctrl+del")]
    public void Secure_attention_sequence_is_forbidden(string text)
    {
        Assert.False(KeyChord.TryParse(text, out _, out _, out var forbidden));
        Assert.True(forbidden);
    }

    [Theory]
    [InlineData("ctrl+foo")]
    [InlineData("ctrl+")]
    [InlineData("a+b")]
    public void Rejects_bad_chords(string text) => Assert.False(KeyChord.TryParse(text, out _, out _, out _));
}
