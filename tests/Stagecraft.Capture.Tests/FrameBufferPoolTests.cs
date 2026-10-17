using Stagecraft.Capture;
using Stagecraft.Capture.Ffmpeg;
using Stagecraft.Runner.Fakes;
using Stagecraft.Timeline;
using Xunit;

public class FrameBufferPoolTests
{
    [Fact]
    public void Released_buffers_are_reused_and_referenced_ones_are_not()
    {
        var pool = new FrameBufferPool();
        var a = pool.Rent(64);
        pool.AddRef(a);
        pool.Release(a);
        var b = pool.Rent(64);
        Assert.NotSame(a, b); // a still has one reference

        pool.Release(a);
        var c = pool.Rent(64);
        Assert.Same(a, c);
        Assert.Equal(1, pool.Reused);

        pool.Release(new byte[64]); // not from the pool: ignored
        Assert.Equal(2, pool.Outstanding);
    }

    [Fact]
    public void A_buffer_of_another_size_is_never_handed_out()
    {
        var pool = new FrameBufferPool();
        var small = pool.Rent(16);
        pool.Release(small);
        Assert.Equal(32, pool.Rent(32).Length);
    }

    /// <summary>Produces frames from the pool like the WGC backend, each filled with its marker byte.</summary>
    sealed class PooledBackend : IFrameCaptureBackend, IPooledFrameBackend
    {
        readonly Queue<(long Qpc, byte Marker)> pending = new();

        public FrameBufferPool Buffers { get; } = new();

        public PixelRect CaptureBounds => new(0, 0, 4, 4);

        public void Enqueue(long qpc, byte marker) => pending.Enqueue((qpc, marker));

        public RawBgraFrame? TryCaptureFrame()
        {
            if (pending.Count == 0) return null;
            var (qpc, marker) = pending.Dequeue();
            var pixels = Buffers.Rent(4 * 4 * 4);
            Array.Fill(pixels, marker);
            return new RawBgraFrame(qpc, 4, 4, pixels);
        }

        public void Dispose()
        {
        }
    }

    /// <summary>Holds every write until released, so the queue fills while new frames are captured.</summary>
    sealed class GatedEncoder : IVideoEncoder
    {
        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<byte> Markers { get; } = [];
        public string EncoderName => "libx264";
        public string PixelFormat => "yuv444p";
        public int FramesWritten => Markers.Count;
        public Task StartAsync(int width, int height, double fps, string outputPath, CancellationToken ct = default) => Task.CompletedTask;

        public async Task WriteFrameAsync(ReadOnlyMemory<byte> bgraBytes, CancellationToken ct = default)
        {
            await Gate.Task.ConfigureAwait(false);
            var span = bgraBytes.Span;
            Assert.True(span.IndexOfAnyExcept(span[0]) < 0, "a queued frame was overwritten");
            Markers.Add(span[0]);
        }

        public Task CompleteAsync(CancellationToken ct = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Capture_session_reuses_buffers_without_touching_frames_still_queued()
    {
        var dir = Path.Combine(Path.GetTempPath(), "stg-pool-" + Guid.NewGuid().ToString("N"));
        try
        {
            var clock = new FakeClock();
            var backend = new PooledBackend();
            var encoder = new GatedEncoder();
            await using var session = new CaptureSession(backend, encoder, clock,
                new CaptureSessionOptions(dir, Fps: 10, BackgroundPump: false));

            backend.Enqueue(clock.T0Qpc, 1);
            var first = await session.StartAndWaitFirstFrameAsync();
            clock.Start(first.QpcTimestamp);
            var tick = clock.Frequency / 10;
            for (byte marker = 2; marker <= 6; marker++)
            {
                backend.Enqueue(first.QpcTimestamp + (marker - 1) * tick, marker);
                await clock.DelayAsync(0.1);
                session.PumpOnce();
            }
            encoder.Gate.SetResult();
            await session.StopAsync();

            Assert.Equal([1, 2, 3, 4, 5, 6], encoder.Markers);

            // After the encoder drained, the same buffers serve new frames.
            for (byte marker = 7; marker <= 12; marker++)
            {
                backend.Enqueue(0, marker);
                var frame = backend.TryCaptureFrame()!;
                backend.Buffers.Release(frame.Pixels);
            }
            Assert.True(backend.Buffers.Reused >= 5, $"reused {backend.Buffers.Reused}");
            Assert.True(backend.Buffers.Allocated <= 8, $"allocated {backend.Buffers.Allocated}");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Recording_starts_from_the_preflight_frame_when_a_static_window_sends_no_new_frame()
    {
        var dir = Path.Combine(Path.GetTempPath(), "stg-preflight-" + Guid.NewGuid().ToString("N"));
        try
        {
            var backend = new PooledBackend();
            await using var session = new CaptureSession(backend, new MemoryVideoEncoder(), new FakeClock(),
                new CaptureSessionOptions(dir, Fps: 10, BackgroundPump: false, FirstFrameTimeoutSeconds: 1), savePreflightPng: true);

            backend.Enqueue(1000, 5); // the only frame Windows.Graphics.Capture sends for a window that never repaints
            Assert.NotNull(await session.CapturePreflightAsync());
            var first = await session.StartAndWaitFirstFrameAsync();

            Assert.True(first.QpcTimestamp > 1000, "the kept frame is re-stamped at the start of the recording");
            await session.StopAsync();
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Crop_can_write_into_a_pooled_buffer()
    {
        var pool = new FrameBufferPool();
        var source = new RawBgraFrame(1, 4, 4, Enumerable.Range(0, 64).Select(i => (byte)i).ToArray());

        var cropped = source.Crop(new PixelRect(1, 1, 2, 2), pool.Rent);

        Assert.Equal(1, pool.Outstanding);
        Assert.Equal(new byte[] { 20, 21, 22, 23, 24, 25, 26, 27, 36, 37, 38, 39, 40, 41, 42, 43 }, cropped.Pixels);
    }

    [Fact]
    public async Task Capture_session_reports_the_last_frame_whose_pixels_changed()
    {
        var dir = Path.Combine(Path.GetTempPath(), "stg-idle-" + Guid.NewGuid().ToString("N"));
        try
        {
            var clock = new FakeClock();
            var backend = new PooledBackend();
            await using var session = new CaptureSession(backend, new MemoryVideoEncoder(), clock,
                new CaptureSessionOptions(dir, Fps: 10, BackgroundPump: false));
            Assert.Null(session.LastContentChangeQpc);

            backend.Enqueue(1000, 1);
            var first = await session.StartAndWaitFirstFrameAsync();
            clock.Start(first.QpcTimestamp);
            Assert.Equal(1000, session.LastContentChangeQpc);

            backend.Enqueue(2000, 1); // a repaint with identical pixels is not a change
            session.PumpOnce();
            Assert.Equal(1000, session.LastContentChangeQpc);

            backend.Enqueue(3000, 9);
            session.PumpOnce();
            Assert.Equal(3000, session.LastContentChangeQpc);

            await session.StopAsync();
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
