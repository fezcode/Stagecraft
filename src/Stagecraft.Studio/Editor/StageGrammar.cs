using Avalonia.Platform;
using TextMateSharp.Internal.Grammars.Reader;
using TextMateSharp.Internal.Themes.Reader;
using TextMateSharp.Internal.Types;
using TextMateSharp.Registry;
using TextMateSharp.Themes;

namespace Stagecraft.Studio.Editor;

/// <summary>TextMate registry for the editor: the repository's <c>.stage</c> grammar and the Backstage colour theme.</summary>
internal sealed class StageGrammar : IRegistryOptions
{
    public const string Scope = "source.stage";

    static readonly Lazy<IRawGrammar> Grammar = new(() => GrammarReader.ReadGrammarSync(Open("Grammar/stage.tmLanguage.json")));
    static readonly Lazy<IRawTheme> Colours = new(() => ThemeReader.ReadThemeSync(Open("Grammar/backstage-theme.json")));

    public IRawTheme GetTheme(string scopeName) => Colours.Value;

    public IRawGrammar GetGrammar(string scopeName) => scopeName == Scope ? Grammar.Value : null!;

    public ICollection<string> GetInjections(string scopeName) => [];

    public IRawTheme GetDefaultTheme() => Colours.Value;

    static StreamReader Open(string asset) =>
        new(AssetLoader.Open(new Uri("avares://Stagecraft.Studio/Assets/" + asset)));
}
