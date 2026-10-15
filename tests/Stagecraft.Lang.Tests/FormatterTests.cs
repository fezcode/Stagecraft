using Stagecraft.Lang.Formatting;
using Stagecraft.Lang.Syntax;
using Xunit;

public class FormatterTests
{
    static string F(string text) => StageFormatter.Format(StageParser.Parse(text, "t.stage"));

    [Fact]
    public void Normalises_indentation_spacing_and_separators()
    {
        var input = "scene   \"a\"{\n      move to   tab:\"web\"  ;  wait 1s\n   together {  drag to (1,2) ; caption \"x\" }\n}";
        var expected = "scene \"a\" {\n  move to tab:\"web\"\n  wait 1s\n  together {\n    drag to (1, 2)\n    caption \"x\"\n  }\n}\n";
        Assert.Equal(expected, F(input));
    }

    [Fact]
    public void Keeps_comments_and_collapses_blank_lines()
    {
        var input = "\n\n# top\nwait 1s   # why\n\n\n\n# section\nscene \"a\" {\n\n  # first\n  wait 1s\n  # last\n\n}\n# eof";
        var expected = "# top\nwait 1s  # why\n\n# section\nscene \"a\" {\n  # first\n  wait 1s\n  # last\n}\n# eof\n";
        Assert.Equal(expected, F(input));
    }

    [Fact]
    public void Preserves_crlf()
    {
        Assert.Equal("wait 1s\r\nwait 2s\r\n", F("wait 1s\r\nwait 2s"));
    }

    [Fact]
    public void Keeps_continuation_lines_and_pins()
    {
        var parsed = StageParser.Parse("at 4s caption \"x\" 2s\n  style lower-third async", "t.stage", new ContinuationHints());
        Assert.Equal("at 4s caption \"x\" 2s\n    style lower-third async\n", StageFormatter.Format(parsed));
    }

    sealed class ContinuationHints : ISyntaxHints
    {
        public bool IsChordVerb(string verb) => false;
        public bool IsOptionOf(string verb, string option) => option == "style";
    }

    [Fact]
    public void Prints_every_term_kind_canonically()
    {
        var input = "x ui:~\"^a\"  #2 ui[type=Button,name=\"b\"]>>ui:\"c\" tab:\"d\".at( 0.3,0.9 ) @m+(1,2) {v} [\"p\",\"q\"] [] #fff 60ms/char between( @a,@b ) -3 ctrl+k r\"C:\\x\"";
        var expected = "x ui:~\"^a\" #2 ui[type=Button, name=\"b\"] >> ui:\"c\" tab:\"d\".at(0.3, 0.9) @m + (1, 2) {v} [ \"p\", \"q\" ] [] #fff 60ms/char between(@a, @b) -3 ctrl+k r\"C:\\x\"\n";
        Assert.Equal(expected, F(input));
    }

    [Fact]
    public void Formatting_is_idempotent_on_the_example()
    {
        var text = File.ReadAllText(RepoPaths.Example("clockt-merge-and-drag.stage"));
        var once = F(text);
        Assert.Equal(once, F(once));
        Assert.Equal(StageParser.Parse(text, "x").Script.Statements.Count, StageParser.Parse(once, "x").Script.Statements.Count);
        foreach (var line in text.Split('\n').Where(l => l.TrimStart().StartsWith('#')))
            Assert.Contains(line.Trim(), once);   // no comment lost
    }

    [Fact]
    public void Refuses_to_format_a_script_with_errors()
    {
        Assert.Throws<InvalidOperationException>(() => F("scene \"a\" {"));
    }

    [Fact]
    public void Comment_after_open_brace_stays_on_that_line()
    {
        Assert.Equal("scene \"s\" hidden {  # why\n  wait 1s\n}\n", F("scene \"s\" hidden {   # why\n  wait 1s\n}"));
    }

    [Fact]
    public void Empty_block_and_empty_file()
    {
        Assert.Equal("together {}\n", F("together {\n}"));
        Assert.Equal("", F("\n\n"));
    }
}
