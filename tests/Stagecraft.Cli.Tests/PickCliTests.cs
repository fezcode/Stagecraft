using Stagecraft.Cli;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;
using Stagecraft.Runner.Picker;
using Stagecraft.Runner.Resolution;
using Stagecraft.Timeline;
using Xunit;

public class PickCliTests
{
    sealed class FakePickInputSource(params PickInputEvent[] events) : IPickInputSource
    {
        readonly Queue<PickInputEvent> queue = new(events);

        public PickInputEvent? NextEvent() => queue.Count > 0 ? queue.Dequeue() : null;
    }

    sealed class FakePickCliServices : IRunnerCliServices
    {
        public FakeClock Clock { get; } = new();
        public FakeInputDriver InputDriver { get; }
        public InMemoryUiaBackend Uia { get; } = new();
        public LiveTargetResolver TargetResolver { get; }
        public FakeWindowController WindowController { get; } = new() { DefaultBounds = new PixelRect(100, 200, 800, 600) };
        public LiveConditionProbe ConditionProbe { get; }
        public FakeShellRunner ShellRunner { get; } = new();
        public TextReader Stdin { get; set; } = new StringReader("");
        public IPickInputSource PickInput { get; set; } = new FakePickInputSource();

        public FakePickCliServices()
        {
            Clock.Start();
            InputDriver = new FakeInputDriver(Clock);
            TargetResolver = new LiveTargetResolver(Uia, Clock);
            ConditionProbe = new LiveConditionProbe(Uia, WindowController);

            Uia.SetWindowRoot(0x1001, new UiaElementNode(
                "clockt", "root", "Window", "Win", new PixelRect(100, 200, 800, 600),
                Children:
                [
                    new UiaElementNode("web", "t1", "TabItem", "Tab", new PixelRect(120, 230, 80, 28)),
                ]));
        }

        ITakeClock IRunnerCliServices.Clock => Clock;
        IInputDriver IRunnerCliServices.InputDriver => InputDriver;
        ITargetResolver IRunnerCliServices.TargetResolver => TargetResolver;
        IWindowController IRunnerCliServices.WindowController => WindowController;
        IConditionProbe IRunnerCliServices.ConditionProbe => ConditionProbe;
        IShellRunner IRunnerCliServices.ShellRunner => ShellRunner;
        IHighlightOverlay IRunnerCliServices.HighlightOverlay => new NoopOverlay();
        IUiaBackend IRunnerCliServices.UiaBackend => Uia;
        IPickInputSource IRunnerCliServices.PickInputSource => PickInput;

        sealed class NoopOverlay : IHighlightOverlay
        {
            public Task HighlightAsync(PixelRect screenRect, string label, double durationSeconds = 0.25, CancellationToken ct = default) =>
                Task.CompletedTask;
        }
    }

    [Fact]
    public void Pick_captures_point_on_F8_and_selector_on_F9_and_writes_sorted_sidecar()
    {
        var files = new MemoryScriptFiles();
        var scriptPath = Path.GetFullPath("demo.stage");
        files.Files[scriptPath] = """
            target "clockt" { attach }
            scene "Main" { wait 100ms }
            """;

        var services = new FakePickCliServices
        {
            PickInput = new FakePickInputSource(
                new PickInputEvent(PickHotkey.CapturePointF8, new PixelPoint(150, 260)),
                new PickInputEvent(PickHotkey.CaptureElementF9, new PixelPoint(140, 240)),
                new PickInputEvent(PickHotkey.FinishEsc, new PixelPoint(140, 240))),
            Stdin = new StringReader("dropSpot\nwebTab\n"),
        };

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var code = CliApp.Run(["pick", "--target", "clockt", "--script", scriptPath], stdout, stderr, files, services);

        Assert.Equal(0, code);
        Assert.Contains("Captured point (50, 60)", stdout.ToString());
        Assert.Contains("Proposed selector: ui:\"web\"", stdout.ToString());

        var sidecarPath = scriptPath + ".markers.stage";
        Assert.True(files.FileExists(sidecarPath));
        var sidecar = files.ReadAllText(sidecarPath).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Equal("marker @dropSpot = (50, 60)\nmarker @webTab = ui:\"web\"\n", sidecar);
    }
}
