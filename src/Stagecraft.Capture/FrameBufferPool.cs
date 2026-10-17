namespace Stagecraft.Capture;

/// <summary>
/// Reference-counted pool of BGRA frame buffers (a 1440p frame is ~15 MB; allocating one per captured frame churns
/// the large-object heap). A rented buffer starts with one reference; every holder that keeps it (the frame stamper,
/// each queued CFR tick, the content-diff baseline) adds one and releases it when done. A buffer is reused only when
/// its count reaches zero, so a frame still waiting in the encoder queue is never overwritten. Arrays that did not
/// come from the pool are ignored by <see cref="AddRef"/> and <see cref="Release"/>.
/// </summary>
public sealed class FrameBufferPool(int maxFreeBuffers = 8)
{
    readonly Lock sync = new();
    readonly Dictionary<byte[], int> refCounts = new(ReferenceEqualityComparer.Instance);
    readonly List<byte[]> free = [];

    /// <summary>A pool that never pools: rents fresh arrays and ignores reference counting.</summary>
    public static FrameBufferPool None { get; } = new(0);

    public int Allocated { get; private set; }

    public int Reused { get; private set; }

    public int Outstanding
    {
        get { lock (sync) return refCounts.Count; }
    }

    public byte[] Rent(int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (maxFreeBuffers == 0) return new byte[length];
        lock (sync)
        {
            byte[]? buffer = null;
            var index = free.FindIndex(b => b.Length == length);
            if (index >= 0)
            {
                buffer = free[index];
                free.RemoveAt(index);
                Reused++;
            }
            else
            {
                buffer = new byte[length];
                Allocated++;
            }
            refCounts[buffer] = 1;
            return buffer;
        }
    }

    public void AddRef(byte[]? buffer)
    {
        if (buffer is null) return;
        lock (sync)
        {
            if (refCounts.TryGetValue(buffer, out var count)) refCounts[buffer] = count + 1;
        }
    }

    public void Release(byte[]? buffer)
    {
        if (buffer is null) return;
        lock (sync)
        {
            if (!refCounts.TryGetValue(buffer, out var count)) return;
            if (count > 1)
            {
                refCounts[buffer] = count - 1;
                return;
            }
            refCounts.Remove(buffer);
            if (free.Count < maxFreeBuffers) free.Add(buffer);
            else if (free.Count > 0 && free[0].Length != buffer.Length)
            {
                // The window was resized: prefer buffers of the current size.
                free.RemoveAt(0);
                free.Add(buffer);
            }
        }
    }
}

/// <summary>A capture backend whose frames are rented from a <see cref="FrameBufferPool"/>.</summary>
public interface IPooledFrameBackend
{
    FrameBufferPool Buffers { get; }
}
