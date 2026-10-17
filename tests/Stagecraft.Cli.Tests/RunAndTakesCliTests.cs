using Stagecraft.Capture;
using Stagecraft.Capture.Ffmpeg;
using Stagecraft.Cli;
using Stagecraft.Render;
using Stagecraft.Render.VideoIo;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;
using Stagecraft.Runner.Resolution;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Serialization;
using Xunit;

public class RunAndTakesCliTests
{
    sealed class FakeCaptureBackend : IFrameCaptureBackend
    {
        public PixelRect CaptureBounds { get; set; } = new(0, 0, 8, 8);

        public RawBgraFrame? TryCaptureFrame()
        {
            var pixels = new byte[CaptureBounds.Width * CaptureBounds.Height * 4];
            for (var i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = 40;
                pixels[i + 1] = 80;
                pixels[i + 2] = 120;
                pixels[i + 3] = 255;
            }
            return new RawBgraFrame(1_000_000_000, CaptureBounds.Width, CaptureBounds.Height, pixels);
        }

        public void Dispose()
        {
        }
    }

    sealed class FakeRunCliServices : IRunnerCliServices
    {
        public FakeClock Clock { get; } = new();
        public FakeInputDriver InputDriver { get; }
        public InMemoryUiaBackend Uia { get; } = new();
        public LiveTargetResolver TargetResolver { get; }
        public FakeWindowController WindowController { get; } = new() { DefaultBounds = new PixelRect(0, 0, 8, 8) };
        public LiveConditionProbe ConditionProbe { get; }
        public FakeShellRunner ShellRunner { get; } = new();
        public TextReader Stdin { get; set; } = new StringReader("\n");
        public MemoryVideoEncoder LastEncoder { get; private set; } = new();
        public InMemoryRenderVideoSink LastRenderSink { get; private set; } = new();
        public bool FfmpegMissing { get; set; }

        public FakeRunCliServices()
        {
            Clock.Start();
            InputDriver = new FakeInputDriver(Clock);
            TargetResolver = new LiveTargetResolver(Uia, Clock);
            ConditionProbe = new LiveConditionProbe(Uia, WindowController);

            Uia.SetWindowRoot(0x1001, new UiaElementNode(
                "clockt", "root", "Window", "Win", new PixelRect(0, 0, 8, 8),
                Children:
                [
                    new UiaElementNode("web", "t1", "TabItem", "Tab", new PixelRect(1, 1, 4, 4)),
                ]));
        }

        ITakeClock IRunnerCliServices.Clock => Clock;
        IInputDriver IRunnerCliServices.InputDriver => InputDriver;
        ITargetResolver IRunnerCliServices.TargetResolver => TargetResolver;
        IWindowController IRunnerCliServices.WindowController => WindowController;
        IConditionProbe IRunnerCliServices.ConditionProbe => ConditionProbe;
        IShellRunner IRunnerCliServices.ShellRunner => ShellRunner;
        IHighlightOverlay IRunnerCliServices.HighlightOverlay => new NoopOverlay();

        public FfmpegInfo LocateFfmpeg(string? explicitPath = null)
        {
            if (FfmpegMissing)
            {
                throw new RunnerException("STG2401", "FFmpeg >= 6.0 was not found.");
            }
            return new FfmpegInfo(@"C:\fake\ffmpeg.exe", "ffmpeg version 6.1.1", new HashSet<string>(["libx264"]));
        }

        public IVideoFrameSource CreateRenderFrameSource(FfmpegInfo ffmpeg, string videoFilePath, int width, int height, double fps, int expectedFrames)
        {
            var list = new List<RawCanvasFrame>();
            for (var i = 0; i < Math.Max(1, expectedFrames); i++)
            {
                list.Add(RawCanvasFrame.CreateSolid(width, height, 30, 30, 30));
            }
            return new InMemoryVideoFrameSource(width, height, fps, list);
        }

        public IRenderVideoSink CreateRenderVideoSink(FfmpegInfo ffmpeg, string format, bool draft)
        {
            LastRenderSink = new InMemoryRenderVideoSink();
            return LastRenderSink;
        }

        public ICaptureSource CreateCaptureSession(CaptureSessionRequest request)
        {
            LastEncoder = new MemoryVideoEncoder("libx264", "yuv444p");
            var backend = new FakeCaptureBackend();
            return new CaptureSession(
                backend,
                LastEncoder,
                Clock,
                new CaptureSessionOptions(
                    OutputDirectory: request.TakeDirectory,
                    Fps: request.Fps,
                    WriteFrameIndex: request.WriteFrameIndex),
                savePreflightPng: request.SavePreflightPng);
        }

        sealed class NoopOverlay : IHighlightOverlay
        {
            public Task HighlightAsync(PixelRect screenRect, string label, double durationSeconds = 0.25, CancellationToken ct = default) =>
                Task.CompletedTask;
        }
    }

    static MemoryScriptFiles ScriptFile(string content)
    {
        var files = new MemoryScriptFiles();
        files.Files[Path.GetFullPath("demo.stage")] = content;
        return files;
    }

    [Theory]
    [InlineData("run")]
    [InlineData("takes")]
    public void Help_is_available_for_run_and_takes(string cmd)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var code = CliApp.Run([cmd, "--help"], stdout, stderr, new MemoryScriptFiles());
        Assert.Equal(0, code);
        Assert.Contains($"Usage: stagecraft {cmd}", stdout.ToString());
    }

    [Fact]
    public void Run_returns_exit_code_4_when_ffmpeg_is_missing()
    {
        var files = ScriptFile("""
            target "clockt" { attach }
            scene "Main" { wait 100ms }
            """);
        var services = new FakeRunCliServices { FfmpegMissing = true };
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var code = CliApp.Run(["run", "demo.stage", "--yes"], stdout, stderr, files, services);
        Assert.Equal(4, code);
        Assert.Contains("STG2401", stderr.ToString());
    }

    [Fact]
    public void Run_records_complete_take_and_takes_command_lists_it()
    {
        var tempOut = Path.Combine(Path.GetTempPath(), "stagecraft-run-cli-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempOut);
        try
        {
            var files = ScriptFile("""
                target "clockt" { attach }
                scene "Main" {
                  click tab:"web"
                  wait 100ms
                }
                """);

            var services = new FakeRunCliServices();
            var stdout = new StringWriter();
            var stderr = new StringWriter();

            var code = CliApp.Run(
                ["run", "demo.stage", "--out", tempOut, "--fps", "30", "--seed", "77", "--preflight", "--frame-index", "--yes"],
                stdout,
                stderr,
                files,
                services);

            Assert.Equal(0, code);
            Assert.True(services.LastEncoder.Completed);
            Assert.True(services.LastEncoder.FramesWritten > 0);

            var takeDirs = Directory.GetDirectories(tempOut);
            var takeDir = Assert.Single(takeDirs);
            Assert.True(File.Exists(Path.Combine(takeDir, "take.json")));
            Assert.True(File.Exists(Path.Combine(takeDir, "events.jsonl")));
            Assert.True(File.Exists(Path.Combine(takeDir, "resolved.json")));
            Assert.True(File.Exists(Path.Combine(takeDir, "script.stage")));
            Assert.True(File.Exists(Path.Combine(takeDir, "raw.mkv")));
            Assert.True(File.Exists(Path.Combine(takeDir, "preflight.png")));
            Assert.True(File.Exists(Path.Combine(takeDir, "frames.bin")));

            var manifest = TakeIo.ReadManifest(Path.Combine(takeDir, "take.json"));
            Assert.Equal(TakeStatus.Complete, manifest.Status);
            Assert.Equal(77, manifest.Seed);
            Assert.NotNull(manifest.Video);
            Assert.Equal(30.0, manifest.Video!.Fps);

            // Now list takes with `stagecraft takes <tempOut>` and `stagecraft takes <tempOut> --json`
            var takesOut = new StringWriter();
            var takesCode = CliApp.Run(["takes", tempOut], takesOut, stderr, files, services);
            Assert.Equal(0, takesCode);
            Assert.Contains("complete", takesOut.ToString());
            Assert.Contains("demo.stage", takesOut.ToString());

            var jsonOut = new StringWriter();
            var jsonCode = CliApp.Run(["takes", tempOut, "--json"], jsonOut, stderr, files, services);
            Assert.Equal(0, jsonCode);
            Assert.Contains("\"status\": \"complete\"", jsonOut.ToString());

            // Now render --plain on the take folder
            var plainOutPath = Path.Combine(takeDir, "plain.mp4");
            var renderOut = new StringWriter();
            var renderCode = CliApp.Run(["render", takeDir, "--plain", "--out", plainOutPath], renderOut, stderr, files, services);
            Assert.Equal(0, renderCode);
            Assert.True(services.LastRenderSink.Completed);
            Assert.True(services.LastRenderSink.FramesWritten > 0);
            Assert.True(File.Exists(plainOutPath));
        }
        finally
        {
            try { Directory.Delete(tempOut, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Run_monitor_capture_saves_preflight_and_aborts_if_rejected()
    {
        var tempOut = Path.Combine(Path.GetTempPath(), "stagecraft-run-pf-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempOut);
        try
        {
            var files = ScriptFile("""
                target "clockt" { attach }
                capture monitor primary
                scene "Main" { wait 100ms }
                """);

            // First Enter confirms PreRunPrompt, second 'n' rejects preflight.png
            var services = new FakeRunCliServices { Stdin = new StringReader("\nn\n") };
            var stdout = new StringWriter();
            var stderr = new StringWriter();

            var code = CliApp.Run(["run", "demo.stage", "--out", tempOut], stdout, stderr, files, services);
            Assert.Equal(3, code);
            Assert.Contains("Preflight snapshot saved:", stdout.ToString());

            var takeDir = Assert.Single(Directory.GetDirectories(tempOut));
            Assert.True(File.Exists(Path.Combine(takeDir, "preflight.png")));
            var manifest = TakeIo.ReadManifest(Path.Combine(takeDir, "take.json"));
            Assert.Equal(TakeStatus.Aborted, manifest.Status);
        }
        finally
        {
            try { Directory.Delete(tempOut, recursive: true); } catch { /* ignore */ }
        }
    }
}
