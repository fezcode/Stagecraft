using Stagecraft.Timeline;

namespace Stagecraft.Runner.Abstractions;

public sealed record CapturedFrame(long QpcTimestamp, int Width, int Height);

/// <summary>Capture source abstraction (Windows.Graphics.Capture in production, FakeCaptureSource in tests — spec 02 §4, §5.6).</summary>
public interface ICaptureSource : IAsyncDisposable
{
    PixelRect CaptureBounds { get; }

    VideoInfo? CompletedVideo => null;

    int DroppedFrames => 0;

    IReadOnlyList<(string Code, string Message)> CaptureWarnings => [];

    /// <summary>Set when capture or encoding failed mid-take; the run must stop and the take is failed.</summary>
    Exception? Fault => null;

    /// <summary>What is being captured, for <c>take.json</c> (kind, window, monitor).</summary>
    CaptureInfo? Describe() => null;

    /// <summary>
    /// Grabs one frame and writes <c>preflight.png</c> WITHOUT starting the recording, so the user can confirm
    /// privacy before t0 (spec 00 §6.1). Returns the PNG path, or null when the source has no preflight.
    /// </summary>
    Task<string?> CapturePreflightAsync(CancellationToken ct = default) => Task.FromResult<string?>(null);

    /// <summary>
    /// QPC timestamp of the last captured frame whose pixels differed from the previous one, or null before the
    /// first frame. <c>idle &lt;d&gt;</c> and the Studio use it to know when the app stopped repainting.
    /// </summary>
    long? LastContentChangeQpc => null;

    Task<CapturedFrame> StartAndWaitFirstFrameAsync(CancellationToken ct = default);

    Task StopAsync(CancellationToken ct = default);
}
