using System.Diagnostics;
using System.Threading.Channels;
using Stagecraft.Capture.Ffmpeg;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Timeline;

namespace Stagecraft.Capture;

public sealed record CaptureSessionOptions(
    string OutputDirectory,
    double Fps = 60.0,
    string VideoFileName = "raw.mkv",
    bool WriteFrameIndex = false,
    int MaxQueueDepth = 30,
    bool BackgroundPump = true,
    double FirstFrameTimeoutSeconds = 5.0);

/// <summary>
/// Turns a <see cref="IFrameCaptureBackend"/> into a constant-frame-rate <c>raw.mkv</c> on the take QPC clock
/// (spec 02 §3, §4, §5.6). Capture and encoding run in separate loops joined by a bounded queue: when the
/// encoder falls behind, frames are dropped and counted (<c>capture.drop</c>). Any failure becomes
/// <see cref="Fault"/>, and <see cref="StopAsync"/> reports it, so a broken recording never looks complete.
/// </summary>
public sealed class CaptureSession(
    IFrameCaptureBackend backend,
    IVideoEncoder encoder,
    ITakeClock clock,
    CaptureSessionOptions options,
    bool savePreflightPng = false) : ICaptureSource
{
    readonly List<(string Code, string Message)> warnings = [];
    readonly Lock pumpLock = new();
    readonly CancellationTokenSource captureLoopCts = new();
    readonly CancellationTokenSource abortCts = new();
    FrameStamper? stamper;
    Channel<byte[]>? queue;
    int initialWidth;
    int initialHeight;
    bool resizeWarned;
    bool stopped;
    int dropped;
    volatile Exception? fault;
    Task? captureTask;
    Task? encoderTask;

    public PixelRect CaptureBounds => backend.CaptureBounds;

    public VideoInfo? CompletedVideo { get; private set; }

    public int DroppedFrames => Volatile.Read(ref dropped);

    public IReadOnlyList<(string Code, string Message)> CaptureWarnings => warnings;

    public Exception? Fault => fault;

    public string? PreflightPngPath { get; private set; }

    public CaptureInfo? Describe() => backend is IDescribedCaptureBackend described ? described.Describe() : null;

    public async Task<string?> CapturePreflightAsync(CancellationToken ct = default)
    {
        if (!savePreflightPng) return null;
        var frame = await WaitForFrameAsync(ct).ConfigureAwait(false);
        Directory.CreateDirectory(options.OutputDirectory);
        var path = Path.Combine(options.OutputDirectory, "preflight.png");
        PreflightSnapshot.SavePng(frame, path);
        PreflightPngPath = path;
        return path;
    }

    public async Task<CapturedFrame> StartAndWaitFirstFrameAsync(CancellationToken ct = default)
    {
        var firstFrame = await WaitForFrameAsync(ct).ConfigureAwait(false);
        initialWidth = firstFrame.Width;
        initialHeight = firstFrame.Height;
        // Frames that arrive faster than ticks are simply superseded; the real back-pressure is the encoder queue.
        stamper = new FrameStamper(firstFrame.QpcTimestamp, clock.Frequency, options.Fps, maxQueueDepth: 4096);
        stamper.TrySubmitFrame(firstFrame, out _);

        Directory.CreateDirectory(options.OutputDirectory);
        if (savePreflightPng && PreflightPngPath is null)
        {
            // Not confirmed interactively (--yes): still keep the snapshot so the take can be reviewed for privacy.
            PreflightPngPath = Path.Combine(options.OutputDirectory, "preflight.png");
            PreflightSnapshot.SavePng(firstFrame, PreflightPngPath);
        }
        var videoPath = Path.Combine(options.OutputDirectory, options.VideoFileName);
        await encoder.StartAsync(initialWidth, initialHeight, options.Fps, videoPath, ct).ConfigureAwait(false);

        queue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(Math.Max(1, options.MaxQueueDepth))
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait,
        });
        encoderTask = Task.Run(() => EncoderLoopAsync(queue.Reader), CancellationToken.None);
        if (options.BackgroundPump)
        {
            captureTask = Task.Run(CaptureLoopAsync, CancellationToken.None);
        }

        return new CapturedFrame(firstFrame.QpcTimestamp, initialWidth, initialHeight);
    }

    async Task<RawBgraFrame> WaitForFrameAsync(CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (backend.TryCaptureFrame() is { } frame) return frame;
            if (watch.Elapsed.TotalSeconds >= options.FirstFrameTimeoutSeconds)
            {
                throw new RunnerException(
                    "STG2403",
                    $"No frame arrived from the capture target within {options.FirstFrameTimeoutSeconds:0.#}s (is the window minimized or on a disconnected display?)");
            }
            await Task.Delay(10, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Takes the newest captured frame (if any) and queues every constant-frame-rate tick that is due.</summary>
    public void PumpOnce()
    {
        lock (pumpLock)
        {
            if (stamper is null || queue is null) return;
            if (backend.TryCaptureFrame() is { } frame)
            {
                if (frame.Width != initialWidth || frame.Height != initialHeight)
                {
                    if (!resizeWarned)
                    {
                        resizeWarned = true;
                        warnings.Add(("STG0702", $"Target window resized during capture from {initialWidth}x{initialHeight} to {frame.Width}x{frame.Height}; letterboxing to initial canvas."));
                    }
                    frame = frame.LetterboxTo(initialWidth, initialHeight);
                }
                stamper.TrySubmitFrame(frame, out _);
            }

            var nowQpc = clock.T0Qpc + (long)Math.Round(clock.Now * clock.Frequency);
            foreach (var stamped in stamper.EmitFramesUpTo(nowQpc))
            {
                if (!queue.Writer.TryWrite(stamped.Frame.Pixels)) Interlocked.Increment(ref dropped);
            }
        }
    }

    async Task CaptureLoopAsync()
    {
        var token = captureLoopCts.Token;
        try
        {
            var interval = TimeSpan.FromMilliseconds(Math.Clamp(500.0 / Math.Max(1.0, options.Fps), 2, 8));
            while (!token.IsCancellationRequested && fault is null)
            {
                PumpOnce();
                await Task.Delay(interval, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            fault ??= ex;
        }
    }

    async Task EncoderLoopAsync(ChannelReader<byte[]> reader)
    {
        try
        {
            await foreach (var pixels in reader.ReadAllAsync(abortCts.Token).ConfigureAwait(false))
            {
                await encoder.WriteFrameAsync(pixels, abortCts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (abortCts.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            fault ??= ex;
            await captureLoopCts.CancelAsync().ConfigureAwait(false);
        }
    }

    public async Task StopAsync(CancellationToken ct = default)
    {
        if (stopped) return;
        stopped = true;

        // 1. Stop capturing, 2. queue the ticks that are still due, 3. let the encoder drain and finish.
        await captureLoopCts.CancelAsync().ConfigureAwait(false);
        if (captureTask is not null) await captureTask.ConfigureAwait(false);
        if (fault is null)
        {
            try { PumpOnce(); }
            catch (Exception ex) { fault ??= ex; }
        }
        queue?.Writer.TryComplete();
        if (encoderTask is not null) await encoderTask.ConfigureAwait(false);
        if (fault is null && stamper is not null)
        {
            try { await encoder.CompleteAsync(ct).ConfigureAwait(false); }
            catch (Exception ex) { fault ??= ex; }
        }

        if (fault is not null)
        {
            throw fault as RunnerException ?? new RunnerException("STG2402", $"Recording failed: {fault.Message}");
        }
        if (stamper is null) return;

        if (options.WriteFrameIndex)
        {
            var indexPath = Path.Combine(options.OutputDirectory, "frames.bin");
            using var fs = File.Create(indexPath);
            FrameIndexFile.Write(fs, stamper.IndexEntries);
        }

        CompletedVideo = new VideoInfo(
            options.VideoFileName,
            initialWidth,
            initialHeight,
            options.Fps,
            encoder.FramesWritten,
            encoder.EncoderName,
            encoder.PixelFormat,
            CursorCaptured: false);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!stopped) await StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (RunnerException)
        {
            // Already reported through StopAsync / Fault.
        }
        finally
        {
            await abortCts.CancelAsync().ConfigureAwait(false);
            captureLoopCts.Dispose();
            abortCts.Dispose();
            await encoder.DisposeAsync().ConfigureAwait(false);
            backend.Dispose();
        }
    }
}

/// <summary>A backend that knows what it captures (window or monitor), for <c>take.json</c>.</summary>
public interface IDescribedCaptureBackend
{
    CaptureInfo Describe();
}
