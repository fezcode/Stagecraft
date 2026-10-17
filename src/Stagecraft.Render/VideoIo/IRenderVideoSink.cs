namespace Stagecraft.Render.VideoIo;

/// <summary>Receives rendered BGRA8 frames and encodes them into the target output format (MP4, WebM, GIF, PNG sequence).</summary>
public interface IRenderVideoSink : IAsyncDisposable
{
    int FramesWritten { get; }
    Task StartAsync(int width, int height, double fps, string outputPath, CancellationToken ct = default);
    Task WriteFrameAsync(RawCanvasFrame frame, CancellationToken ct = default);
    Task CompleteAsync(CancellationToken ct = default);
}

/// <summary>In-memory <see cref="IRenderVideoSink"/> that captures every rendered frame for unit and golden-frame tests.</summary>
public sealed class InMemoryRenderVideoSink : IRenderVideoSink
{
    readonly List<RawCanvasFrame> frames = [];

    public IReadOnlyList<RawCanvasFrame> Frames => frames;
    public int FramesWritten => frames.Count;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public double Fps { get; private set; }
    public string OutputPath { get; private set; } = "";
    public bool Completed { get; private set; }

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
        frames.Add(frame.CopyPixels());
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
