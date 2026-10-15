using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Syntax;
using Xunit;

public class ParserStatementTests
{
    internal static ParseResult P(string text, ISyntaxHints? hints = null) => StageParser.Parse(text, "t.stage", hints);

    [Fact]
    public void Parses_verbs_terms_and_blocks()
    {
        var r = P("scene \"Intro\" {\n  move to tab:\"web\"\n  wait 1s\n}\n");
        Assert.False(r.HasErrors);
        var scene = Assert.Single(r.Script.Statements);
        Assert.Equal("scene", scene.Verb);
        Assert.IsType<StringTerm>(scene.Terms[0]);
        Assert.Equal(["move", "wait"], scene.Block!.Statements.Select(s => s.Verb));
    }

    [Fact]
    public void Semicolons_and_single_line_blocks()
    {
        var r = P("slide stats 3s { stat \"0\" label \"x\" ; stat \"3\" label \"y\" ; animate stats count-up }");
        Assert.False(r.HasErrors);
        Assert.Equal(["stat", "stat", "animate"], r.Script.Statements[0].Block!.Statements.Select(s => s.Verb));
    }

    [Fact]
    public void Pins_and_async()
    {
        var s = P("at take 12s caption \"x\" 2s async").Script.Statements[0];
        Assert.True(s.Pin!.FromTakeStart);
        Assert.Equal(12, ((UnitTerm)s.Pin.Time).Value);
        Assert.True(s.IsAsync);
        Assert.Equal(2, s.Terms.Count);
    }

    [Fact]
    public void Trivia_is_attached()
    {
        var r = P("# head\nwait 1s  # trailing\n\n# before b\nwait 2s\n# end\n");
        var (a, b) = (r.Script.Statements[0], r.Script.Statements[1]);
        Assert.Equal("# head", a.LeadingTrivia.Single().Text);
        Assert.Equal("# trailing", a.TrailingComment!.Text);
        Assert.Equal([TriviaKind.BlankLine, TriviaKind.Comment], b.LeadingTrivia.Select(t => t.Kind));
        Assert.Equal("# end", r.Script.TrailingTrivia.Single().Text);
    }

    [Fact]
    public void Comments_inside_blocks_before_close_brace_are_kept()
    {
        var r = P("together {\n  # first\n  wait 1s\n  # last\n}\n");
        var block = r.Script.Statements[0].Block!;
        Assert.Equal("# first", block.Statements[0].LeadingTrivia.Single().Text);
        Assert.Equal("# last", block.TrailingTrivia.Single().Text);
    }

    [Fact]
    public void Recovers_and_reports_several_errors()
    {
        var r = P("wait 1s\n) oops\nwait 2s\n} \nwait 3s\n");
        Assert.Equal(2, r.Diagnostics.Count(d => d.Code == DiagnosticCodes.UnexpectedToken));
        Assert.Equal(3, r.Script.Statements.Count);
    }

    [Fact]
    public void Missing_close_brace_is_reported_at_open_brace()
    {
        var r = P("scene \"a\" {\n  wait 1s\n");
        var d = Assert.Single(r.Diagnostics);
        Assert.Equal(DiagnosticCodes.MissingClose, d.Code);
        Assert.Equal(1, d.Span.Start.Line);
        Assert.False(r.Script.Statements[0].Block!.Closed);
    }

    [Fact]
    public void Var_reference_versus_block()
    {
        var r = P("move to {src}\nrepeat 2 { wait 1s }");
        Assert.IsType<VarTerm>(r.Script.Statements[0].Terms[1]);
        Assert.NotNull(r.Script.Statements[1].Block);
    }
}
