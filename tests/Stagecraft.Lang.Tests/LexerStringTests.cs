using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Syntax;
using Xunit;

public class LexerStringTests
{
    static (Token token, DiagnosticBag d) One(string text)
    {
        var (toks, d) = LexerTests.Lex(text);
        return (toks[0], d);
    }

    [Fact]
    public void Escapes()
    {
        var (t, d) = One("\"a\\\"b\\\\c\\nd\\te\\u{1F600}\"");
        Assert.Empty(d);
        Assert.Equal("a\"b\\c\nd\te😀", t.StringValue!.ConstantText);
    }

    [Fact]
    public void Invalid_escape_is_reported_and_kept()
    {
        var (t, d) = One("\"a\\qb\"");
        Assert.Equal(DiagnosticCodes.InvalidEscape, d.Single().Code);
        Assert.Equal("aqb", t.StringValue!.ConstantText);
    }

    [Fact]
    public void Interpolation_and_literal_braces()
    {
        var (t, _) = One("\"{take}/home {{x}} {run-id} { not\"");
        var parts = t.StringValue!.Parts;
        Assert.Equal(new InterpolationPart("take", parts.OfType<InterpolationPart>().First().Span), parts[0]);
        Assert.Equal(["take", "run-id"], t.StringValue.Interpolations.Select(i => i.Name));
        Assert.Equal("{take}/home {x} {run-id} { not", t.StringValue.Display);
    }

    [Fact]
    public void Raw_string_keeps_backslashes_and_braces()
    {
        var (t, d) = One("r\"D:\\Apps\\{x}\"");
        Assert.Empty(d);
        Assert.Equal(StringStyle.Raw, t.StringValue!.Style);
        Assert.Equal("D:\\Apps\\{x}", t.StringValue.ConstantText);
    }

    [Fact]
    public void Triple_quoted_dedents()
    {
        var (t, d) = One("\"\"\"\n    line one\n      two {x}\n    \"\"\"");
        Assert.Empty(d);
        Assert.Equal("line one\n  two {x}", t.StringValue!.Display);
        Assert.Equal(StringStyle.Triple, t.StringValue.Style);
    }

    [Fact]
    public void Unterminated_string_stops_at_line_end()
    {
        var (toks, d) = LexerTests.Lex("\"abc\nnext");
        Assert.Equal(DiagnosticCodes.UnterminatedString, d.Single().Code);
        Assert.Equal(TokenKind.Newline, toks[1].Kind);
        Assert.Equal("next", toks[2].Text);
    }

    [Fact]
    public void Non_ascii_text_and_columns()
    {
        var (toks, d) = LexerTests.Lex("title \"clockt — merge 😀 •\" x");
        Assert.Empty(d);
        Assert.Equal("clockt — merge 😀 •", toks[1].StringValue!.ConstantText);
        // columns count UTF-16 code units
        Assert.Equal(1 + 6 + toks[1].Text.Length + 1, toks[2].Span.Start.Column);
    }

    [Fact]
    public void Render_resolves_known_names_only()
    {
        var (t, _) = One("\"{take}/{other}\"");
        Assert.Equal("C:/t/{other}", t.StringValue!.Render(n => n == "take" ? "C:/t" : null));
    }

    [Fact]
    public void Substitute_splices_parts_and_merges_text()
    {
        var (t, _) = One("\"a {x} b\"");
        var result = t.StringValue!.Substitute(n => n == "x" ? StringLiteral.Constant("X") : null);
        Assert.True(result.IsConstant);
        Assert.Equal("a X b", result.ConstantText);
        Assert.Single(result.Parts);
    }
}
