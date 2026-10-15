using Stagecraft.Cli;
using Xunit;

public class PlanCommandTests
{
    [Fact]
    public void Prints_a_timed_tree()
    {
        var fs = new MemoryScriptFiles { Files = { [Path.GetFullPath("demo.stage")] =
            "title \"Demo\"\ntarget \"a\" { attach }\nscene \"Intro\" {\n  wait 1s\n  move to (1, 1) 0.5s\n}\n" } };
        var (code, stdout, _) = CheckCommandTests.Run(fs, "plan", "demo.stage");
        Assert.Equal(0, code);
        Assert.Contains("Demo", stdout);
        Assert.Contains("scene \"Intro\"", stdout);
        Assert.Contains("1.00–1.50s  s3  move to (1, 1) 0.5s", stdout);
        Assert.Contains("total: 1.5 s", stdout);
    }

    [Fact]
    public void Ranges_are_marked()
    {
        var fs = new MemoryScriptFiles { Files = { [Path.GetFullPath("demo.stage")] =
            "target \"a\" { attach }\nmove to (1, 1)\n" } };
        var (_, stdout, _) = CheckCommandTests.Run(fs, "plan", "demo.stage");
        Assert.Contains("~0.00–0.90s", stdout);
        Assert.Contains("total: 0.4–0.9 s", stdout); // 0.35–0.9 s, one decimal
    }

    [Fact]
    public void Errors_stop_the_plan()
    {
        var fs = new MemoryScriptFiles { Files = { [Path.GetFullPath("demo.stage")] = "wait 1\n" } };
        var (code, stdout, _) = CheckCommandTests.Run(fs, "plan", "demo.stage");
        Assert.Equal(1, code);
        Assert.Contains("STG0101", stdout);
    }

    [Fact]
    public void Example_plans_via_json()
    {
        var path = RepoPathsCli.Example("clockt-merge-and-drag.stage");
        var o = new StringWriter();
        var code = CliApp.Run(["plan", path, "--json"], o, new StringWriter(), new PhysicalScriptFiles());
        Assert.Equal(0, code);
        using var doc = System.Text.Json.JsonDocument.Parse(o.ToString());
        Assert.True(doc.RootElement.GetProperty("nodes").GetArrayLength() > 40);
        Assert.Equal("clockt — merge tabs, move panes", doc.RootElement.GetProperty("title").GetString());
    }
}
