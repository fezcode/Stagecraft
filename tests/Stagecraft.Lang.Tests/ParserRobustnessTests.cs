using Stagecraft.Lang.Syntax;
using Xunit;

public class ParserRobustnessTests
{
    [Fact]
    public void Example_script_parses_without_syntax_errors()
    {
        var text = File.ReadAllText(RepoPaths.Example("clockt-merge-and-drag.stage"));
        var r = StageParser.Parse(text, "clockt-merge-and-drag.stage");
        Assert.True(r.Diagnostics.Count == 0, string.Join("\n", r.Diagnostics.Select(d => d.Format())));
    }

    [Fact]
    public void Every_prefix_of_the_example_parses_without_throwing()
    {
        var text = File.ReadAllText(RepoPaths.Example("clockt-merge-and-drag.stage"));
        for (var i = 0; i <= text.Length; i += 7)
        {
            var ex = Record.Exception(() => StageParser.Parse(text[..i], "p.stage"));
            Assert.True(ex is null, $"prefix {i}: {ex}");
        }
    }

    [Theory]
    [InlineData("scene \"a\" {")]
    [InlineData("caption \"unterminated")]
    [InlineData("/* never")]
    [InlineData("move to (1,")]
    [InlineData("role x = ui[name=")]
    [InlineData("}}}}")]
    [InlineData("at")]
    public void Truncated_input_yields_diagnostics(string text)
    {
        var r = StageParser.Parse(text, "t.stage");
        Assert.NotEmpty(r.Diagnostics);
    }
}
