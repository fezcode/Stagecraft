using Stagecraft.Cli;
using Xunit;

public class CheckCommandTests
{
    internal static (int code, string stdout, string stderr) Run(MemoryScriptFiles fs, params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        return (CliApp.Run(args, o, e, fs), o.ToString(), e.ToString());
    }

    static MemoryScriptFiles Files(string text) => new() { Files = { [Path.GetFullPath("demo.stage")] = text } };

    [Fact]
    public void Clean_script_exits_zero()
    {
        var (code, stdout, _) = Run(Files("target \"a\" { attach }\nwait 1s\n"), "check", "demo.stage");
        Assert.Equal(0, code);
        Assert.Contains("ok", stdout);
    }

    [Fact]
    public void Errors_exit_one_with_position_code_and_fix()
    {
        var (code, stdout, _) = Run(Files("target \"a\" { attach }\ndrag to (1, 2) 0.9\n"), "check", "demo.stage");
        Assert.Equal(1, code);
        Assert.Contains("demo.stage:2:16  error STG0101", stdout);
        Assert.Contains("fix: replace `0.9` with `0.9s`", stdout);
        Assert.Contains("1 error", stdout);
    }

    [Fact]
    public void Warnings_alone_exit_zero()
    {
        var (code, stdout, _) = Run(Files("move to (1, 1)\n"), "check", "demo.stage");
        Assert.Equal(0, code);
        Assert.Contains("warning STG0503", stdout);
        Assert.Contains("1 warning", stdout);
    }

    [Fact]
    public void Json_output()
    {
        var (code, stdout, _) = Run(Files("cursor arrow-modrn\n"), "check", "demo.stage", "--json");
        Assert.Equal(1, code);
        using var doc = System.Text.Json.JsonDocument.Parse(stdout);
        Assert.Equal("STG0201", doc.RootElement.GetProperty("diagnostics")[0].GetProperty("code").GetString());
        Assert.Equal(1, doc.RootElement.GetProperty("errors").GetInt32());
    }

    [Fact]
    public void Missing_file()
    {
        var (code, _, stderr) = Run(new MemoryScriptFiles(), "check", "nope.stage");
        Assert.Equal(1, code);
        Assert.Contains("file not found", stderr);
    }
}
