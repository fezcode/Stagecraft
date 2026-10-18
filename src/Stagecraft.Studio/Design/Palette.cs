using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Stagecraft.Studio.Design;

/// <summary>
/// One named colour per job in the interface ("Backstage": dark surfaces tinted toward the violet of the
/// Stagecraft mark, a pale spotlight accent, and a tally-light red that only ever means "recording").
/// </summary>
public sealed record Palette
{
    // Surfaces, darkest first.
    public string Stage { get; init; } = "#09080C";
    public string Window { get; init; } = "#0F0E13";
    public string Sidebar { get; init; } = "#131218";
    public string Field { get; init; } = "#17161D";
    public string Card { get; init; } = "#18171F";
    public string CardHover { get; init; } = "#1D1C25";
    public string Hover { get; init; } = "#1F1E28";
    public string Pressed { get; init; } = "#211F2B";
    public string Raised { get; init; } = "#23212D";
    public string ButtonHover { get; init; } = "#2C2A39";
    public string Active { get; init; } = "#262337";
    public string ActiveHover { get; init; } = "#2E2A42";
    public string ChromeHover { get; init; } = "#22202B";
    public string ChromePressed { get; init; } = "#2C2938";
    public string Selection { get; init; } = "#3A3358";
    public string CurrentLine { get; init; } = "#18171F";

    // Hairlines.
    public string Line { get; init; } = "#2A2834";
    public string LineStrong { get; init; } = "#403C52";
    public string LineButton { get; init; } = "#363345";
    public string LineButtonHover { get; init; } = "#4A4560";

    // Type.
    public string Text { get; init; } = "#E6E3EF";
    public string TextBright { get; init; } = "#F0EEF6";
    public string TextButton { get; init; } = "#D3CFE2";
    public string Muted { get; init; } = "#948FA6";
    public string Faint { get; init; } = "#77728A";

    // The spotlight accent and the ink that sits on it.
    public string Accent { get; init; } = "#C6B8FF";
    public string AccentHover { get; init; } = "#D7CDFF";
    public string AccentPressed { get; init; } = "#AE9EF0";
    public string AccentOn { get; init; } = "#1D1736";
    public string AccentSoft { get; init; } = "#8E83B8";

    // Meaning rather than mood.
    public string Tally { get; init; } = "#FF5C57";
    public string TallyHover { get; init; } = "#FF7A75";
    public string TallyOn { get; init; } = "#2A0B0A";
    public string Ok { get; init; } = "#8FD3A6";
    public string Warn { get; init; } = "#E9C36E";
    public string Error { get; init; } = "#F08B80";
    public string ErrorSurface { get; init; } = "#2E1C1E";
    public string WarnSurface { get; init; } = "#2B2418";
    public string CloseHover { get; init; } = "#C0392B";
    public string ClosePressed { get; init; } = "#9A2C21";

    // Script editor tokens.
    public string CodeKeyword { get; init; } = "#C6B8FF";
    public string CodeString { get; init; } = "#A9D8A2";
    public string CodeNumber { get; init; } = "#E9C36E";
    public string CodeComment { get; init; } = "#6E6982";
    public string CodeSelector { get; init; } = "#8EC6F0";
    public string CodeMarker { get; init; } = "#F0A6C8";
    public string CodeText { get; init; } = "#D9D5E6";
}

public static class Tokens
{
    public static Palette Current { get; private set; } = new();

    /// <summary>Publishes every palette entry as <c>Stagecraft.&lt;Name&gt;</c> brushes, which the styles bind to.</summary>
    public static void Apply(Application application, Palette? palette = null)
    {
        ArgumentNullException.ThrowIfNull(application);
        Current = palette ?? new Palette();
        foreach (var property in typeof(Palette).GetProperties())
        {
            if (property.GetValue(Current) is string hex)
            {
                application.Resources["Stagecraft." + property.Name] = new ImmutableSolidColorBrush(Color.Parse(hex));
            }
        }
        application.Resources["SystemAccentColor"] = Color.Parse(Current.Accent);
        application.Resources["SystemAccentColorLight1"] = Color.Parse(Current.AccentHover);
        application.Resources["SystemAccentColorDark1"] = Color.Parse(Current.AccentPressed);
    }

    public static IBrush Brush(Func<Palette, string> role)
    {
        ArgumentNullException.ThrowIfNull(role);
        return new ImmutableSolidColorBrush(Color.Parse(role(Current)));
    }

    public static Color ColorOf(Func<Palette, string> role)
    {
        ArgumentNullException.ThrowIfNull(role);
        return Avalonia.Media.Color.Parse(role(Current));
    }
}
