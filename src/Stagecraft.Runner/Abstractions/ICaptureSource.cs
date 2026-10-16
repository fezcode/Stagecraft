using Stagecraft.Timeline;

namespace Stagecraft.Runner.Abstractions;

public sealed record CapturedFrame(long QpcTimestamp, int Width, int Height);

/// <summary>Capture source abstraction (Windows.Graphics.Capture in plan 1d, FakeCaptureSource in tests — spec 02 §4, §5.6).</summary>
public interface ICaptureSource : IAsyncDisposable
{
    PixelRect CaptureBounds { get; }

    VideoInfo? CompletedVideo => null;

    int DroppedFrames => 0;

    IReadOnlyList<(string Code, string Message)> CaptureWarnings => [];

    Task<CapturedFrame> StartAndWaitFirstFrameAsync(CancellationToken ct = default);

    Task StopAsync(CancellationToken ct = default);
}
