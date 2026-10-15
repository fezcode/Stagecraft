using Stagecraft.Lang.Registry;
using Xunit;

public class RegistryTests
{
    [Fact]
    public void Full_names_are_unique_per_context()
    {
        var dupes = StatementRegistry.Default.Verbs
            .SelectMany(v => new[] { Ctx.File, Ctx.Target, Ctx.Action, Ctx.Slide }.Where(c => v.Contexts.HasFlag(c)).Select(c => (v.FullName, c)))
            .GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.Empty(dupes);
    }

    [Fact]
    public void Hints_know_chords_and_options()
    {
        var r = StatementRegistry.Default;
        Assert.True(r.IsChordVerb("keys"));
        Assert.True(r.IsOptionOf("drag", "pause-after"));
        Assert.False(r.IsOptionOf("drag", "wait"));
    }

    [Fact]
    public void Every_verb_has_a_summary() =>
        Assert.All(StatementRegistry.Default.Verbs, v => Assert.False(string.IsNullOrWhiteSpace(v.Summary), v.FullName));

    [Fact]
    public void Parser_uses_the_registry_by_default()
    {
        var t = Stagecraft.Lang.Syntax.StageParser.Parse("keys ctrl+shift+p", "t.stage").Script.Statements[0].Terms;
        Assert.IsType<Stagecraft.Lang.Syntax.ChordTerm>(Assert.Single(t));
    }
}
