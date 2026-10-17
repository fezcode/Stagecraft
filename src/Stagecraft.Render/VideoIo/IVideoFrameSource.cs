namespace Stagecraft.Render.VideoIo;

/// <summary>Provides random-access or sequential BGRA8 frames from a recorded take's raw video (spec 02 §10, spec 03 §2).</summary>
public interface IVideoFrameSource : IDisposable
{
    int Width { get; }
    int Height { get; }
    double Fps { get; }
    int FrameCount { get; }

    RawCanvasFrame GetFrameAtIndex(int frameIndex);

    RawCanvasFrame GetFrameAtTime(double seconds)
    {
        if (FrameCount <= 0) return RawCanvasFrame.CreateSolid(Math.Max(1, Width), Math.Max(1, Height), 0, 0, 0);
        var idx = Math.Clamp((int)Math.Floor(seconds * Fps + 1e-6), 0, FrameCount - 1);
        return GetFrameAtIndex(idx);
    }
}

/// <summary>In-memory <see cref="IVideoFrameSource"/> for deterministic unit and golden-frame tests.</summary>
public sealed class InMemoryVideoFrameSource(int width, int height, double fps, IReadOnlyList<RawCanvasFrame> frames) : IVideoFrameSource
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public double Fps { get; } = fps;
    public int FrameCount => frames.Count;

    public RawCanvasFrame GetFrameAtIndex(int frameIndex)
    {
        if (frames.Count == 0) return RawCanvasFrame.CreateSolid(Width, Height, 20, 20, 24);
        var clamped = Math.Clamp(frameIndex, 0, frames.Count - 1);
        return frames[clamped];
    }

    public void Dispose()
    {
    }
}
