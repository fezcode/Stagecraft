using Stagecraft.Cli;
using Xunit;

public class RobustnessTests
{
    sealed class ReadOnlyFiles : IScriptFiles
    {
        public bool FileExists(string path) => true;
        public string ReadAllText(string path) => "wait   1s";
        public void WriteAllText(string path, string text, bool bom) => throw new UnauthorizedAccessException("Access to the path is denied.");
    }

    sealed class BrokenFiles : IScriptFiles
    {
        public bool FileExists(string path) => true;
        public string ReadAllText(string path) => throw new InvalidOperationException("boom");
        public void WriteAllText(string path, string text, bool bom) { }
    }

    static (int code, string stderr) Run(IScriptFiles fs, params string[] args)
    {
        var e = new StringWriter();
        return (CliApp.Run(args, new StringWriter(), e, fs), e.ToString());
    }

    [Fact]
    public void Io_errors_exit_four_with_a_message()
    {
        var (code, stderr) = Run(new ReadOnlyFiles(), "fmt", "demo.stage");
        Assert.Equal(4, code);
        Assert.Contains("Access to the path is denied", stderr);
        Assert.DoesNotContain("   at ", stderr);
    }

    [Fact]
    public void Internal_errors_exit_two_without_a_stack_trace()
    {
        var (code, stderr) = Run(new BrokenFiles(), "check", "demo.stage");
        Assert.Equal(2, code);
        Assert.Contains("internal error", stderr);
        Assert.DoesNotContain("   at ", stderr);
    }

    [Fact]
    public void Fmt_on_a_real_file_keeps_the_bom()
    {
        var path = Path.Combine(Path.GetTempPath(), $"stagecraft-fmt-{Guid.NewGuid():N}.stage");
        try
        {
            File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. "wait   1s"u8.ToArray()]);
            Assert.Equal(0, Run(new PhysicalScriptFiles(), "fmt", path).code);
            var bytes = File.ReadAllBytes(path);
            Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
            Assert.Equal("wait 1s\n", System.Text.Encoding.UTF8.GetString(bytes[3..]));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Fmt_refuses_when_it_would_drop_a_comment()
    {
        var fs = new MemoryScriptFiles { Files = { [Path.GetFullPath("demo.stage")] = "move to (1,  // c\n  2)\n" } };
        var (code, stderr) = Run(fs, "fmt", "demo.stage");
        Assert.Equal(1, code);
        Assert.Contains("// c", stderr);
        Assert.Equal("move to (1,  // c\n  2)\n", fs.Files[Path.GetFullPath("demo.stage")]);
    }
}
