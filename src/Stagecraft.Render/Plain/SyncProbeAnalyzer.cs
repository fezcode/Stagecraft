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
/// Verifies frame-to-event clock synchronisation on a take (spec 02 §4, §8):
/// finds the first frame where a sync patch region changes colour after <c>pointer.down</c> and checks that
/// <c>|Δt| &lt;= 1 frame + appLatencyTolerance</c> (default 34 ms at 60 fps).
/// </summary>
public static class SyncProbeAnalyzer
{
    public static SyncProbeResult VerifyClickPatchFlip(
        IVideoFrameSource source,
        IReadOnlyList<TakeEvent> events,
        PixelRect patchRect,
        double maxAllowedDeltaSeconds = 0.034)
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
                MaxAllowedDeltaSeconds: maxAllowedDeltaSeconds);
        }

        var frameTime = changedIndex / source.Fps;
        var delta = Math.Abs(frameTime - firstDown.T);
        var oneFramePlusTolerance = Math.Max(maxAllowedDeltaSeconds, (1.0 / source.Fps) + 0.018);

        return new SyncProbeResult(
            Passed: delta <= oneFramePlusTolerance + 1e-6,
            PointerDownTimeSeconds: firstDown.T,
            FirstChangedFrameIndex: changedIndex,
            FirstChangedFrameTimeSeconds: frameTime,
            DeltaSeconds: delta,
            MaxAllowedDeltaSeconds: oneFramePlusTolerance);
    }
}
