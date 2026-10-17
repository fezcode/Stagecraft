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
    int MaxQueueDepth = 30);

/// <summary>
/// Coordinates <see cref="IFrameCaptureBackend"/>, <see cref="FrameStamper"/>, and <see cref="IVideoEncoder"/>
/// to produce a constant-frame-rate <c>raw.mkv</c> and optional <c>frames.bin</c> on the take QPC clock (spec 02 §3, §4, §5.6).
/// </summary>
public sealed class CaptureSession(
    IFrameCaptureBackend backend,
    IVideoEncoder encoder,
    ITakeClock clock,
    CaptureSessionOptions options,
    bool savePreflightPng = false) : ICaptureSource
{
    readonly List<(string Code, string Message)> warnings = [];
    FrameStamper? stamper;
    int initialWidth;
    int initialHeight;
    bool resizeWarned;
    bool stopped;
    CancellationTokenSource? pumpCts;
    Task? pumpTask;

    public PixelRect CaptureBounds => backend.CaptureBounds;

    public VideoInfo? CompletedVideo { get; private set; }

    public int DroppedFrames => stamper?.DroppedFrames ?? 0;

    public IReadOnlyList<(string Code, string Message)> CaptureWarnings => warnings;

    public string? PreflightPngPath { get; private set; }

    public async Task<CapturedFrame> StartAndWaitFirstFrameAsync(CancellationToken ct = default)
    {
        RawBgraFrame? firstFrame = null;
        for (var attempt = 0; attempt < 100; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            firstFrame = backend.TryCaptureFrame();
            if (firstFrame is not null)
            {
                break;
            }
            await Task.Delay(10, ct).ConfigureAwait(false);
        }

        if (firstFrame is null)
        {
            throw new RunnerException("STG2403", "Timed out waiting for the first captured frame from the target.");
        }

        initialWidth = firstFrame.Width;
        initialHeight = firstFrame.Height;
        stamper = new FrameStamper(firstFrame.QpcTimestamp, clock.Frequency, options.Fps, options.MaxQueueDepth);
        stamper.TrySubmitFrame(firstFrame, out _);

        Directory.CreateDirectory(options.OutputDirectory);
        if (savePreflightPng)
        {
            var preflightPath = Path.Combine(options.OutputDirectory, "preflight.png");
            PreflightSnapshot.SavePng(firstFrame, preflightPath);
            PreflightPngPath = preflightPath;
        }

        var videoPath = Path.Combine(options.OutputDirectory, options.VideoFileName);
        await encoder.StartAsync(initialWidth, initialHeight, options.Fps, videoPath, ct).ConfigureAwait(false);

        // Start a background pump only when running against a real-time clock (QpcTakeClock)
        if (clock is QpcTakeClock)
        {
            pumpCts = new CancellationTokenSource();
            pumpTask = Task.Run(() => BackgroundPumpLoopAsync(pumpCts.Token), CancellationToken.None);
        }

        return new CapturedFrame(firstFrame.QpcTimestamp, initialWidth, initialHeight);
    }

    /// <summary>Polls one frame from the capture backend and submits it to the stamper (handling mid-take resizes).</summary>
    public void PumpOnce()
    {
        if (stamper is null || stopped)
        {
            return;
        }

        var frame = backend.TryCaptureFrame();
        if (frame is not null)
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
    }

    async Task FlushTicksAsync(CancellationToken ct)
    {
        if (stamper is null)
        {
            return;
        }

        var currentQpc = clock.T0Qpc + (long)Math.Round(clock.Now * clock.Frequency);
        var readyFrames = stamper.EmitFramesUpTo(currentQpc);
        foreach (var stamped in readyFrames)
        {
            await encoder.WriteFrameAsync(stamped.Frame.Pixels, ct).ConfigureAwait(false);
        }
    }

    async Task BackgroundPumpLoopAsync(CancellationToken token)
    {
        var intervalMs = Math.Max(4, (int)Math.Floor(1000.0 / Math.Max(1.0, options.Fps * 2)));
        while (!token.IsCancellationRequested)
        {
            try
            {
                PumpOnce();
                await FlushTicksAsync(token).ConfigureAwait(false);
                await Task.Delay(intervalMs, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                break;
            }
        }
    }

    public async Task StopAsync(CancellationToken ct = default)
    {
        if (stopped)
        {
            return;
        }
        stopped = true;

        if (pumpCts is not null)
        {
            await pumpCts.CancelAsync().ConfigureAwait(false);
            if (pumpTask is not null)
            {
                try { await pumpTask.ConfigureAwait(false); } catch { /* ignore */ }
            }
            pumpCts.Dispose();
            pumpCts = null;
        }

        await FlushTicksAsync(ct).ConfigureAwait(false);
        await encoder.CompleteAsync(ct).ConfigureAwait(false);

        if (options.WriteFrameIndex && stamper is not null)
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
            await StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            await encoder.DisposeAsync().ConfigureAwait(false);
            backend.Dispose();
        }
    }
}
