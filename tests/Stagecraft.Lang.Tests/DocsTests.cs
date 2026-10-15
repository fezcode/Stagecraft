using System.Text.Json;
using Stagecraft.Lang.Docs;
using Stagecraft.Lang.Registry;
using Xunit;

public class DocsTests
{
    [Fact]
    public void Language_reference_is_up_to_date()
    {
        var path = Path.Combine(RepoPaths.Root, "docs", "language-reference.md");
        var expected = LanguageReferenceWriter.Write(StatementRegistry.Default).ReplaceLineEndings("\n");
        if (Environment.GetEnvironmentVariable("STAGECRAFT_UPDATE_DOCS") == "1") File.WriteAllText(path, expected);
        Assert.True(File.Exists(path), "docs/language-reference.md is missing; run with STAGECRAFT_UPDATE_DOCS=1");
        Assert.Equal(expected, File.ReadAllText(path).ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Reference_documents_every_verb_and_code()
    {
        var text = LanguageReferenceWriter.Write(StatementRegistry.Default);
        Assert.All(StatementRegistry.Default.Verbs, v => Assert.Contains($"`{v.FullName}", text));
        Assert.All(Stagecraft.Lang.Diagnostics.DiagnosticCodes.All, c => Assert.Contains(c.Code, text));
        Assert.All(NameSets.All, s => Assert.Contains(s.What, text));
    }

    [Fact]
    public void Grammar_is_valid_json_and_lists_every_verb()
    {
        var path = Path.Combine(RepoPaths.Root, "syntaxes", "stage.tmLanguage.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal("source.stage", doc.RootElement.GetProperty("scopeName").GetString());
        var verbs = doc.RootElement.GetProperty("repository").GetProperty("verbs").GetProperty("match").GetString()!;
        foreach (var name in StatementRegistry.Default.Verbs.Select(v => v.Name).Distinct())
        {
            Assert.Contains(System.Text.RegularExpressions.Regex.Escape(name), verbs);
        }
    }
}
