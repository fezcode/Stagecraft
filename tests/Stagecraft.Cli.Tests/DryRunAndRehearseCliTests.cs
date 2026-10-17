using Stagecraft.Cli;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;
using Stagecraft.Runner.Resolution;
using Stagecraft.Timeline;
using Xunit;

public class DryRunAndRehearseCliTests
{
    sealed class FakeRunnerCliServices : IRunnerCliServices
    {
        public FakeClock Clock { get; } = new();
        public FakeInputDriver InputDriver { get; }
        public InMemoryUiaBackend Uia { get; } = new();
        public LiveTargetResolver TargetResolver { get; }
        public FakeWindowController WindowController { get; } = new();
        public LiveConditionProbe ConditionProbe { get; }
        public FakeShellRunner ShellRunner { get; } = new();
        public List<PixelRect> HighlightedRects { get; } = [];
        public TextReader Stdin { get; set; } = new StringReader("\n");

        public FakeRunnerCliServices()
        {
            Clock.Start();
            InputDriver = new FakeInputDriver(Clock);
            TargetResolver = new LiveTargetResolver(Uia, Clock);
            ConditionProbe = new LiveConditionProbe(Uia, WindowController);

            Uia.SetWindowRoot(0x1001, new UiaElementNode(
                "clockt", "root", "Window", "Win", new PixelRect(0, 0, 1600, 960),
                Children:
                [
                    new UiaElementNode("web", "t1", "TabItem", "Tab", new PixelRect(20, 80, 120, 32)),
                    new UiaElementNode("api", "t2", "TabItem", "Tab", new PixelRect(20, 120, 120, 32)),
                ]));
        }

        public int SafetyAttachments { get; private set; }
        public int SafetyDetachments { get; private set; }

        public IDisposable AttachSafety(Stagecraft.Runner.Safety.SafetyMonitor monitor, TextWriter output)
        {
            SafetyAttachments++;
            return new Release(() => SafetyDetachments++);
        }

        sealed class Release(Action onDispose) : IDisposable
        {
            public void Dispose() => onDispose();
        }

        ITakeClock IRunnerCliServices.Clock => Clock;
        IInputDriver IRunnerCliServices.InputDriver => InputDriver;
        ITargetResolver IRunnerCliServices.TargetResolver => TargetResolver;
        IWindowController IRunnerCliServices.WindowController => WindowController;
        IConditionProbe IRunnerCliServices.ConditionProbe => ConditionProbe;
        IShellRunner IRunnerCliServices.ShellRunner => ShellRunner;
        IHighlightOverlay IRunnerCliServices.HighlightOverlay => new CallbackOverlay(r => HighlightedRects.Add(r));

        sealed class CallbackOverlay(Action<PixelRect> onHighlight) : IHighlightOverlay
        {
            public Task HighlightAsync(PixelRect screenRect, string label, double durationSeconds = 0.25, CancellationToken ct = default)
            {
                onHighlight(screenRect);
                return Task.CompletedTask;
            }
        }
    }

    static MemoryScriptFiles ScriptFile(string content)
    {
        var files = new MemoryScriptFiles();
        files.Files[Path.GetFullPath("demo.stage")] = content;
        return files;
    }

    [Theory]
    [InlineData("dry-run")]
    [InlineData("rehearse")]
    public void Help_is_available_for_dry_run_and_rehearse(string cmd)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var code = CliApp.Run([cmd, "--help"], stdout, stderr, new MemoryScriptFiles());
        Assert.Equal(0, code);
        Assert.Contains($"Usage: stagecraft {cmd}", stdout.ToString());
    }

    [Fact]
    public void DryRun_resolves_targets_and_supports_highlight_with_confirmation()
    {
        var files = ScriptFile("""
            target "clockt" { attach }
            scene "Main" {
              move to tab:"web"
              click tab:"api"
            }
            """);

        var services = new FakeRunnerCliServices();
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var code = CliApp.Run(["dry-run", "demo.stage", "--highlight", "--yes"], stdout, stderr, files, services);
        Assert.Equal(0, code);
        Assert.Equal(2, services.HighlightedRects.Count);
        Assert.Empty(services.InputDriver.Events);
        Assert.Contains("tab:\"web\"", stdout.ToString());
        Assert.Contains("tab:\"api\"", stdout.ToString());
    }

    [Fact]
    public void DryRun_returns_exit_code_2_when_target_not_found()
    {
        var files = ScriptFile("""
            target "clockt" { attach }
            scene "Main" {
              click tab:"missing"
            }
            """);

        var services = new FakeRunnerCliServices();
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var code = CliApp.Run(["dry-run", "demo.stage"], stdout, stderr, files, services);
        Assert.Equal(2, code);
        Assert.Contains("STG2101", stderr.ToString() + stdout.ToString());
    }

    [Fact]
    public void Rehearse_arms_the_panic_key_and_interference_hooks_for_the_run()
    {
        var files = ScriptFile("target \"clockt\" { attach }\nscene \"Main\" {\n  wait 0.5s\n}\n");
        var services = new FakeRunnerCliServices();

        var code = CliApp.Run(["rehearse", "demo.stage", "--yes"], new StringWriter(), new StringWriter(), files, services);

        Assert.Equal(0, code);
        Assert.Equal(1, services.SafetyAttachments);
        Assert.Equal(1, services.SafetyDetachments);
    }

    [Fact]
    public void Rehearse_prompts_unless_yes_and_runs_with_speed_override()
    {
        var files = ScriptFile("""
            target "clockt" { attach }
            scene "Main" {
              wait 1.0s
              click tab:"web"
            }
            """);

        // 1. Declining the pre-run prompt aborts with exit code 3
        var declinedServices = new FakeRunnerCliServices { Stdin = new StringReader("n\n") };
        var outDeclined = new StringWriter();
        var errDeclined = new StringWriter();
        var abortCode = CliApp.Run(["rehearse", "demo.stage"], outDeclined, errDeclined, files, declinedServices);
        Assert.Equal(3, abortCode);
        Assert.Contains("Ctrl+Alt+Pause", outDeclined.ToString());
        Assert.Empty(declinedServices.InputDriver.Events);

        // 2. Passing --speed 2 --yes runs without waiting for Enter and scales durations by 2x
        var runServices = new FakeRunnerCliServices();
        var outRun = new StringWriter();
        var errRun = new StringWriter();
        var okCode = CliApp.Run(["rehearse", "demo.stage", "--speed", "2", "--yes"], outRun, errRun, files, runServices);
        Assert.Equal(0, okCode);
        Assert.NotEmpty(runServices.InputDriver.Events);
        Assert.Contains("rehearsal complete", outRun.ToString(), StringComparison.OrdinalIgnoreCase);
    }
}
