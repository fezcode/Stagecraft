using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Text;

namespace Stagecraft.Lang.Syntax;

public static class StageParser
{
    /// <summary>Verb knowledge for chords and continuation lines; the language's statement registry.</summary>
    public static ISyntaxHints DefaultHints { get; set; } = Registry.StatementRegistry.Default;

    public static ParseResult Parse(string text, string path, ISyntaxHints? hints = null)
    {
        var source = new SourceText(path, text);
        var diagnostics = new DiagnosticBag(path);
        var tokens = new Lexer(source, diagnostics).Lex();
        var script = new Parser(source, tokens, diagnostics, hints ?? DefaultHints).ParseScript();
        return new ParseResult(script, diagnostics.Sorted());
    }
}
