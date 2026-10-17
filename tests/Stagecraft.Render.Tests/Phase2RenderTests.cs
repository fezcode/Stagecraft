using System.Text.Json;
using Stagecraft.Render.Camera;
using Stagecraft.Render.Compositor;
using Stagecraft.Render.Cursor;
using Stagecraft.Render.Timeline;
using Stagecraft.Render.Transitions;
using Stagecraft.Render.VideoIo;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Xunit;

namespace Stagecraft.Render.Tests;

public sealed class Phase2RenderTests
{
    static JsonElement JsonStr(string s) => JsonDocument.Parse($"\"{s}\"").RootElement.Clone();
    static JsonElement JsonNum(double n) => JsonDocument.Parse(n.ToString(System.Globalization.CultureInfo.InvariantCulture)).RootElement.Clone();

    static PointerMoveEvent Move(double t, int x, int y) => new() { T = t, X = x, Y = y, Sx = x, Sy = y };

    [Fact]
    public void CursorTrack_DirectionAwareTilt_TiltsIntoHorizontalAndVerticalMotionAndSettlesToZero()
    {
        // Fast rightward motion from t=0.0 to t=0.2 (100 -> 500 px => 2000 px/s),
        // pause until t=0.8, then fast leftward motion t=0.8 to t=1.0 (500 -> 100 px => -2000 px/s),
        // then pause until t=1.6
        var events = new List<TakeEvent>
        {
            Move(0.00, 100, 300),
            Move(0.05, 200, 300),
            Move(0.10, 300, 300),
            Move(0.15, 400, 300),
            Move(0.20, 500, 300),
            Move(0.80, 500, 300),
            Move(0.85, 400, 300),
            Move(0.90, 300, 300),
            Move(0.95, 200, 300),
            Move(1.00, 100, 300),
            Move(1.60, 100, 300),
        };

        var track = new CursorTrack(events, 1600, 900, 1.60, tiltMode: "natural");

        // Mid rightward move (t = 0.12): tilt should be strongly positive (leaning right)
        var rightState = track.SampleAt(0.12);
        Assert.True(rightState.TiltDegrees > 8.0 && rightState.TiltDegrees <= 22.0, $"Expected positive tilt during rightward motion, got {rightState.TiltDegrees:0.##}");

        // Settled at rest (t = 0.75): spring should have returned smoothly to ~0 degrees
        var settledState = track.SampleAt(0.75);
        Assert.True(Math.Abs(settledState.TiltDegrees) < 0.25, $"Expected settled tilt ~0 deg, got {settledState.TiltDegrees:0.###}");

        // Mid leftward move (t = 0.92): tilt should be strongly negative (leaning left)
        var leftState = track.SampleAt(0.92);
        Assert.True(leftState.TiltDegrees < -8.0 && leftState.TiltDegrees >= -22.0, $"Expected negative tilt during leftward motion, got {leftState.TiltDegrees:0.##}");

        // Settled again at t = 1.55
        var settledEnd = track.SampleAt(1.55);
        Assert.True(Math.Abs(settledEnd.TiltDegrees) < 0.25, $"Expected end tilt ~0 deg, got {settledEnd.TiltDegrees:0.###}");
    }

    [Fact]
    public void CursorTrack_SlowMotion_HasNearZeroTilt_AndVerticalMotionBanksCleanly()
    {
        // Slow creep (< 40 px/s): 10 px over 1.0s => 10 px/s
        var slowEvents = new List<TakeEvent>
        {
            Move(0.0, 200, 200),
            Move(0.5, 205, 200),
            Move(1.0, 210, 200),
        };
        var slowTrack = new CursorTrack(slowEvents, 1600, 900, 1.0, tiltMode: "natural");
        Assert.Equal(0.0, slowTrack.SampleAt(0.5).TiltDegrees, 3);

        // Pure downward motion (vy > 0) vs upward motion (vy < 0)
        var vertEvents = new List<TakeEvent>
        {
            Move(0.00, 400, 100),
            Move(0.10, 400, 300),
            Move(0.20, 400, 500),
            Move(0.70, 400, 500),
            Move(0.80, 400, 300),
            Move(0.90, 400, 100),
        };
        var vertTrack = new CursorTrack(vertEvents, 1600, 900, 1.0, tiltMode: "natural");
        Assert.True(vertTrack.SampleAt(0.15).TiltDegrees > 3.0);
        Assert.True(vertTrack.SampleAt(0.85).TiltDegrees < -3.0);
    }

    [Fact]
    public void CursorTrack_AutoCursorRipplesAndSquashStretch_RespondToEvents()
    {
        var events = new List<TakeEvent>
        {
            Move(0.0, 300, 300),
            Move(0.20, 300, 300),
            new TargetResolvedEvent
            {
                T = 0.19,
                Selector = "Save",
                Point = [300, 300],
                Rect = [260, 280, 80, 40],
                Element = new ElementMetadata("Save", null, "Button", null, null),
            },
            new PointerDownEvent { T = 0.20, Button = "left", X = 300, Y = 300 },
            new PointerUpEvent { T = 0.24, Button = "left", X = 300, Y = 300 },
            Move(0.50, 300, 300),
            new PointerDownEvent { T = 0.50, Button = "left", X = 300, Y = 300 },
            Move(0.65, 500, 400),
            Move(0.80, 500, 400),
            new PointerUpEvent { T = 0.80, Button = "left", X = 500, Y = 400 },
            new TargetResolvedEvent
            {
                T = 0.95,
                Selector = "Email",
                Point = [500, 400],
                Rect = [450, 380, 120, 40],
                Element = new ElementMetadata("Email", null, "Edit", null, null),
            },
            new TextTypedEvent { T = 1.00, Text = "hello", Display = "hello" },
        };

        var track = new CursorTrack(events, 1600, 900, 2.0, autoCursor: true);

        // Just after click at t = 0.22: hand style, active ripple, press squash active
        var clickSample = track.SampleAt(0.22);
        Assert.Equal("hand", clickSample.Style);
        Assert.Single(clickSample.ActiveRipples);
        Assert.True(clickSample.PressSquashScale < 1.0);

        // During drag at t = 0.65: grabbing style
        var dragSample = track.SampleAt(0.65);
        Assert.Equal("grabbing", dragSample.Style);

        // During typing at t = 1.10: ibeam style
        var typeSample = track.SampleAt(1.10);
        Assert.Equal("ibeam", typeSample.Style);
    }

    [Fact]
    public void EdlTimeline_ProcessesCutsSpeedRampsSlidesAndChapters()
    {
        var slideArgs = new Dictionary<string, JsonElement>
        {
            ["layout"] = JsonStr("hero"),
            ["title"] = JsonStr("Welcome"),
        };
        var cutArgs = new Dictionary<string, JsonElement>
        {
            ["from"] = JsonNum(1.0),
            ["to"] = JsonNum(2.0),
        };
        var rampArgs = new Dictionary<string, JsonElement>
        {
            ["from"] = JsonNum(2.0),
            ["to"] = JsonNum(4.0),
            ["factor"] = JsonNum(2.0),
        };

        var events = new List<TakeEvent>
        {
            new SceneBeginEvent { T = 0.0, Name = "Intro", Index = 0 },
            new DirectiveEvent { T = 0.0, Name = "slide", Duration = 1.5, Args = slideArgs },
            new DirectiveEvent { T = 1.0, Name = "cut", Args = cutArgs },
            new SceneBeginEvent { T = 2.0, Name = "Fast Action", Index = 1 },
            new DirectiveEvent { T = 2.0, Name = "speed-ramp", Args = rampArgs },
        };

        // Raw footage is 5.0s:
        // - Inserted slide: 1.5s output
        // - [0..1] @ 1x => 1.0s output
        // - [1..2] cut => 0s output
        // - [2..4] @ 2x => 1.0s output
        // - [4..5] @ 1x => 1.0s output
        // Total output = 4.5s
        var edl = new EdlTimeline(events, 5.0);
        Assert.Equal(4.5, edl.TotalOutputDuration, 2);

        // At u = 0.5s -> InsertedSlide
        var s0 = edl.SampleAtOutputTime(0.5);
        Assert.Equal(EdlSegmentKind.InsertedSlide, s0.Segment.Kind);

        // At u = 2.0s -> first footage segment at sourceT = 0.5s
        var s1 = edl.SampleAtOutputTime(2.0);
        Assert.Equal(EdlSegmentKind.LiveFootage, s1.Segment.Kind);
        Assert.Equal(0.5, s1.SourceTimeSeconds, 2);

        // At u = 3.0s -> halfway through [2..4] @ 2x => sourceT = 3.0s
        var s2 = edl.SampleAtOutputTime(3.0);
        Assert.Equal(3.0, s2.SourceTimeSeconds, 2);

        Assert.Equal(2, edl.Chapters.Count);
    }

    [Fact]
    public void CameraSimulator_ZoomInTargetAndReset_InterpolatesSmoothlyAndClampsViewport()
    {
        var zoomArgs = new Dictionary<string, JsonElement>
        {
            ["scale"] = JsonNum(2.0),
        };
        var events = new List<TakeEvent>
        {
            new DirectiveEvent { T = 0.2, Name = "zoom-in", Duration = 0.4, Rect = [1500, 850, 80, 40], Args = zoomArgs },
            new DirectiveEvent { T = 1.5, Name = "zoom-reset", Duration = 0.4 },
        };
        var cursorTrack = new CursorTrack(events, 1600, 900, 2.5);
        var cam = new CameraSimulator(events, cursorTrack, 1600, 900, 2.5, autoZoom: false);

        var start = cam.SampleAt(0.0);
        Assert.Equal(1.0, start.Scale, 2);

        var zoomed = cam.SampleAt(1.0);
        Assert.True(zoomed.Scale > 1.85, $"Expected scale near 2.0, got {zoomed.Scale}");

        // Clamped so half-viewport never leaves [0..1600]x[0..900]
        var halfW = 1600.0 / (2.0 * zoomed.Scale);
        var halfH = 900.0 / (2.0 * zoomed.Scale);
        Assert.True(zoomed.CenterX - halfW >= -1.0 && zoomed.CenterX + halfW <= 1601.0);
        Assert.True(zoomed.CenterY - halfH >= -1.0 && zoomed.CenterY + halfH <= 901.0);

        var reset = cam.SampleAt(2.3);
        Assert.True(reset.Scale < 1.05, $"Expected scale reset near 1.0, got {reset.Scale}");
    }

    [Fact]
    public void TransitionCompositor_SupportsAllBuiltInTransitionKinds()
    {
        var a = new RawCanvasFrame(64, 36, new byte[64 * 36 * 4]);
        var b = new RawCanvasFrame(64, 36, new byte[64 * 36 * 4]);
        Array.Fill(a.BgraPixels, (byte)40);
        Array.Fill(b.BgraPixels, (byte)220);

        string[] kinds =
        [
            "crossfade",
            "dip-to-black",
            "dip-to-white",
            "wipe left",
            "wipe right",
            "slide up",
            "zoom-cut",
            "blur-dissolve",
            "glitch",
        ];

        foreach (var kind in kinds)
        {
            var mid = TransitionCompositor.Composite(a, b, kind, 0.5, SkiaSharp.SKColors.Black);
            Assert.Equal(64, mid.Width);
            Assert.Equal(36, mid.Height);
        }
    }

    [Fact]
    public async Task FrameCompositor_AppliesFootageSpaceRedactionsBeforeFraming_AndRendersOverlays()
    {
        // Create a 320x180 bright red frame source so we can verify redaction replaces the red pixels inside the framed window
        var source = new SolidColorFrameSource(320, 180, 10.0, b: 20, g: 20, r: 240);
        var manifest = new TakeManifest
        {
            StagecraftVersion = "0.1.0",
            CreatedUtc = "2026-10-17T00:00:00Z",
            Status = TakeStatus.Complete,
            Script = new ScriptRef("demo.stage", "abc"),
            Clock = new ClockInfo("qpc", 10_000_000, 1000),
            Duration = 0.5,
            Capture = new CaptureInfo("window", "App", "app.exe", "0x1", [0, 0, 320, 180], null),
            Video = new VideoInfo("raw.mkv", 320, 180, 10.0, 5, "libx264", "yuv444p"),
        };

        var redactArgs = new Dictionary<string, JsonElement>
        {
            ["color"] = JsonStr("#00FF00"),
            ["label"] = JsonStr("REDACTED"),
        };
        var captionArgs = new Dictionary<string, JsonElement>
        {
            ["text"] = JsonStr("Phase 2 compositor works"),
            ["position"] = JsonStr("bottom"),
        };
        var calloutArgs = new Dictionary<string, JsonElement>
        {
            ["text"] = JsonStr("Target button"),
            ["arrow"] = JsonStr("top"),
        };

        var events = new List<TakeEvent>
        {
            new TakeBeginEvent { T = 0.0, Canvas = [320, 180], Fps = 10.0 },
            new SceneBeginEvent { T = 0.0, Name = "Main", Index = 0 },
            Move(0.0, 160, 90),
            Move(0.2, 220, 110),
            new PointerDownEvent { T = 0.2, Button = "left", X = 220, Y = 110 },
            new PointerUpEvent { T = 0.24, Button = "left", X = 220, Y = 110 },
            new KeyDownEvent { T = 0.2, Key = "S", Vk = 0x53, Chord = "Ctrl+S", Display = "Ctrl + S" },
            new DirectiveEvent { T = 0.0, Name = "redact", Duration = 0.5, Rect = [0, 0, 320, 180], Args = redactArgs },
            new DirectiveEvent { T = 0.0, Name = "caption", Duration = 0.5, Args = captionArgs },
            new DirectiveEvent { T = 0.0, Name = "callout", Duration = 0.5, Rect = [120, 60, 60, 30], Args = calloutArgs },
            new TakeEndEvent { T = 0.5, Status = TakeStatus.Complete },
        };

        var compositor = new FrameCompositor(manifest, events, source, new RenderSettings { PresetName = "screen-studio" });
        var frame = compositor.RenderAtOutputTime(0.25);

        // Upper-left quadrant inside the framed window (80, 45) should contain the green redacted fill (#00FF00 -> R=0, G=255, B=0) rather than raw red (R=240)
        var sampleIdx = (45 * frame.Width + 80) * 4;
        var b = frame.BgraPixels[sampleIdx];
        var g = frame.BgraPixels[sampleIdx + 1];
        var r = frame.BgraPixels[sampleIdx + 2];
        Assert.True(g > 180 && r < 50, $"Expected redacted green inside framed window, got R={r}, G={g}, B={b}");

        var sink = new InMemorySink();
        var tempDir = Path.Combine(Path.GetTempPath(), "stagecraft-phase2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var outMp4 = Path.Combine(tempDir, "render.mp4");
            var report = await compositor.RenderFullVideoAsync(sink, tempDir, outMp4, writePosterAndChapters: true);
            Assert.Equal(5, report.FramesRendered);
            Assert.Single(report.SensitiveRegions);
            Assert.True(File.Exists(Path.Combine(tempDir, "poster.png")));
            Assert.True(File.Exists(Path.Combine(tempDir, "chapters.txt")));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    sealed class SolidColorFrameSource : IVideoFrameSource
    {
        readonly RawCanvasFrame frame;

        public SolidColorFrameSource(int width, int height, double fps, byte b, byte g, byte r)
        {
            Width = width;
            Height = height;
            Fps = fps;
            var bytes = new byte[width * height * 4];
            for (var i = 0; i < bytes.Length; i += 4)
            {
                bytes[i] = b;
                bytes[i + 1] = g;
                bytes[i + 2] = r;
                bytes[i + 3] = 255;
            }
            frame = new RawCanvasFrame(width, height, bytes);
        }

        public int Width { get; }
        public int Height { get; }
        public double Fps { get; }
        public int FrameCount => 50;
        public RawCanvasFrame GetFrameAtIndex(int frameIndex) => frame;
        public RawCanvasFrame GetFrameAtTime(double seconds) => frame;
        public void Dispose() { }
    }

    sealed class InMemorySink : IRenderVideoSink
    {
        public List<RawCanvasFrame> Frames { get; } = [];
        public int FramesWritten => Frames.Count;
        public Task StartAsync(int width, int height, double fps, string outputPath, CancellationToken ct = default) => Task.CompletedTask;
        public Task WriteFrameAsync(RawCanvasFrame frame, CancellationToken ct = default)
        {
            Frames.Add(frame);
            return Task.CompletedTask;
        }
        public Task CompleteAsync(CancellationToken ct = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
