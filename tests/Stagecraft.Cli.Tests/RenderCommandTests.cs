using System.Text.Json;
using Stagecraft.Capture;
using Stagecraft.Capture.Ffmpeg;
using Stagecraft.Cli;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Stagecraft.Render;
using Stagecraft.Render.VideoIo;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Serialization;
using Xunit;

/// <summary><c>stagecraft render</c>: the JSON progress protocol, cancellation, report paths and exit codes.</summary>
public class RenderCommandTests
{
    /// <summary>A stdin that stays open until released (like the Studio's pipe).</summary>
    sealed class OpenStdin : TextReader
    {
        readonly ManualResetEventSlim closed = new();

        public void Close2() => closed.Set();

        public override int Read()
        {
            closed.Wait();
            return -1;
        }
    }

    sealed class Services(TextReader stdin, bool missingVideo = false) : IRunnerCliServices
    {
        readonly FakeClock clock = new();
        public InMemoryRenderVideoSink Sink { get; private set; } = new();
        public ITakeClock Clock => clock;
        public IInputDriver InputDriver => new FakeInputDriver(clock);
        public ITargetResolver TargetResolver => new FakeTargetResolver();
        public IWindowController WindowController => new FakeWindowController();
        public IConditionProbe ConditionProbe => new FakeConditionProbe();
        public IShellRunner ShellRunner => new FakeShellRunner();
        public IHighlightOverlay HighlightOverlay => NullHighlightOverlay.Instance;
        public TextReader Stdin => stdin;

        public FfmpegInfo LocateFfmpeg(string? explicitPath = null) => new(@"C:\fake\ffmpeg.exe", "ffmpeg version 6.1.1", new HashSet<string>(["libx264"]));

        public IVideoFrameSource CreateRenderFrameSource(FfmpegInfo ffmpeg, string videoFilePath, int width, int height, double fps, int expectedFrames) =>
            missingVideo
                ? throw new RenderException(RenderErrorKind.Input, $"The take's video '{videoFilePath}' does not exist")
                : new InMemoryVideoFrameSource(width, height, fps, [RawCanvasFrame.CreateSolid(width, height, 40, 40, 48)]);

        public IRenderVideoSink CreateRenderVideoSink(FfmpegInfo ffmpeg, string format, bool draft)
        {
            Sink = new InMemoryRenderVideoSink { KeepFrames = false };
            return Sink;
        }

        public ICaptureSource CreateCaptureSession(CaptureSessionRequest request) => throw new NotSupportedException();
    }

    static string MakeTake(double seconds = 2)
    {
        var dir = Path.Combine(Path.GetTempPath(), "stagecraft-cli-render", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var script = $$"""
            target "app" { attach }
            scene "one" {
              move to (200, 100) 0.4s
              click (200, 100)
              wait {{seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)}}s
            }
            """;
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = script });
        var check = StageChecker.Check(StageParser.Parse(script, "demo.stage"), fs);
        var clock = new FakeClock();
        clock.Start();
        var ctx = new RunnerExecutionContext(check.Script, clock, new FakeInputDriver(clock), new FakeTargetResolver(),
            new FakeWindowController { DefaultBounds = new PixelRect(0, 0, 320, 200) }, new FakeConditionProbe(), new FakeShellRunner(),
            captureBounds: new PixelRect(0, 0, 320, 200));
        new Scheduler(ctx).RunPlanAsync(Planner.Build(check), CancellationToken.None).GetAwaiter().GetResult();
        using (var w = EventLogWriter.CreateFile(Path.Combine(dir, "events.jsonl")))
        {
            foreach (var e in ctx.Events.OrderBy(e => e.T)) w.Write(e);
        }
        File.WriteAllText(Path.Combine(dir, "script.stage"), script);
        var duration = ctx.Events.Max(e => e.T);
        TakeIo.WriteManifest(Path.Combine(dir, "take.json"), new TakeManifest
        {
            StagecraftVersion = "0.1.0",
            CreatedUtc = "2026-10-18T10:00:00Z",
            Status = TakeStatus.Complete,
            Script = new ScriptRef("demo.stage", "", "script.stage"),
            Clock = new ClockInfo("qpc", 10_000_000, 0),
            Video = new VideoInfo("raw.mkv", 320, 200, 30, (int)(duration * 30), "libx264", "yuv444p"),
            Duration = duration,
        });
        return dir;
    }

    static List<JsonElement> Lines(string stdout) =>
        [.. stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonDocument.Parse(l).RootElement)];

    [Fact]
    public void Progress_json_puts_only_json_lines_on_stdout()
    {
        var take = MakeTake();
        var stdin = new OpenStdin();
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var code = CliApp.Run(["render", take, "--preset", "minimal", "--progress", "json", "--report", Path.Combine(take, "r.json")],
            stdout, stderr, new PhysicalScriptFiles(), new Services(stdin));
        stdin.Close2();

        Assert.Equal(0, code);
        var lines = Lines(stdout.ToString());
        Assert.Equal("start", lines[0].GetProperty("type").GetString());
        Assert.Equal("mp4", lines[0].GetProperty("format").GetString());
        var frames = lines[0].GetProperty("frames").GetInt32();
        Assert.True(frames > 50);
        var done = lines[^1];
        Assert.Equal("done", done.GetProperty("type").GetString());
        Assert.Equal(0, done.GetProperty("exitCode").GetInt32());
        Assert.Equal(JsonValueKind.Array, done.GetProperty("warnings").ValueKind);
        var progress = lines.Where(l => l.GetProperty("type").GetString() == "progress").ToList();
        Assert.NotEmpty(progress);
        Assert.Equal(frames, progress[^1].GetProperty("frame").GetInt32());
        Assert.True(progress.Count <= done.GetProperty("seconds").GetDouble() * 10 + 2, $"{progress.Count} progress lines");
        Assert.Contains("Rendered", stderr.ToString(), StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(take, "r.json")), "--report <file.json> writes there");
    }

    [Fact]
    public void Closing_stdin_cancels_and_deletes_the_partial_output()
    {
        var take = MakeTake(seconds: 30);
        var output = Path.Combine(take, "cancelled.mp4");
        var stdout = new StringWriter();
        var code = CliApp.Run(["render", take, "--out", output, "--progress", "json"], stdout, new StringWriter(), new PhysicalScriptFiles(), new Services(new StringReader("")));
        Assert.Equal(3, code);
        var last = Lines(stdout.ToString())[^1];
        Assert.Equal(("error", 3, "STG2604"), (last.GetProperty("type").GetString(), last.GetProperty("exitCode").GetInt32(), last.GetProperty("code").GetString()));
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Missing_video_is_exit_4_and_an_unknown_preset_is_exit_1()
    {
        var take = MakeTake();
        var stderr = new StringWriter();
        Assert.Equal(4, CliApp.Run(["render", take], new StringWriter(), stderr, new PhysicalScriptFiles(), new Services(new StringReader(""), missingVideo: true)));
        Assert.Contains("STG2602", stderr.ToString(), StringComparison.Ordinal);
        var stdout = new StringWriter();
        Assert.Equal(1, CliApp.Run(["render", take, "--preset", "nope", "--progress", "json"], stdout, new StringWriter(), new PhysicalScriptFiles(), new Services(new OpenStdin())));
        var error = Lines(stdout.ToString())[^1];
        Assert.Equal(("error", "STG2601"), (error.GetProperty("type").GetString(), error.GetProperty("code").GetString()));
        Assert.Contains("screen-studio", error.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Report_without_a_path_goes_to_the_take_and_plain_renders_report_progress_too()
    {
        var take = MakeTake();
        Assert.Equal(0, CliApp.Run(["render", take, "--preset", "minimal", "--report"], new StringWriter(), new StringWriter(), new PhysicalScriptFiles(), new Services(new OpenStdin())));
        Assert.True(File.Exists(Path.Combine(take, "render-report.json")));
        Assert.True(File.Exists(Path.Combine(take, "render.poster.png")));
        Assert.True(File.Exists(Path.Combine(take, "render.chapters.txt")));

        var stdout = new StringWriter();
        Assert.Equal(0, CliApp.Run(["render", take, "--plain", "--progress", "json"], stdout, new StringWriter(), new PhysicalScriptFiles(), new Services(new OpenStdin())));
        Assert.Equal(["start", "done"], Lines(stdout.ToString()).Select(l => l.GetProperty("type").GetString()).Where(t => t != "progress"));
    }
}
