using System.Runtime.InteropServices;
using SkiaSharp;
using Stagecraft.Render.VideoIo;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Stagecraft.Timeline.Queries;

namespace Stagecraft.Render.Plain;

/// <summary>
/// Minimal burn-in renderer (<c>stagecraft render --plain</c>, spec 02 §10):
/// composites a 2× vector arrow cursor at <see cref="TakeTimeline.CursorAt"/> and a red dot during active
/// <c>pointer.down</c> states onto each raw take frame.
/// </summary>
public static class PlainTakeRenderer
{
    public static async Task<int> RenderTakeAsync(
        TakeManifest manifest,
        IReadOnlyList<TakeEvent> events,
        IVideoFrameSource source,
        IRenderVideoSink sink,
        string outputPath,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(sink);

        var timeline = new TakeTimeline(events);
        var clickIntervals = BuildClickIntervals(events, manifest.Duration);
        var fps = source.Fps > 0 ? source.Fps : (manifest.Video?.Fps ?? 60.0);
        var totalFrames = source.FrameCount > 0
            ? source.FrameCount
            : Math.Max(1, (int)Math.Round(manifest.Duration * fps));

        await sink.StartAsync(source.Width, source.Height, fps, outputPath, ct).ConfigureAwait(false);

        for (var i = 0; i < totalFrames; i++)
        {
            ct.ThrowIfCancellationRequested();
            var t = i / fps;
            var rawFrame = source.GetFrameAtIndex(i);
            var cursor = timeline.CursorAt(t);
            var isPressed = IsButtonDownAt(clickIntervals, t);
            var rendered = RenderSinglePlainFrame(rawFrame, cursor, isPressed);
            await sink.WriteFrameAsync(rendered, ct).ConfigureAwait(false);
        }

        await sink.CompleteAsync(ct).ConfigureAwait(false);
        return totalFrames;
    }

    public static RawCanvasFrame RenderSinglePlainFrame(RawCanvasFrame rawFrame, FractionalPoint? cursor, bool isPressed)
    {
        ArgumentNullException.ThrowIfNull(rawFrame);
        var info = new SKImageInfo(rawFrame.Width, rawFrame.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;

        using (var bgBmp = new SKBitmap(info))
        {
            Marshal.Copy(rawFrame.BgraPixels, 0, bgBmp.GetPixels(), rawFrame.BgraPixels.Length);
            canvas.DrawBitmap(bgBmp, 0, 0);
        }

        if (cursor is { } pos)
        {
            var cx = (float)pos.X;
            var cy = (float)pos.Y;

            if (isPressed)
            {
                using var dotFill = new SKPaint
                {
                    Color = new SKColor(239, 68, 68, 220), // red click indicator
                    IsAntialias = true,
                    Style = SKPaintStyle.Fill,
                };
                canvas.DrawCircle(cx, cy, 10f, dotFill);
            }

            DrawPlainArrow(canvas, cx, cy);
        }

        using var snapshot = surface.Snapshot();
        var outBytes = new byte[rawFrame.Width * rawFrame.Height * 4];
        var gc = GCHandle.Alloc(outBytes, GCHandleType.Pinned);
        try
        {
            snapshot.ReadPixels(info, gc.AddrOfPinnedObject(), rawFrame.Width * 4, 0, 0);
        }
        finally
        {
            gc.Free();
        }

        return new RawCanvasFrame(rawFrame.Width, rawFrame.Height, outBytes);
    }

    static void DrawPlainArrow(SKCanvas canvas, float x, float y)
    {
        // 2x crisp vector arrow cursor with tip at (x, y)
        using var path = new SKPath();
        path.MoveTo(x, y);
        path.LineTo(x, y + 28f);
        path.LineTo(x + 7.5f, y + 21.5f);
        path.LineTo(x + 13f, y + 32f);
        path.LineTo(x + 17.5f, y + 29.5f);
        path.LineTo(x + 12f, y + 19f);
        path.LineTo(x + 21f, y + 19f);
        path.Close();

        using var fill = new SKPaint
        {
            Color = SKColors.White,
            IsAntialias = true,
            Style = SKPaintStyle.Fill,
        };
        using var stroke = new SKPaint
        {
            Color = new SKColor(20, 20, 24, 255),
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2f,
            StrokeJoin = SKStrokeJoin.Round,
        };

        canvas.DrawPath(path, fill);
        canvas.DrawPath(path, stroke);
    }

    static List<(double DownT, double UpT)> BuildClickIntervals(IReadOnlyList<TakeEvent> events, double fallbackEnd)
    {
        var intervals = new List<(double DownT, double UpT)>();
        double? activeDown = null;
        foreach (var e in events.OrderBy(x => x.T))
        {
            if (e is PointerDownEvent down)
            {
                activeDown ??= down.T;
            }
            else if (e is PointerUpEvent up && activeDown is { } d)
            {
                // Keep click dot visible for at least 60 ms so quick clicks show clearly
                intervals.Add((d, Math.Max(up.T, d + 0.060)));
                activeDown = null;
            }
        }
        if (activeDown is { } unclosed)
        {
            intervals.Add((unclosed, Math.Max(fallbackEnd, unclosed + 0.060)));
        }
        return intervals;
    }

    static bool IsButtonDownAt(List<(double DownT, double UpT)> intervals, double t)
    {
        foreach (var (downT, upT) in intervals)
        {
            if (t >= downT - 1e-6 && t <= upT + 1e-6) return true;
        }
        return false;
    }
}
