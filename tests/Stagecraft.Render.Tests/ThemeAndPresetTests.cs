using Stagecraft.Render.Themes;
using Xunit;

public class ThemeAndPresetTests
{
    [Theory]
    [InlineData("midnight")]
    [InlineData("daylight")]
    [InlineData("mono")]
    [InlineData("sakura")]
    [InlineData("phosphor")]
    public void BuiltIn_themes_resolve_and_parse_colors(string name)
    {
        var theme = RenderTheme.Resolve(name);
        Assert.Equal(name, theme.Name);
        var accent = RenderTheme.ParseColor(theme.Accent);
        Assert.Equal(255, accent.Alpha);
    }

    [Theory]
    [InlineData("screen-studio")]
    [InlineData("minimal")]
    [InlineData("presentation")]
    [InlineData("docs-gif")]
    [InlineData("cinematic")]
    public void BuiltIn_presets_resolve_with_valid_themes(string name)
    {
        var preset = RenderPreset.Resolve(name);
        Assert.Equal(name, preset.Name);
        var theme = RenderTheme.Resolve(preset.Theme);
        Assert.NotNull(theme);
    }
}
