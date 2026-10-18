using Stagecraft.Render.VideoIo;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Render.Plain;

public sealed record SyncProbeResult(
    bool Passed,
    double PointerDownTimeSeconds,
    int FirstChangedFrameIndex,
    double FirstChangedFrameTimeSeconds,
    double DeltaSeconds,
    double MaxAllowedDeltaSeconds);

/// <summary>
/// Verifies frame-to-event clock synchronisation on a take (spec 02 §4, §8): finds the first frame where a sync
/// patch changes colour and measures <c>Δ = frame time − pointer.down time</c>, signed. A reaction never precedes
/// its cause, so <c>Δ &lt; 0</c> (beyond rounding) means the video clock runs early and fails. The upper bound is
/// two frames (the app's next render tick, then composition and frame-rate rounding) plus the app's own reaction
/// time, <paramref name="appLatencySeconds"/>. On TargetApp at 60 fps the press is handled ~13 ms after it and the
/// repaint reaches the video ~43 ms later.
/// </summary>
public static class SyncProbeAnalyzer
{
    /// <summary>How far before the press a flip may appear: timestamp rounding only.</summary>
    const double EarlyToleranceSeconds = 0.002;

    public static SyncProbeResult VerifyClickPatchFlip(
        IVideoFrameSource source,
        IReadOnlyList<TakeEvent> events,
        PixelRect patchRect,
        double appLatencySeconds = 0.035)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(events);

        var firstDown = events.OfType<PointerDownEvent>().OrderBy(e => e.T).FirstOrDefault()
            ?? throw new InvalidOperationException("No pointer.down event found in take event log.");

        var sampleX = Math.Clamp(patchRect.X + patchRect.Width / 2, 0, source.Width - 1);
        var sampleY = Math.Clamp(patchRect.Y + patchRect.Height / 2, 0, source.Height - 1);

        var baseline = source.GetFrameAtIndex(0).GetPixel(sampleX, sampleY);
        var changedIndex = -1;

        for (var i = 0; i < source.FrameCount; i++)
        {
            var px = source.GetFrameAtIndex(i).GetPixel(sampleX, sampleY);
            var diff = Math.Abs(px.R - baseline.R) + Math.Abs(px.G - baseline.G) + Math.Abs(px.B - baseline.B);
            if (diff >= 30)
            {
                changedIndex = i;
                break;
            }
        }

        if (changedIndex < 0)
        {
            return new SyncProbeResult(
                Passed: false,
                PointerDownTimeSeconds: firstDown.T,
                FirstChangedFrameIndex: -1,
                FirstChangedFrameTimeSeconds: double.NaN,
                DeltaSeconds: double.PositiveInfinity,
                MaxAllowedDeltaSeconds: (2.0 / source.Fps) + appLatencySeconds);
        }

        var frameTime = changedIndex / source.Fps;
        var delta = frameTime - firstDown.T;
        var allowed = (2.0 / source.Fps) + appLatencySeconds;

        return new SyncProbeResult(
            Passed: delta >= -EarlyToleranceSeconds && delta <= allowed + 1e-6,
            PointerDownTimeSeconds: firstDown.T,
            FirstChangedFrameIndex: changedIndex,
            FirstChangedFrameTimeSeconds: frameTime,
            DeltaSeconds: delta,
            MaxAllowedDeltaSeconds: allowed);
    }
}
