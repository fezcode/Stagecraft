using Stagecraft.Cli;
using Stagecraft.Runner.Execution;
using Xunit;

public class RunOptionValidationTests
{
    static MemoryScriptFiles ScriptFile(string content)
    {
        var files = new MemoryScriptFiles();
        files.Files[Path.GetFullPath("demo.stage")] = content;
        return files;
    }

    const string Script = "target \"app\" { attach }\nscene \"s\" {\n  checkpoint \"later\"\n  click (5, 5)\n}\n";

    [Fact]
    public void An_unknown_encoder_is_a_usage_error()
    {
        var services = new IpcFakeServices(new StringReader(""));
        var stderr = new StringWriter();

        var code = CliApp.Run(["run", "demo.stage", "--yes", "--encoder", "h265"], new StringWriter(), stderr, ScriptFile(Script), services);

        Assert.Equal(1, code);
        Assert.Contains("x264", stderr.ToString());
        Assert.Empty(services.Input.Events);
    }

    [Theory]
    [InlineData("run")]
    [InlineData("rehearse")]
    public void An_unknown_from_checkpoint_is_a_usage_error_before_anything_runs(string command)
    {
        var services = new IpcFakeServices(new StringReader(""));
        var stderr = new StringWriter();

        var code = CliApp.Run([command, "demo.stage", "--yes", "--from", "nope"], new StringWriter(), stderr, ScriptFile(Script), services);

        Assert.Equal(1, code);
        Assert.Contains("STG2201", stderr.ToString());
        Assert.Contains("\"later\"", stderr.ToString());
        Assert.Empty(services.Window.Operations);
    }

    [Fact]
    public void Runtime_errors_are_printed_as_file_line_col()
    {
        var services = new IpcFakeServices(new StringReader(""));
        services.Resolver.RegisterDynamic("(5, 5)", () => throw new RunnerException("STG2101", "ui gone"));
        var stderr = new StringWriter();

        var code = CliApp.Run(["rehearse", "demo.stage", "--yes"], new StringWriter(), stderr, ScriptFile(Script), services);

        Assert.Equal(2, code);
        Assert.Contains("demo.stage:4:3  error STG2101  ui gone", stderr.ToString());
    }
}
