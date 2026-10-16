namespace Stagecraft.Capture.Ffmpeg;

public interface IVideoEncoder : IAsyncDisposable
{
    string EncoderName { get; }

    string PixelFormat { get; }

    int FramesWritten { get; }

    Task StartAsync(int width, int height, double fps, string outputPath, CancellationToken ct = default);

    Task WriteFrameAsync(ReadOnlyMemory<byte> bgraBytes, CancellationToken ct = default);

    Task CompleteAsync(CancellationToken ct = default);
}

/// <summary>In-memory video encoder for fast, deterministic unit tests.</summary>
public sealed class MemoryVideoEncoder(string encoderName = "libx264", string pixelFormat = "yuv444p") : IVideoEncoder
{
    public string EncoderName { get; } = encoderName;

    public string PixelFormat { get; } = pixelFormat;

    public int FramesWritten { get; private set; }

    public int Width { get; private set; }

    public int Height { get; private set; }

    public double Fps { get; private set; }

    public string? OutputPath { get; private set; }

    public bool Started { get; private set; }

    public bool Completed { get; private set; }

    public List<byte[]> Frames { get; } = [];

    public Task StartAsync(int width, int height, double fps, string outputPath, CancellationToken ct = default)
    {
        Width = width;
        Height = height;
        Fps = fps;
        OutputPath = outputPath;
        Started = true;
        return Task.CompletedTask;
    }

    public Task WriteFrameAsync(ReadOnlyMemory<byte> bgraBytes, CancellationToken ct = default)
    {
        FramesWritten++;
        Frames.Add(bgraBytes.ToArray());
        return Task.CompletedTask;
    }

    public Task CompleteAsync(CancellationToken ct = default)
    {
        Completed = true;
        if (!string.IsNullOrEmpty(OutputPath))
        {
            var dir = Path.GetDirectoryName(OutputPath);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                File.WriteAllBytes(OutputPath, [0x1A, 0x45, 0xDF, 0xA3]); // EBML/MKV magic bytes for tests
            }
        }
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        Completed = true;
        return ValueTask.CompletedTask;
    }
}
