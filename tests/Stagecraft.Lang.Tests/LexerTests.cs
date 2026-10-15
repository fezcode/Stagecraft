using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Xunit;

public class LexerTests
{
    internal static (List<Token> tokens, DiagnosticBag diags) Lex(string text)
    {
        var d = new DiagnosticBag("t.stage");
        var toks = new Lexer(new SourceText("t.stage", text), d).Lex().ToList();
        return (toks, d);
    }

    static TokenKind[] Kinds(string text) => Lex(text).tokens.Select(t => t.Kind).ToArray();

    [Theory]
    [InlineData("600ms", TokenKind.Duration, 600, "ms")]
    [InlineData("0.6s", TokenKind.Duration, 0.6, "s")]
    [InlineData("1.5m", TokenKind.Duration, 1.5, "m")]
    [InlineData("12f", TokenKind.Duration, 12, "f")]
    [InlineData("1.4x", TokenKind.Scale, 1.4, "x")]
    [InlineData("50%", TokenKind.Percent, 50, "%")]
    [InlineData("15deg", TokenKind.Angle, 15, "deg")]
    [InlineData("12dp", TokenKind.Dimension, 12, "dp")]
    [InlineData("120px", TokenKind.Dimension, 120, "px")]
    [InlineData("1_000", TokenKind.Number, 1000, "")]
    [InlineData(".5", TokenKind.Number, 0.5, "")]
    public void Lexes_numbers_with_units(string text, TokenKind kind, double value, string unit)
    {
        var (toks, d) = Lex(text);
        Assert.Empty(d);
        Assert.Equal(kind, toks[0].Kind);
        Assert.Equal(value, toks[0].Number, 6);
        Assert.Equal(unit, toks[0].Unit);
    }

    [Fact]
    public void Lexes_sizes()
    {
        var t = Lex("1600x960").tokens[0];
        Assert.Equal(TokenKind.Size, t.Kind);
        Assert.Equal((1600, 960), (t.Width, t.Height));
    }

    [Fact]
    public void Unknown_unit_is_reported()
    {
        var (toks, d) = Lex("0.6sec");
        Assert.Equal(TokenKind.Bad, toks[0].Kind);
        Assert.Equal(DiagnosticCodes.UnknownUnit, d.Single().Code);
    }

    [Fact]
    public void Identifiers_allow_inner_hyphens()
    {
        var (toks, _) = Lex("arrow-modern pause-after a -");
        Assert.Equal(["arrow-modern", "pause-after", "a", "-"], toks.Where(t => t.Kind != TokenKind.EndOfFile).Select(t => t.Text));
    }

    [Fact]
    public void Hash_comment_versus_colour_and_index()
    {
        var (toks, _) = Lex("x #7c5cff #2 # a comment\n#also comment? no: this is Hash");
        Assert.Equal(TokenKind.Hash, toks[1].Kind);
        Assert.Equal("#7c5cff", toks[1].Text);
        Assert.Equal(TokenKind.Hash, toks[2].Kind);
        Assert.Equal(TokenKind.Comment, toks[3].Kind);
        Assert.Equal("# a comment", toks[3].Text);
        Assert.Equal(TokenKind.Hash, toks[5].Kind); // "#also" directly followed by a letter
    }

    [Fact]
    public void Line_and_block_comments()
    {
        Assert.Equal(
            [TokenKind.Identifier, TokenKind.Comment, TokenKind.Newline, TokenKind.Comment, TokenKind.Identifier, TokenKind.EndOfFile],
            Kinds("a // x\n/* multi\nline */b"));
    }

    [Fact]
    public void Unterminated_block_comment_is_reported()
    {
        var (_, d) = Lex("a /* never closed");
        Assert.Equal(DiagnosticCodes.UnterminatedComment, d.Single().Code);
    }

    [Fact]
    public void Newlines_inside_parens_and_brackets_are_suppressed()
    {
        Assert.Equal(
            [TokenKind.LParen, TokenKind.Number, TokenKind.Comma, TokenKind.Number, TokenKind.RParen, TokenKind.Newline, TokenKind.EndOfFile],
            Kinds("(1,\n 2)\n"));
    }

    [Fact]
    public void Backslash_continues_a_line()
    {
        Assert.Equal([TokenKind.Identifier, TokenKind.Identifier, TokenKind.EndOfFile], Kinds("a \\\n  b"));
    }

    [Fact]
    public void Punctuation_and_leading_space()
    {
        var (toks, _) = Lex("ctrl+shift+p a>>b tab:\"x\".middle");
        Assert.Equal(TokenKind.Plus, toks[1].Kind);
        Assert.False(toks[1].LeadingSpace);
        Assert.True(toks[5].LeadingSpace);
        Assert.Equal(TokenKind.GreaterGreater, toks[6].Kind);
        Assert.Equal(TokenKind.Colon, toks[9].Kind);
        Assert.Equal(TokenKind.Dot, toks[11].Kind);
    }

    [Fact]
    public void Crlf_positions_are_correct()
    {
        var (toks, _) = Lex("a\r\nb");
        Assert.Equal(TokenKind.Newline, toks[1].Kind);
        Assert.Equal((2, 1), (toks[2].Span.Start.Line, toks[2].Span.Start.Column));
    }

    [Fact]
    public void Control_character_is_bad()
    {
        var (toks, d) = Lex("a \u0001 b");
        Assert.Contains(toks, t => t.Kind == TokenKind.Bad);
        Assert.Equal(DiagnosticCodes.UnexpectedCharacter, d.Single().Code);
    }

    [Fact]
    public void Duration_slash_char_rate()
    {
        Assert.Equal([TokenKind.Duration, TokenKind.Slash, TokenKind.Identifier, TokenKind.EndOfFile], Kinds("60ms/char"));
    }
}
