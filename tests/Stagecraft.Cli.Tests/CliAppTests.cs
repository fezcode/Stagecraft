using Stagecraft.Cli;
using Xunit;

public class CliAppTests
{
    static (int code, string stdout, string stderr) Run(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = CliApp.Run(args, o, e, new MemoryScriptFiles());
        return (code, o.ToString(), e.ToString());
    }

    [Theory]
    [InlineData("-v")]
    [InlineData("--version")]
    public void Version_prints_name_and_version(string flag)
    {
        var (code, stdout, _) = Run(flag);
        Assert.Equal(0, code);
        // version.ps1 stamps the assembly version, so the test follows every bump instead of pinning one.
        var version = typeof(CliApp).Assembly.GetName().Version!.ToString(3);
        Assert.Matches(@"^\d+\.\d+\.\d+$", version);
        Assert.Equal($"stagecraft {version}", stdout.Trim());
    }

    [Theory]
    [InlineData("-h")]
    [InlineData("--help")]
    public void Help_lists_flags(string flag)
    {
        var (code, stdout, _) = Run(flag);
        Assert.Equal(0, code);
        Assert.Contains("--help", stdout);
        Assert.Contains("--version", stdout);
        foreach (var command in new[] { "check", "fmt", "plan" }) Assert.Contains("  " + command + " ", stdout);
    }

    [Theory]
    [InlineData("check")]
    [InlineData("fmt")]
    [InlineData("plan")]
    public void Command_help(string command)
    {
        var (code, stdout, _) = Run(command, "--help");
        Assert.Equal(0, code);
        Assert.Contains("Usage: stagecraft " + command, stdout);
    }

    [Fact]
    public void Missing_script_argument_and_unknown_option()
    {
        Assert.Contains("missing <script>", Run("check").stderr);
        Assert.Equal(1, Run("check", "a.stage", "--frob").code);
    }

    [Fact]
    public void No_arguments_prints_help_and_succeeds()
    {
        var (code, stdout, _) = Run();
        Assert.Equal(0, code);
        Assert.Contains("Usage: stagecraft", stdout);
    }

    [Fact]
    public void Unknown_command_is_a_script_error_with_hint()
    {
        var (code, _, stderr) = Run("frobnicate");
        Assert.Equal(1, code);
        Assert.Contains("unknown command 'frobnicate'", stderr);
        Assert.Contains("stagecraft --help", stderr);
    }
}
