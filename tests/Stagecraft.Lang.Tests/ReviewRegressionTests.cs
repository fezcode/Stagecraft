using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Formatting;
using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Xunit;

/// <summary>Inputs found by the final review (fuzzing) that must never crash, hang or lose text.</summary>
public class ReviewRegressionTests
{
    public static TheoryData<string> Malformed => new()
    {
        "output",
        "output 5",
        "title 5\ncanvas fps\ntheme 3\nuse preset 4",
        "at 4s/char wait 1s",
        "click button:\"x\" #99999999999",
        "target \"a\" { attach }\nscene \"a\" {\n move to " + new string('(', 500) + "\n}",
        string.Concat(Enumerable.Repeat("together {\n", 1000)),
        "x [" + string.Concat(Enumerable.Repeat("[", 400)),
    };

    [Theory]
    [MemberData(nameof(Malformed))]
    public void Malformed_input_yields_diagnostics_not_exceptions(string text)
    {
        var ex = Record.Exception(() =>
        {
            var r = ExpanderTests.C(text);
            Assert.NotEmpty(r.Diagnostics);
            Planner.Build(r);
        });
        Assert.Null(ex);
    }

    [Fact]
    public void Diamond_imports_load_each_file_once()
    {
        var files = new Dictionary<string, string>
        {
            [Path.GetFullPath("b.stage")] = "import \"common.stage\"",
            [Path.GetFullPath("c.stage")] = "import \"common.stage\"",
            [Path.GetFullPath("common.stage")] = "define hello() { log \"hi\" }",
        };
        var r = ExpanderTests.C("import \"b.stage\"\nimport \"c.stage\"\nimport \"common.stage\"\nscene \"s\" { use hello() }", files);
        Assert.Empty(r.Diagnostics);
    }

    [Fact]
    public async Task Exponential_expansion_is_capped()
    {
        var defines = string.Concat(Enumerable.Range(0, 22).Select(i => $"define d{i}() {{\n  use d{i + 1}()\n  use d{i + 1}()\n}}\n"));
        var text = defines + "define d22() { log \"x\" }\nscene \"s\" { use d0() }";
        var task = Task.Run(() => ExpanderTests.C(text));
        Assert.Same(task, await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(20))));
        Assert.Contains((await task).Diagnostics, d => d.Code == DiagnosticCodes.RecursiveDefine && d.Message.Contains("too many", StringComparison.Ordinal));
    }

    [Fact]
    public void Condition_typo_gets_one_precise_diagnostic()
    {
        var d = ExpanderTests.C("target \"a\" { attach }\nwait until ui:\"x\" visibel").Diagnostics.Single();
        Assert.Contains("visible", d.Message);
        Assert.NotEqual(0, d.Span.Start.Line);
    }

    [Fact]
    public void Comments_inside_parentheses_make_fmt_refuse_instead_of_dropping_them()
    {
        var parsed = StageParser.Parse("scene \"a\" {\n  move to (1,  // c\n    2)\n}", "t.stage");
        Assert.False(parsed.HasErrors);
        var ex = Assert.Throws<InvalidOperationException>(() => StageFormatter.Format(parsed));
        Assert.Contains("// c", ex.Message);
    }

    [Fact]
    public void Physical_file_system_keeps_the_bom()
    {
        var path = Path.Combine(Path.GetTempPath(), $"stagecraft-bom-{Guid.NewGuid():N}.stage");
        try
        {
            File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, (byte)'w', (byte)'a', (byte)'i', (byte)'t', (byte)' ', (byte)'1', (byte)'s']);
            Assert.True(new SourceText(path, new PhysicalFileSystem().ReadAllText(path)).HasBom);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
