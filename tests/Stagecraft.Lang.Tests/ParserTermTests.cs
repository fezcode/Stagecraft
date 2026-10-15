using Stagecraft.Lang.Syntax;
using Xunit;

public class ParserTermTests
{
    sealed class Hints : ISyntaxHints
    {
        public bool IsChordVerb(string verb) => verb is "keys" or "hold-key";
        public bool IsOptionOf(string verb, string option) => (verb, option) is ("keys", "gap") or ("caption", "style") or ("hold-key", "for");
    }

    static IReadOnlyList<Term> Terms(string line)
    {
        var r = ParserStatementTests.P(line, new Hints());
        Assert.False(r.HasErrors, string.Join("\n", r.Diagnostics.Select(d => d.Format())));
        return r.Script.Statements[0].Terms;
    }

    [Fact]
    public void Selector_with_regex_index_and_anchor_with_args()
    {
        var t = Terms("click ui:~\"^Merge\" #2")[0];
        var sel = Assert.IsType<SelectorTerm>(t);
        Assert.True(sel.IsRegex);
        Assert.Equal(2, sel.Index);

        var a = Assert.IsType<AnchorTerm>(Terms("move to tab:\"api\".at(0.3, 0.9)")[1]);
        Assert.Equal("at", a.Name);
        Assert.Equal(2, a.Args!.Count);
    }

    [Fact]
    public void Attribute_selector_with_var_value()
    {
        var s = Assert.IsType<AttrSelectorTerm>(Terms("role tab = ui[type=ListItem, class=\"SidebarItem\", name={name}]")[2]);
        Assert.Equal(["type", "class", "name"], s.Attrs.Select(a => a.Name));
        Assert.IsType<VarTerm>(s.Attrs[2].Value);
    }

    [Fact]
    public void Chains_and_offsets()
    {
        var c = Assert.IsType<ChainTerm>(Terms("click ui:\"Workspaces\" > ui:\"api\"")[0]);
        Assert.False(c.DirectChild);
        var o = Assert.IsType<OffsetTerm>(Terms("marker @p = ui:\"New Terminal\".right + (-12, 0)")[2]);
        Assert.False(o.Negative);
        Assert.Equal(-12, ((NumberTerm)o.Delta.X).Value);
        Assert.IsType<AnchorTerm>(o.Target);
    }

    [Fact]
    public void Calls_lists_points_markers_colours_rates()
    {
        var t = Terms("x between(@a, @b) [ \"one\", \"two\" ] (50%, 12dp) #7c5cff 60ms/char");
        Assert.IsType<CallTerm>(t[0]);
        Assert.Equal(2, Assert.IsType<ListTerm>(t[1]).Items.Count);
        Assert.IsType<PointTerm>(t[2]);
        Assert.Equal("#7c5cff", Assert.IsType<ColorTerm>(t[3]).Hex);
        Assert.Equal("char", Assert.IsType<RateTerm>(t[4]).Per);
    }

    [Fact]
    public void Chords_glue_adjacent_tokens_until_an_option()
    {
        var t = Terms("keys ctrl+shift+p alt+f4 ctrl+, gap 200ms");
        Assert.Equal(["ctrl+shift+p", "alt+f4", "ctrl+,"], t.OfType<ChordTerm>().Select(c => c.Text));
        Assert.Equal("gap", Assert.IsType<WordTerm>(t[3]).Name);
    }

    [Fact]
    public void Continuation_line_with_known_option()
    {
        var r = ParserStatementTests.P("caption \"x\" 2s\n    style lower-third\nwait 1s", new Hints());
        Assert.Equal(2, r.Script.Statements.Count);
        var cap = r.Script.Statements[0];
        Assert.True(cap.Terms[2].BreakBefore);
        Assert.Equal("lower-third", ((WordTerm)cap.Terms[3]).Name);
    }

    [Fact]
    public void Indented_line_with_unknown_word_is_a_new_statement()
    {
        var r = ParserStatementTests.P("caption \"x\"\n    wait 1s", new Hints());
        Assert.Equal(2, r.Script.Statements.Count);
    }

    [Fact]
    public void Theme_token_anchor()
    {
        var a = Assert.IsType<AnchorTerm>(Terms("set theme.accent #7c5cff")[0]);
        Assert.Equal("accent", a.Name);
    }

    [Fact]
    public void Var_references_inside_calls_and_lists()
    {
        var call = Assert.IsType<CallTerm>(Terms("use merge(tab:\"web\", {api})")[0]);
        Assert.IsType<VarTerm>(call.Args[1]);
        Assert.IsType<VarTerm>(Assert.IsType<ListTerm>(Terms("x [ {a}, \"b\" ]")[0]).Items[0]);
    }

    [Fact]
    public void Glued_terms_are_marked()
    {
        var t = ParserStatementTests.P("keys ctrl+shift", NoSyntaxHints.Instance).Script.Statements[0].Terms;
        Assert.False(t[0].Glued);
        Assert.True(t[1].Glued);
        Assert.True(t[2].Glued);
    }
}
