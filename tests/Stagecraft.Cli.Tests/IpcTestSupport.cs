using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Stagecraft.Capture.Ffmpeg;
using Stagecraft.Cli;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;
using Stagecraft.Runner.Safety;
using Stagecraft.Timeline;

/// <summary>A stdin the test writes to line by line; <see cref="Close"/> is EOF.</summary>
sealed class PipeStdin : TextReader
{
    readonly BlockingCollection<string> lines = [];

    public void Send(string line) => lines.Add(line);

    public override void Close() => lines.CompleteAdding();

    protected override void Dispose(bool disposing)
    {
        if (disposing) lines.Dispose();
        base.Dispose(disposing);
    }

    public override string? ReadLine()
    {
        try { return lines.Take(); }
        catch (InvalidOperationException) { return null; }
    }
}

/// <summary>Collects stdout lines and lets the test react to each one as it is written.</summary>
sealed class LineWriter : TextWriter
{
    readonly StringBuilder current = new();
    readonly Lock sync = new();

    public List<string> Lines { get; } = [];

    public Action<JsonElement>? OnMessage { get; set; }

    public override Encoding Encoding => Encoding.UTF8;

    public override void Write(char value)
    {
        string? line = null;
        lock (sync)
        {
            if (value == '\n')
            {
                line = current.ToString();
                current.Clear();
                Lines.Add(line);
            }
            else
            {
                current.Append(value);
            }
        }
        if (line is not null && OnMessage is { } handler)
        {
            using var doc = JsonDocument.Parse(line);
            handler(doc.RootElement.Clone());
        }
    }

    public override void Write(string? value)
    {
        foreach (var c in value ?? "") Write(c);
    }

    public List<JsonElement> Messages()
    {
        lock (sync) return [.. Lines.Select(l => JsonDocument.Parse(l).RootElement.Clone())];
    }
}

/// <summary>A capture that records what it was asked to do.</summary>
sealed class IpcFakeCapture : ICaptureSource
{
    public List<string> Calls { get; } = [];
    public PixelRect CaptureBounds => new(0, 0, 800, 600);

    public Task<string?> CapturePreflightAsync(CancellationToken ct = default)
    {
        Calls.Add("preflight");
        return Task.FromResult<string?>(@"C:\takes\t1\preflight.png");
    }

    public Task<CapturedFrame> StartAndWaitFirstFrameAsync(CancellationToken ct = default)
    {
        Calls.Add("start");
        return Task.FromResult(new CapturedFrame(1_000_000_000, 800, 600));
    }

    public Task StopAsync(CancellationToken ct = default) => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

sealed class IpcFakeServices : IRunnerCliServices
{
    public IpcFakeServices(TextReader stdin)
    {
        Stdin = stdin;
        Input = new FakeInputDriver(Clock);
    }

    public FakeClock Clock { get; } = new();
    public FakeInputDriver Input { get; }
    public FakeTargetResolver Resolver { get; } = new();
    public FakeWindowController Window { get; } = new();
    public FakeConditionProbe Probe { get; } = new();
    public FakeShellRunner Shell { get; } = new();
    public IpcFakeCapture Capture { get; } = new();
    public SafetyMonitor? Monitor { get; private set; }
    public TextReader Stdin { get; }

    ITakeClock IRunnerCliServices.Clock => Clock;
    IInputDriver IRunnerCliServices.InputDriver => Input;
    ITargetResolver IRunnerCliServices.TargetResolver => Resolver;
    IWindowController IRunnerCliServices.WindowController => Window;
    IConditionProbe IRunnerCliServices.ConditionProbe => Probe;
    IShellRunner IRunnerCliServices.ShellRunner => Shell;
    IHighlightOverlay IRunnerCliServices.HighlightOverlay => NullHighlightOverlay.Instance;

    public IDisposable AttachSafety(SafetyMonitor monitor, TextWriter output)
    {
        Monitor = monitor;
        return new Noop();
    }

    public FfmpegInfo LocateFfmpeg(string? explicitPath = null) =>
        new(@"C:\fake\ffmpeg.exe", "ffmpeg version 7.0", new HashSet<string>(["libx264"]));

    public ICaptureSource CreateCaptureSession(CaptureSessionRequest request) => Capture;

    /// <summary>A `run "block"` statement that returns only once the run has been aborted.</summary>
    public void BlockShellUntilAborted() => Shell.Handler = _ =>
    {
        SpinWait.SpinUntil(() => Monitor?.CancellationToken.IsCancellationRequested == true, TimeSpan.FromSeconds(10));
        return new ShellCommandResult(0, "", "");
    };

    sealed class Noop : IDisposable
    {
        public void Dispose() { }
    }
}
