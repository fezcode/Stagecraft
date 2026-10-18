using System.Collections.Concurrent;
using System.Diagnostics;
using Stagecraft.Render.Directives;
using Stagecraft.Render.VideoIo;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Render.Compositor;

/// <summary>Progress of a full render: frames written so far and the measured render speed.</summary>
public sealed record RenderProgress(int Frame, int Frames, double FramesPerSecond);

public sealed partial class FrameCompositor
{
    /// <summary>Frames a full render writes.</summary>
    public int TotalFrames => Math.Max(1, (int)Math.Ceiling(Edl.TotalOutputDuration * Fps - 1e-6));

    /// <summary>Workers used for full renders (cores − 1, max 8, at most what ~1 GB of frame buffers allows).</summary>
    public int WorkerCount
    {
        get
        {
            if (settings.Workers is { } w) return Math.Max(1, w);
            var frameBytes = (long)CanvasWidth * CanvasHeight * 4 * 4; // output + two transition surfaces + slack
            var byMemory = (int)Math.Max(1, 1_000_000_000L / Math.Max(1, frameBytes));
            return Math.Clamp(Math.Min(Environment.ProcessorCount - 1, byMemory), 1, 8);
        }
    }

    /// <summary>
    /// Renders the whole output: frames are rendered on <see cref="WorkerCount"/> workers (a pure function of time, so
    /// order does not matter) and handed to the sink strictly in order; buffers are pooled. Then writes the poster
    /// PNG and <c>chapters.txt</c> next to the output, and returns the report.
    /// </summary>
    public async Task<RenderReport> RenderFullVideoAsync(
        IRenderVideoSink sink,
        string takePath,
        string outputPath,
        bool writePosterAndChapters = true,
        CancellationToken ct = default,
        IProgress<RenderProgress>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var clock = Stopwatch.StartNew();
        var totalFrames = TotalFrames;
        sink.Configure(new RenderOutputOptions { Chapters = Edl.Chapters, DurationSeconds = Edl.TotalOutputDuration, Codec = settings.Codec });
        await sink.StartAsync(CanvasWidth, CanvasHeight, Fps, outputPath, ct).ConfigureAwait(false);

        var workers = WorkerCount;
        var inFlight = workers * 2;
        var buffers = new ConcurrentBag<RawCanvasFrame>();
        var pool = new ConcurrentBag<RenderWorker>();
        var all = new ConcurrentBag<RenderWorker>();
        using var gate = new SemaphoreSlim(workers);
        var pending = new Queue<Task<RawCanvasFrame>>();
        try
        {
            for (var i = 0; i < totalFrames; i++)
            {
                ct.ThrowIfCancellationRequested();
                if (pending.Count >= inFlight) await WriteNext().ConfigureAwait(false);
                var frameIndex = i;
                pending.Enqueue(Task.Run(async () =>
                {
                    await gate.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        if (!pool.TryTake(out var worker))
                        {
                            worker = new RenderWorker(CanvasWidth, CanvasHeight, source.Width, source.Height);
                            all.Add(worker);
                        }
                        if (!buffers.TryTake(out var buffer)) buffer = new RawCanvasFrame(CanvasWidth, CanvasHeight, new byte[CanvasWidth * CanvasHeight * 4]);
                        RenderInto(frameIndex / Fps, buffer, worker);
                        pool.Add(worker);
                        return buffer;
                    }
                    finally
                    {
                        gate.Release();
                    }
                }, ct));
            }
            while (pending.Count > 0) await WriteNext().ConfigureAwait(false);
            await sink.CompleteAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            foreach (var task in pending)
            {
                try
                {
                    await task.ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // the first failure is the one reported
                }
            }
            throw;
        }
        finally
        {
            foreach (var w in all) w.Dispose();
        }
        var renderSeconds = clock.Elapsed.TotalSeconds;

        async Task WriteNext()
        {
            var frame = await pending.Dequeue().ConfigureAwait(false);
            await sink.WriteFrameAsync(frame, ct).ConfigureAwait(false);
            buffers.Add(frame);
            var written = sink.FramesWritten;
            progress?.Report(new RenderProgress(written, totalFrames, written / Math.Max(1e-6, clock.Elapsed.TotalSeconds)));
        }

        var warnings = new List<string>();
        warnings.AddRange(manifest.Warnings);
        warnings.AddRange(script.Warnings);
        warnings.AddRange(directives.Warnings);
        warnings.AddRange(index.Warnings.Where(w => w.Code == "STG2106").Select(w => $"{w.Code}: {w.Message}"));
        string? posterPath = null;
        string? chaptersPath = null;
        var outDir = Path.GetDirectoryName(Path.GetFullPath(outputPath)) ?? takePath;
        if (writePosterAndChapters)
        {
            var stem = Path.GetFileNameWithoutExtension(outputPath);
            try
            {
                posterPath = Path.Combine(outDir, stem + ".poster.png");
                FfmpegRenderVideoSink.SaveFramePng(RenderAtOutputTime(Edl.PosterOutputTime), posterPath);
                if (Edl.Chapters.Count > 0)
                {
                    chaptersPath = Path.Combine(outDir, stem + ".chapters.txt");
                    RenderReport.SaveYouTubeChapters(chaptersPath, Edl.Chapters);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                warnings.Add($"Could not write the poster or chapters next to '{outputPath}': {ex.Message}");
            }
        }
        if (IsGif && File.Exists(outputPath) && new FileInfo(outputPath).Length > 8L * 1024 * 1024)
        {
            warnings.Add($"The GIF is {new FileInfo(outputPath).Length / 1048576.0:0.0} MB (over 8 MB): shorten it, use --size 800x… or the docs-gif preset");
        }

        return new RenderReport
        {
            TakePath = takePath,
            OutputPath = outputPath,
            Preset = Preset.Name,
            Theme = Theme.Name,
            CanvasWidth = CanvasWidth,
            CanvasHeight = CanvasHeight,
            Fps = Fps,
            FramesRendered = totalFrames,
            OutputDurationSeconds = Math.Round(Edl.TotalOutputDuration, 3),
            RenderSeconds = Math.Round(renderSeconds, 3),
            RenderFramesPerSecond = Math.Round(totalFrames / Math.Max(1e-6, renderSeconds), 1),
            Workers = workers,
            PosterPath = posterPath,
            ChaptersPath = chaptersPath,
            Chapters = Edl.Chapters,
            SensitiveRegions = [.. directives.Regions.Where(r => r.Kind is RegionKind.Redact or RegionKind.Blur)
                .Select(r => new SensitiveRegionRecord(r.Kind == RegionKind.Redact ? "redact" : "blur", Math.Round(r.T, 3), Math.Round(r.End, 3), Redacted: true)
                {
                    Sensitive = r.Sensitive,
                    Style = r.Kind == RegionKind.Blur ? "blur" : r.Style ?? "blur",
                    Samples = r.Track.SampleCount,
                })],
            LateStepsCount = index.Events.OfType<StepEndEvent>().Count(s => string.Equals(s.Status, "late", StringComparison.OrdinalIgnoreCase)),
            Warnings = warnings,
        };
    }
}
