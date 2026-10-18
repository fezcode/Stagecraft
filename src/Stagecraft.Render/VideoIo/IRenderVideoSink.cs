namespace Stagecraft.Render.VideoIo;

/// <summary>What the encoder needs besides frames: chapters to embed, codec choice, total length.</summary>
public sealed record RenderOutputOptions
{
    /// <summary>Chapters (output time) embedded as MP4 chapters via an <c>ffmetadata</c> input.</summary>
    public IReadOnlyList<ChapterMark> Chapters { get; init; } = [];

    /// <summary>Output length, used to close the last chapter.</summary>
    public double DurationSeconds { get; init; }

    public string? Title { get; init; }

    /// <summary><c>auto</c>, <c>x264</c>, <c>nvenc</c> for MP4; <c>vp9</c> (default) or <c>av1</c> for WebM.</summary>
    public string Codec { get; init; } = "auto";
}

/// <summary>Receives rendered BGRA8 frames and encodes them into the target output format (MP4, WebM, GIF, APNG, PNG sequence).</summary>
public interface IRenderVideoSink : IAsyncDisposable
{
    int FramesWritten { get; }

    /// <summary>Called before <see cref="StartAsync"/> with chapters and codec settings; sinks may ignore it.</summary>
    void Configure(RenderOutputOptions options)
    {
    }

    Task StartAsync(int width, int height, double fps, string outputPath, CancellationToken ct = default);

    /// <summary>Writes one frame; the sink must not keep <paramref name="frame"/> after returning (buffers are reused).</summary>
    Task WriteFrameAsync(RawCanvasFrame frame, CancellationToken ct = default);

    Task CompleteAsync(CancellationToken ct = default);

    /// <summary>Stops at once without finishing the file (cancellation); the caller deletes the partial output.</summary>
    void Abort()
    {
    }
}

/// <summary>In-memory <see cref="IRenderVideoSink"/> that captures every rendered frame for unit and golden-frame tests.</summary>
public sealed class InMemoryRenderVideoSink : IRenderVideoSink
{
    readonly List<RawCanvasFrame> frames = [];

    public IReadOnlyList<RawCanvasFrame> Frames => frames;
    public int FramesWritten => KeepFrames ? frames.Count : counted;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public double Fps { get; private set; }
    public string OutputPath { get; private set; } = "";
    public bool Completed { get; private set; }
    public RenderOutputOptions? Options { get; private set; }

    /// <summary>When false, frames are counted but not copied (long renders in tests).</summary>
    public bool KeepFrames { get; init; } = true;

    int counted;

    public void Configure(RenderOutputOptions options) => Options = options;

    public Task StartAsync(int width, int height, double fps, string outputPath, CancellationToken ct = default)
    {
        Width = width;
        Height = height;
        Fps = fps;
        OutputPath = outputPath;
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        return Task.CompletedTask;
    }

    public Task WriteFrameAsync(RawCanvasFrame frame, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (KeepFrames) frames.Add(frame.CopyPixels());
        else counted++;
        return Task.CompletedTask;
    }

    public Task CompleteAsync(CancellationToken ct = default)
    {
        Completed = true;
        if (!string.IsNullOrEmpty(OutputPath))
        {
            File.WriteAllBytes(OutputPath, [0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p']);
        }
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
