namespace Stagecraft.Capture;

public sealed record StampedOutputFrame(int FrameNumber, double TargetTimeSeconds, RawBgraFrame Frame);

public sealed record FrameIndexEntry(int FrameNumber, long SourceQpc, double TargetTimeSeconds);

/// <summary>
/// Converts variable-rate captured frames into a constant-frame-rate (CFR) stream on the take QPC clock
/// (spec 02 §4, §5.6). Duplicates the latest frame when nothing changed and tracks bounded back-pressure drops.
/// </summary>
public sealed class FrameStamper
{
    readonly object gate = new();
    readonly List<RawBgraFrame> pending = [];
    readonly List<FrameIndexEntry> indexEntries = [];
    readonly long t0Qpc;
    readonly long qpcFrequency;
    readonly double fps;
    readonly int maxQueueDepth;

    RawBgraFrame? latestEmittedOrFallback;

    readonly Action<RawBgraFrame>? onFrameReleased;
    readonly Action<RawBgraFrame>? onFrameEmitted;

    /// <param name="onFrameReleased">
    /// Called once for each submitted frame the stamper no longer holds (superseded or dropped), so a pooled buffer
    /// can be returned.
    /// </param>
    /// <param name="onFrameEmitted">
    /// Called for each output tick as it is emitted, before the stamper can release that frame, so the caller can take
    /// its own reference.
    /// </param>
    public FrameStamper(
        long t0Qpc,
        long qpcFrequency,
        double fps,
        int maxQueueDepth = 30,
        Action<RawBgraFrame>? onFrameReleased = null,
        Action<RawBgraFrame>? onFrameEmitted = null)
    {
        this.onFrameReleased = onFrameReleased;
        this.onFrameEmitted = onFrameEmitted;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(qpcFrequency, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(fps, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxQueueDepth, 0);

        this.t0Qpc = t0Qpc;
        this.qpcFrequency = qpcFrequency;
        this.fps = fps;
        this.maxQueueDepth = maxQueueDepth;
    }

    public int NextTickIndex { get; private set; }

    public int DroppedFrames { get; private set; }

    public IReadOnlyList<FrameIndexEntry> IndexEntries
    {
        get
        {
            lock (gate)
            {
                return [.. indexEntries];
            }
        }
    }

    /// <summary>
    /// Submits a newly captured frame. If the pending queue exceeds <c>maxQueueDepth</c>, drops the oldest
    /// unconsumed frame and increments <see cref="DroppedFrames"/>.
    /// </summary>
    public bool TrySubmitFrame(RawBgraFrame frame, out int droppedCount)
    {
        ArgumentNullException.ThrowIfNull(frame);
        lock (gate)
        {
            latestEmittedOrFallback ??= frame;
            if (pending.Count >= maxQueueDepth)
            {
                var droppedFrame = pending[0];
                pending.RemoveAt(0);
                if (!ReferenceEquals(droppedFrame, latestEmittedOrFallback)) onFrameReleased?.Invoke(droppedFrame);
                DroppedFrames++;
                pending.Add(frame);
                droppedCount = 1;
                return false;
            }

            pending.Add(frame);
            droppedCount = 0;
            return true;
        }
    }

    /// <summary>
    /// Emits all CFR ticks <c>k</c> whose scheduled time <c>k / fps</c> is at or before <paramref name="currentQpc"/>.
    /// </summary>
    public IReadOnlyList<StampedOutputFrame> EmitFramesUpTo(long currentQpc)
    {
        lock (gate)
        {
            if (latestEmittedOrFallback is null && pending.Count == 0)
            {
                return [];
            }

            var elapsedSeconds = (currentQpc - t0Qpc) / (double)qpcFrequency;
            if (elapsedSeconds < -1e-9)
            {
                return [];
            }

            var result = new List<StampedOutputFrame>();
            while (true)
            {
                var targetTime = NextTickIndex / fps;
                if (targetTime > elapsedSeconds + 1e-9)
                {
                    break;
                }

                var tickQpc = t0Qpc + (long)Math.Round(targetTime * qpcFrequency);

                // Advance through all pending frames with timestamp <= tickQpc
                while (pending.Count > 0 && pending[0].QpcTimestamp <= tickQpc)
                {
                    var next = pending[0];
                    pending.RemoveAt(0);
                    if (latestEmittedOrFallback is { } previous && !ReferenceEquals(previous, next)) onFrameReleased?.Invoke(previous);
                    latestEmittedOrFallback = next;
                }

                var chosen = latestEmittedOrFallback ?? pending[0];
                latestEmittedOrFallback = chosen;

                var frameNumber = NextTickIndex;
                NextTickIndex++;

                // Before a later tick may release `chosen`, so a pooled buffer stays referenced by its tick.
                onFrameEmitted?.Invoke(chosen);
                result.Add(new StampedOutputFrame(frameNumber, targetTime, chosen));
                indexEntries.Add(new FrameIndexEntry(frameNumber, chosen.QpcTimestamp, targetTime));
            }

            return result;
        }
    }
}
