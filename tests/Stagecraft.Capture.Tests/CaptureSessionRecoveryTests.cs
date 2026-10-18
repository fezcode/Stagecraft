using Stagecraft.Capture;
using Stagecraft.Capture.Ffmpeg;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;
using Stagecraft.Timeline;
using Xunit;

/// <summary>Capture behaviours the recovery audit found missing: preflight before t0, real back-pressure, faults.</summary>
public class CaptureSessionRecoveryTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "stagecraft-cap-recovery-" + Guid.NewGuid().ToString("N")[..8]);

    public CaptureSessionRecoveryTests() => Directory.CreateDirectory(dir);

    public void Dispose()
    {
        try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
    }

    sealed class SteadyBackend(bool hasFrames = true) : IFrameCaptureBackend
    {
        long qpc = 1_000_000_000;
        public PixelRect CaptureBounds => new(0, 0, 4, 4);

        public RawBgraFrame? TryCaptureFrame()
        {
            if (!hasFrames) return null;
            qpc += 10_000;
            return new RawBgraFrame(qpc, 4, 4, new byte[64]);
        }

        public void Dispose() { }
    }

    sealed class FailingEncoder(int failOnWrite) : IVideoEncoder
    {
        public string EncoderName => "test";
        public string PixelFormat => "yuv444p";
        public int FramesWritten { get; private set; }
        public bool Started { get; private set; }

        public Task StartAsync(int width, int height, double fps, string outputPath, CancellationToken ct = default)
        {
            Started = true;
            return Task.CompletedTask;
        }

        public Task WriteFrameAsync(ReadOnlyMemory<byte> bgraBytes, CancellationToken ct = default)
        {
            if (++FramesWritten >= failOnWrite) throw new IOException("ffmpeg exited: Error while opening encoder");
            return Task.CompletedTask;
        }

        public Task CompleteAsync(CancellationToken ct = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    sealed class BlockedEncoder : IVideoEncoder
    {
        readonly TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string EncoderName => "test";
        public string PixelFormat => "yuv444p";
        public int FramesWritten { get; private set; }
        public Task StartAsync(int width, int height, double fps, string outputPath, CancellationToken ct = default) => Task.CompletedTask;

        public async Task WriteFrameAsync(ReadOnlyMemory<byte> bgraBytes, CancellationToken ct = default)
        {
            await gate.Task.WaitAsync(ct).ConfigureAwait(false);
            FramesWritten++;
        }

        public void Release() => gate.TrySetResult();
        public Task CompleteAsync(CancellationToken ct = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    CaptureSession Session(IFrameCaptureBackend backend, IVideoEncoder encoder, FakeClock clock, int queue = 30, double firstFrameTimeout = 5) =>
        new(backend, encoder, clock, new CaptureSessionOptions(dir, Fps: 10, MaxQueueDepth: queue, BackgroundPump: false, FirstFrameTimeoutSeconds: firstFrameTimeout), savePreflightPng: true);

    [Fact]
    public async Task Preflight_snapshot_is_taken_before_any_encoding_starts()
    {
        var encoder = new MemoryVideoEncoder();
        await using var session = Session(new SteadyBackend(), encoder, new FakeClock());

        var path = await session.CapturePreflightAsync();

        Assert.True(File.Exists(path));
        Assert.False(encoder.Started);
    }

    [Fact]
    public async Task An_encoder_failure_mid_take_is_a_fault_and_stop_reports_it()
    {
        var clock = new FakeClock();
        await using var session = Session(new SteadyBackend(), new FailingEncoder(failOnWrite: 2), clock);
        var first = await session.StartAndWaitFirstFrameAsync();
        clock.Start(first.QpcTimestamp);
        await clock.DelayAsync(0.5);
        session.PumpOnce();

        var ex = await Assert.ThrowsAsync<RunnerException>(() => session.StopAsync());

        Assert.Equal("STG2402", ex.Code);
        Assert.Contains("Error while opening encoder", ex.Message);
        Assert.NotNull(session.Fault);
    }

    [Fact]
    public async Task Frames_are_dropped_and_counted_only_when_the_encoder_falls_behind()
    {
        var clock = new FakeClock();
        var encoder = new BlockedEncoder();
        await using var session = Session(new SteadyBackend(), encoder, clock, queue: 5);
        var first = await session.StartAndWaitFirstFrameAsync();
        clock.Start(first.QpcTimestamp);
        await clock.DelayAsync(2.0); // 21 ticks at 10 fps against a stuck encoder
        session.PumpOnce();

        Assert.InRange(session.DroppedFrames, 10, 17);
        encoder.Release();
        await session.StopAsync();
    }

    [Fact]
    public async Task No_first_frame_is_an_environment_error_after_the_timeout()
    {
        await using var session = Session(new SteadyBackend(hasFrames: false), new MemoryVideoEncoder(), new FakeClock(), firstFrameTimeout: 0.2);

        var ex = await Assert.ThrowsAsync<RunnerException>(() => session.StartAndWaitFirstFrameAsync().WaitAsync(TimeSpan.FromSeconds(10)));

        Assert.Equal("STG2403", ex.Code);
    }
}
