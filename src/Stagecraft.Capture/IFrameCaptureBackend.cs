using Stagecraft.Timeline;

namespace Stagecraft.Capture;

/// <summary>
/// Frame capture backend abstraction for a declared window or monitor/region (spec 02 §5.6).
/// Captures strictly the declared target with the OS cursor excluded.
/// </summary>
public interface IFrameCaptureBackend : IDisposable
{
    PixelRect CaptureBounds { get; }

    RawBgraFrame? TryCaptureFrame();
}
