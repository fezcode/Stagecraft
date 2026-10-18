using System.Runtime.InteropServices;
using SkiaSharp;
using Stagecraft.Render.VideoIo;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Stagecraft.Timeline.Queries;

namespace Stagecraft.Render.Plain;

/// <summary>
/// Minimal burn-in renderer (<c>stagecraft render --plain</c>, spec 02 §10): a 2× vector arrow at
/// <see cref="TakeTimeline.CursorAt"/> and a red dot while a button is down, on each raw frame. Frames are streamed
/// (leased from the decoder) into one reused output buffer, so memory does not grow with the take.
/// </summary>
public static class PlainTakeRenderer
{
    public static async Task<int> RenderTakeAsync(
        TakeManifest manifest,
        IReadOnlyList<TakeEvent> events,
        IVideoFrameSource source,
        IRenderVideoSink sink,
        string outputPath,
        CancellationToken ct = default,
        IProgress<Compositor.RenderProgress>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(sink);

        var timeline = new TakeTimeline(events);
        var clicks = BuildClickIntervals(events, manifest.Duration);
        var fps = source.Fps > 0 ? source.Fps : (manifest.Video?.Fps ?? 60.0);
        var totalFrames = source.FrameCount > 0 ? source.FrameCount : Math.Max(1, (int)Math.Round(manifest.Duration * fps));

        await sink.StartAsync(source.Width, source.Height, fps, outputPath, ct).ConfigureAwait(false);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var output = new RawCanvasFrame(source.Width, source.Height, new byte[source.Width * source.Height * 4]);
        var handle = GCHandle.Alloc(output.BgraPixels, GCHandleType.Pinned);
        try
        {
            var info = new SKImageInfo(source.Width, source.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info, handle.AddrOfPinnedObject(), info.RowBytes)
                                ?? throw new RenderException(RenderErrorKind.Settings, "Could not create the plain render surface");
            for (var i = 0; i < totalFrames; i++)
            {
                ct.ThrowIfCancellationRequested();
                var t = i / fps;
                using (var lease = source.Lease(i))
                {
                    DrawFrame(surface.Canvas, lease.Frame, timeline.CursorAt(t), IsDown(clicks, t));
                }
                surface.Flush();
                await sink.WriteFrameAsync(output, ct).ConfigureAwait(false);
                progress?.Report(new Compositor.RenderProgress(i + 1, totalFrames, (i + 1) / Math.Max(1e-6, clock.Elapsed.TotalSeconds)));
            }
        }
        finally
        {
            handle.Free();
        }

        await sink.CompleteAsync(ct).ConfigureAwait(false);
        return totalFrames;
    }

    public static RawCanvasFrame RenderSinglePlainFrame(RawCanvasFrame rawFrame, FractionalPoint? cursor, bool isPressed)
    {
        ArgumentNullException.ThrowIfNull(rawFrame);
        var output = new RawCanvasFrame(rawFrame.Width, rawFrame.Height, new byte[rawFrame.BgraPixels.Length]);
        var handle = GCHandle.Alloc(output.BgraPixels, GCHandleType.Pinned);
        try
        {
            var info = new SKImageInfo(rawFrame.Width, rawFrame.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info, handle.AddrOfPinnedObject(), info.RowBytes)!;
            DrawFrame(surface.Canvas, rawFrame, cursor, isPressed);
            surface.Flush();
        }
        finally
        {
            handle.Free();
        }
        return output;
    }

    static void DrawFrame(SKCanvas canvas, RawCanvasFrame raw, FractionalPoint? cursor, bool isPressed)
    {
        var handle = GCHandle.Alloc(raw.BgraPixels, GCHandleType.Pinned);
        try
        {
            var info = new SKImageInfo(raw.Width, raw.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var pixmap = new SKPixmap(info, handle.AddrOfPinnedObject(), info.RowBytes);
            using var image = SKImage.FromPixels(pixmap);
            canvas.DrawImage(image, 0, 0);
        }
        finally
        {
            handle.Free();
        }

        if (cursor is not { } pos) return;
        var cx = (float)pos.X;
        var cy = (float)pos.Y;
        if (isPressed)
        {
            using var dot = new SKPaint { Color = new SKColor(239, 68, 68, 220), IsAntialias = true };
            canvas.DrawCircle(cx, cy, 10f, dot);
        }
        DrawPlainArrow(canvas, cx, cy);
    }

    static void DrawPlainArrow(SKCanvas canvas, float x, float y)
    {
        using var path = new SKPath();
        path.MoveTo(x, y);
        path.LineTo(x, y + 28f);
        path.LineTo(x + 7.5f, y + 21.5f);
        path.LineTo(x + 13f, y + 32f);
        path.LineTo(x + 17.5f, y + 29.5f);
        path.LineTo(x + 12f, y + 19f);
        path.LineTo(x + 21f, y + 19f);
        path.Close();
        using var fill = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var stroke = new SKPaint
        {
            Color = new SKColor(20, 20, 24),
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2f,
            StrokeJoin = SKStrokeJoin.Round,
        };
        canvas.DrawPath(path, fill);
        canvas.DrawPath(path, stroke);
    }

    static List<(double Down, double Up)> BuildClickIntervals(IReadOnlyList<TakeEvent> events, double fallbackEnd)
    {
        var intervals = new List<(double, double)>();
        double? down = null;
        foreach (var e in events.OrderBy(x => x.T))
        {
            if (e is PointerDownEvent d) down ??= d.T;
            else if (e is PointerUpEvent u && down is { } start)
            {
                intervals.Add((start, Math.Max(u.T, start + 0.060))); // keep quick clicks visible for 60 ms
                down = null;
            }
        }
        if (down is { } open) intervals.Add((open, Math.Max(fallbackEnd, open + 0.060)));
        return intervals;
    }

    static bool IsDown(List<(double Down, double Up)> intervals, double t)
    {
        int lo = 0, hi = intervals.Count - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >>> 1;
            if (intervals[mid].Down - 1e-6 > t) hi = mid - 1;
            else if (intervals[mid].Up + 1e-6 < t) lo = mid + 1;
            else return true;
        }
        return false;
    }
}
