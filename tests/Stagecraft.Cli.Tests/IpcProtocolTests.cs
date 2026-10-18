using System.Text.Json;
using Stagecraft.Cli;
using Stagecraft.Runner.Fakes;
using Xunit;

/// <summary>The <c>--ipc</c> protocol the Studio drives runs with (docs/ipc-protocol.md).</summary>
public class IpcProtocolTests
{
    static MemoryScriptFiles ScriptFile(string content)
    {
        var files = new MemoryScriptFiles();
        files.Files[Path.GetFullPath("demo.stage")] = content;
        return files;
    }

    static string OutDir() => Path.Combine(Path.GetTempPath(), "stagecraft-ipc-tests", Guid.NewGuid().ToString("N"));

    static (int Code, List<JsonElement> Messages, LineWriter Stdout) RunIpc(
        string[] args, string script, IpcFakeServices services, LineWriter? stdout = null, PipeStdin? stdin = null)
    {
        stdout ??= new LineWriter();
        var code = CliApp.Run(args, stdout, new StringWriter(), ScriptFile(script), services);
        stdin?.Close();
        return (code, stdout.Messages(), stdout);
    }

    static string Type(JsonElement m) => m.GetProperty("type").GetString()!;

    static JsonElement Done(List<JsonElement> messages)
    {
        var done = messages[^1];
        Assert.Equal("done", Type(done));
        return done;
    }

    const string SimpleRun = "target \"app\" { attach }\nscene \"s\" {\n  click (5, 5)\n  log \"hi\"\n}\n";

    [Fact]
    public void Run_streams_hello_plan_phases_steps_events_and_done_as_json_lines_only()
    {
        var stdin = new PipeStdin();
        var services = new IpcFakeServices(stdin);

        var (code, messages, stdout) = RunIpc(["run", "demo.stage", "--ipc", "--out", OutDir()], SimpleRun, services, stdin: stdin);

        Assert.Equal(0, code);
        Assert.All(stdout.Lines, l => Assert.StartsWith("{\"type\":", l));
        var hello = messages[0];
        Assert.Equal(("hello", 1, "run"), (Type(hello), hello.GetProperty("protocol").GetInt32(), hello.GetProperty("command").GetString()));
        Assert.EndsWith("demo.stage", hello.GetProperty("script").GetString());

        var plan = messages[1];
        Assert.Equal("plan", Type(plan));
        Assert.True(plan.GetProperty("duration").GetProperty("hi").GetDouble() > 0);
        var node = plan.GetProperty("nodes")[1];
        Assert.Equal(("action", "click", 3), (node.GetProperty("kind").GetString(), node.GetProperty("verb").GetString(), node.GetProperty("line").GetInt32()));
        Assert.True(node.TryGetProperty("start", out _) && node.TryGetProperty("end", out _));

        var phases = messages.Where(m => Type(m) == "phase").Select(m => m.GetProperty("phase").GetString()).ToList();
        Assert.Equal(["launching", "ready", "recording", "running", "stopping"], phases);

        var steps = messages.Where(m => Type(m) == "step").ToList();
        var clickBegin = steps.First(s => s.GetProperty("verb").GetString() == "click");
        Assert.Equal(("begin", 3, 3), (clickBegin.GetProperty("state").GetString(), clickBegin.GetProperty("line").GetInt32(), clickBegin.GetProperty("col").GetInt32()));
        Assert.StartsWith("s", clickBegin.GetProperty("id").GetString());
        var clickEnd = steps.Last(s => s.GetProperty("verb").GetString() == "click");
        Assert.Equal(("end", "ok"), (clickEnd.GetProperty("state").GetString(), clickEnd.GetProperty("status").GetString()));

        var events = messages.Where(m => Type(m) == "event").Select(m => m.GetProperty("event")).ToList();
        Assert.Contains(events, e => e.GetProperty("type").GetString() == "target.resolved");
        Assert.Contains(events, e => e.GetProperty("type").GetString() == "log" && e.GetProperty("message").GetString() == "hi");
        Assert.DoesNotContain(events, e => e.GetProperty("type").GetString()!.StartsWith("pointer", StringComparison.Ordinal));

        var done = Done(messages);
        Assert.Equal(("complete", 0), (done.GetProperty("status").GetString(), done.GetProperty("exitCode").GetInt32()));
        Assert.True(Directory.Exists(done.GetProperty("take").GetString()));
        Assert.Equal(JsonValueKind.Null, done.GetProperty("code").ValueKind);
    }

    [Theory]
    [InlineData(true, "complete", 0)]
    [InlineData(false, "aborted", 3)]
    public void Run_waits_for_the_studio_to_approve_or_decline_the_preflight(bool approve, string status, int exitCode)
    {
        var stdin = new PipeStdin();
        var services = new IpcFakeServices(stdin);
        var stdout = new LineWriter();
        stdout.OnMessage = m =>
        {
            if (Type(m) == "preflight") stdin.Send($"{{\"type\":\"preflight\",\"approve\":{(approve ? "true" : "false")}}}");
        };

        var (code, messages, _) = RunIpc(["run", "demo.stage", "--ipc", "--preflight", "--out", OutDir()], SimpleRun, services, stdout, stdin);

        Assert.Equal(exitCode, code);
        var preflight = Assert.Single(messages, m => Type(m) == "preflight");
        Assert.EndsWith("preflight.png", preflight.GetProperty("path").GetString());
        Assert.Equal(status, Done(messages).GetProperty("status").GetString());
        Assert.Equal(approve, services.Capture.Calls.Contains("start"));
        Assert.Equal(approve, services.Input.Events.Count > 0);
    }

    const string BlockingRun = "target \"app\" { attach }\nscene \"s\" {\n  press (5, 5)\n  run \"block\" wait\n  click (9, 9)\n}\n";

    [Fact]
    public void An_abort_message_releases_inputs_and_aborts_the_run()
    {
        var stdin = new PipeStdin();
        var services = new IpcFakeServices(stdin);
        services.BlockShellUntilAborted();
        var stdout = new LineWriter();
        stdout.OnMessage = m =>
        {
            if (Type(m) == "step" && m.GetProperty("verb").GetString() == "run" && m.GetProperty("state").GetString() == "begin")
            {
                stdin.Send("{\"type\":\"abort\"}");
            }
        };

        var (code, messages, _) = RunIpc(["run", "demo.stage", "--ipc", "--out", OutDir()], BlockingRun, services, stdout, stdin);

        Assert.Equal(3, code);
        var done = Done(messages);
        Assert.Equal(("aborted", 3), (done.GetProperty("status").GetString(), done.GetProperty("exitCode").GetInt32()));
        Assert.Contains("Studio", done.GetProperty("message").GetString());
        Assert.Contains(services.Input.Events, e => e.Kind == InjectedInputKind.MouseUp);
        Assert.DoesNotContain(services.Input.Events, e => e.Kind == InjectedInputKind.MouseDown && e.Point.X == 9);
    }

    [Fact]
    public void Closing_stdin_aborts_the_run()
    {
        var stdin = new PipeStdin();
        stdin.Close();
        var services = new IpcFakeServices(stdin);
        services.BlockShellUntilAborted();

        var (code, messages, _) = RunIpc(["rehearse", "demo.stage", "--ipc"], BlockingRun, services);

        Assert.Equal(3, code);
        var done = Done(messages);
        Assert.Equal("aborted", done.GetProperty("status").GetString());
        Assert.Contains("stdin", done.GetProperty("message").GetString());
        Assert.Equal(JsonValueKind.Null, done.GetProperty("take").ValueKind);
    }

    [Fact]
    public void Interference_is_reported_as_paused_and_resume_continues()
    {
        var stdin = new PipeStdin();
        var services = new IpcFakeServices(stdin);
        services.Shell.Handler = _ =>
        {
            services.Monitor!.ReportPhysicalKey("a");
            return new Stagecraft.Runner.Abstractions.ShellCommandResult(0, "", "");
        };
        var stdout = new LineWriter();
        stdout.OnMessage = m =>
        {
            if (Type(m) == "paused") stdin.Send("{\"type\":\"resume\"}");
        };

        var (code, messages, _) = RunIpc(["rehearse", "demo.stage", "--ipc"], BlockingRun, services, stdout, stdin);

        Assert.Equal(0, code);
        var paused = Assert.Single(messages, m => Type(m) == "paused");
        Assert.Contains("human key", paused.GetProperty("reason").GetString());
        Assert.Equal("complete", Done(messages).GetProperty("status").GetString());
        Assert.Contains(services.Input.Events, e => e.Kind == InjectedInputKind.MouseDown && e.Point.X == 9);
    }

    [Fact]
    public void Dry_run_reports_each_resolved_target_as_an_event()
    {
        var stdin = new PipeStdin();
        var services = new IpcFakeServices(stdin);

        var (code, messages, _) = RunIpc(["dry-run", "demo.stage", "--ipc"], SimpleRun, services, stdin: stdin);

        Assert.Equal(0, code);
        Assert.Equal("dry-run", messages[0].GetProperty("command").GetString());
        var resolved = Assert.Single(messages, m => Type(m) == "event").GetProperty("event");
        Assert.Equal("target.resolved", resolved.GetProperty("type").GetString());
        Assert.Equal("3:3", resolved.GetProperty("src").GetString());
        var done = Done(messages);
        Assert.Equal(("complete", 0), (done.GetProperty("status").GetString(), done.GetProperty("exitCode").GetInt32()));
        Assert.Empty(services.Input.Events);
    }

    [Fact]
    public void A_script_error_ends_with_a_failed_done_and_no_human_text_on_stdout()
    {
        var stdin = new PipeStdin();
        var services = new IpcFakeServices(stdin);

        var (code, messages, stdout) = RunIpc(["run", "demo.stage", "--ipc"], "scene \"s\" {\n  clik (5, 5)\n}\n", services, stdin: stdin);

        Assert.Equal(1, code);
        Assert.All(stdout.Lines, l => Assert.StartsWith("{\"type\":", l));
        var done = Done(messages);
        Assert.Equal(("failed", 1), (done.GetProperty("status").GetString(), done.GetProperty("exitCode").GetInt32()));
        Assert.StartsWith("STG0", done.GetProperty("code").GetString());
        Assert.Contains("2:3", done.GetProperty("message").GetString());
    }

    [Fact]
    public void A_runtime_failure_reports_its_code_and_location()
    {
        var stdin = new PipeStdin();
        var services = new IpcFakeServices(stdin);
        services.Resolver.RegisterDynamic("(5, 5)", () => throw new Stagecraft.Runner.Execution.RunnerException("STG2101", "gone"));

        var (code, messages, _) = RunIpc(["rehearse", "demo.stage", "--ipc"], SimpleRun, services, stdin: stdin);

        Assert.Equal(2, code);
        var done = Done(messages);
        Assert.Equal(("failed", "STG2101"), (done.GetProperty("status").GetString(), done.GetProperty("code").GetString()));
        Assert.Contains(messages, m => Type(m) == "event" && m.GetProperty("event").GetProperty("type").GetString() == "error");
    }
}
