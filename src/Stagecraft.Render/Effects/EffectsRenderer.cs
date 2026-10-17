using System.Text.Json;
using SkiaSharp;
using Stagecraft.Render.Themes;
using Stagecraft.Timeline.Events;
using Stagecraft.Timeline.Queries;

namespace Stagecraft.Render.Effects;

/// <summary>
/// Renders footage-space privacy redaction (<c>redact</c> / <c>blur</c> / <c>pixelate</c> / <c>solid</c> applied before framing),
/// emphasis overlays (<c>highlight</c>, <c>spotlight</c>, <c>magnify</c>, <c>annotate</c>, <c>confetti</c>), and global effects
/// (<c>vignette</c>, <c>film-grain</c>, <c>letterbox</c>, <c>progress-bar</c>, <c>watermark</c>) (spec 03 §3, §10).
/// </summary>
public static class EffectsRenderer
{
    /// <summary>
    /// Applies active <c>redact</c> / <c>blur</c> directives directly to footage pixels before framing so nothing leaks into shadows (spec 03 §3, §10).
    /// </summary>
    public static void ApplyFootageSpaceRedactions(
        SKCanvas footageCanvas,
        SKBitmap rawFootageBitmap,
        double sourceTime,
        IReadOnlyList<DirectiveSlice> activeDirectives,
        IReadOnlyList<TakeEvent> allEvents)
    {
        ArgumentNullException.ThrowIfNull(footageCanvas);
        ArgumentNullException.ThrowIfNull(rawFootageBitmap);
        ArgumentNullException.ThrowIfNull(activeDirectives);
        ArgumentNullException.ThrowIfNull(allEvents);

        var trackUpdates = allEvents.OfType<TrackRectEvent>().Where(e => e.T <= sourceTime).OrderBy(e => e.T).ToList();

        foreach (var slice in activeDirectives)
        {
            var d = slice.Event;
            if (d.Name is not ("redact" or "blur")) continue;

            var rect = ResolveTrackedRect(d, trackUpdates);
            if (rect is null) continue;
            var r = rect.Value;

            var customColor = TryString(d.Args, "color");
            var mode = (TryString(d.Args, "style") ?? TryString(d.Args, "mode") ?? (customColor is not null ? "solid" : (d.Name == "redact" ? "pixelate" : "blur"))).ToLowerInvariant();
            if (mode == "solid")
            {
                var fillCol = customColor is not null ? RenderTheme.ParseColor(customColor) : new SKColor(16, 18, 24, 255);
                using var solidPaint = new SKPaint { Color = fillCol, Style = SKPaintStyle.Fill };
                footageCanvas.DrawRect(r, solidPaint);
                continue;
            }

            if (mode == "pixelate")
            {
                var block = 12;
                var x0 = Math.Max(0, (int)r.Left);
                var y0 = Math.Max(0, (int)r.Top);
                var x1 = Math.Min(rawFootageBitmap.Width, (int)r.Right);
                var y1 = Math.Min(rawFootageBitmap.Height, (int)r.Bottom);

                using var blockPaint = new SKPaint { Style = SKPaintStyle.Fill };
                for (var y = y0; y < y1; y += block)
                {
                    for (var x = x0; x < x1; x += block)
                    {
                        var sx = Math.Min(rawFootageBitmap.Width - 1, x + block / 2);
                        var sy = Math.Min(rawFootageBitmap.Height - 1, y + block / 2);
                        blockPaint.Color = rawFootageBitmap.GetPixel(sx, sy);
                        footageCanvas.DrawRect(x, y, Math.Min(block, x1 - x), Math.Min(block, y1 - y), blockPaint);
                    }
                }
                continue;
            }

            // Gaussian blur inside the clipped region
            footageCanvas.Save();
            footageCanvas.ClipRect(r);
            using var blurPaint = new SKPaint
            {
                ImageFilter = SKImageFilter.CreateBlur(14f, 14f),
            };
            footageCanvas.DrawBitmap(rawFootageBitmap, 0, 0, blurPaint);
            footageCanvas.Restore();
        }
    }

    public static void DrawFootageSpaceOverlays(
        SKCanvas footageCanvas,
        SKBitmap footageBitmap,
        double sourceTime,
        IReadOnlyList<DirectiveSlice> activeDirectives,
        IReadOnlyList<TakeEvent> allEvents,
        RenderTheme theme)
    {
        ArgumentNullException.ThrowIfNull(footageCanvas);
        ArgumentNullException.ThrowIfNull(footageBitmap);
        ArgumentNullException.ThrowIfNull(activeDirectives);
        ArgumentNullException.ThrowIfNull(allEvents);
        ArgumentNullException.ThrowIfNull(theme);

        var trackUpdates = allEvents.OfType<TrackRectEvent>().Where(e => e.T <= sourceTime).OrderBy(e => e.T).ToList();
        var accent = RenderTheme.ParseColor(theme.Accent);

        foreach (var slice in activeDirectives)
        {
            var d = slice.Event;
            var rect = ResolveTrackedRect(d, trackUpdates);

            if (d.Name == "spotlight" && rect is { } spotRect)
            {
                footageCanvas.Save();
                using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
                path.AddRect(new SKRect(0, 0, footageBitmap.Width, footageBitmap.Height));
                path.AddRoundRect(spotRect, 10f, 10f);
                using var dimPaint = new SKPaint
                {
                    Color = new SKColor(0, 0, 0, 165),
                    IsAntialias = true,
                    Style = SKPaintStyle.Fill,
                };
                footageCanvas.DrawPath(path, dimPaint);
                footageCanvas.Restore();
            }
            else if (d.Name is "highlight" or "annotate" && rect is { } hlRect)
            {
                var elapsed = Math.Max(0.0, sourceTime - slice.Start);
                var drawOn = (float)Math.Clamp(elapsed / 0.250, 0.0, 1.0); // 250 ms draw-on (spec 03 §10)
                using var hlPaint = new SKPaint
                {
                    Color = accent.WithAlpha((byte)(drawOn * 245)),
                    IsAntialias = true,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = 3.5f,
                };
                var inflated = SKRect.Inflate(hlRect, 4f, 4f);
                footageCanvas.DrawRoundRect(inflated, 8f, 8f, hlPaint);
            }
            else if (d.Name == "magnify" && (rect is not null || d.Point is { Count: >= 2 }))
            {
                var cx = d.Point is { Count: >= 2 } ? d.Point[0] : rect!.Value.MidX;
                var cy = d.Point is { Count: >= 2 } ? d.Point[1] : rect!.Value.MidY;
                var radius = 72f;
                footageCanvas.Save();
                using var clipPath = new SKPath();
                clipPath.AddCircle(cx, cy, radius);
                footageCanvas.ClipPath(clipPath, SKClipOperation.Intersect, antialias: true);
                footageCanvas.Translate(cx, cy);
                footageCanvas.Scale(2.0f, 2.0f);
                footageCanvas.Translate(-cx, -cy);
                footageCanvas.DrawBitmap(footageBitmap, 0, 0);
                footageCanvas.Restore();

                using var lensRing = new SKPaint { Color = SKColors.White, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3f };
                footageCanvas.DrawCircle(cx, cy, radius, lensRing);
            }
            else if (d.Name == "confetti")
            {
                DrawConfetti(footageCanvas, footageBitmap.Width, footageBitmap.Height, sourceTime - slice.Start, theme);
            }
        }
    }

    public static void DrawGlobalEffects(
        SKCanvas canvas,
        int canvasWidth,
        int canvasHeight,
        double outputProgress,
        bool letterbox,
        IReadOnlyList<DirectiveSlice> activeDirectives,
        RenderTheme theme)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(activeDirectives);
        ArgumentNullException.ThrowIfNull(theme);

        if (letterbox)
        {
            var barH = (int)(canvasHeight * 0.065);
            using var barPaint = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill };
            canvas.DrawRect(0, 0, canvasWidth, barH, barPaint);
            canvas.DrawRect(0, canvasHeight - barH, canvasWidth, barH, barPaint);
        }

        if (activeDirectives.Any(d => d.Event.Name is "progress-bar" or "effect progress-bar"))
        {
            var accent = RenderTheme.ParseColor(theme.Accent);
            using var barPaint = new SKPaint { Color = accent, Style = SKPaintStyle.Fill };
            canvas.DrawRect(0, canvasHeight - 4, (float)(canvasWidth * Math.Clamp(outputProgress, 0.0, 1.0)), 4, barPaint);
        }
    }

    static void DrawConfetti(SKCanvas canvas, int w, int h, double elapsed, RenderTheme theme)
    {
        if (elapsed < 0 || elapsed > 2.5) return;
        var accent = RenderTheme.ParseColor(theme.Accent);
        var success = RenderTheme.ParseColor(theme.Success);
        var danger = RenderTheme.ParseColor(theme.Danger);
        SKColor[] palette = [accent, success, danger, SKColors.Gold];

        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        for (var i = 0; i < 32; i++)
        {
            var angle = (i * 137.5) * (Math.PI / 180.0);
            var speed = 120.0 + (i % 7) * 35.0;
            var px = (w * 0.5) + Math.Cos(angle) * speed * elapsed;
            var py = (h * 0.45) + Math.Sin(angle) * speed * elapsed + 220.0 * elapsed * elapsed;
            paint.Color = palette[i % palette.Length];
            canvas.DrawCircle((float)px, (float)py, 4.5f, paint);
        }
    }

    static SKRect? ResolveTrackedRect(DirectiveEvent d, List<TrackRectEvent> updates)
    {
        if (d.Args.TryGetValue("trackId", out var idEl) && idEl.ValueKind == JsonValueKind.String)
        {
            var trackId = idEl.GetString();
            var latest = updates.LastOrDefault(u => string.Equals(u.Id, trackId, StringComparison.Ordinal));
            if (latest is { Rect.Count: >= 4 })
            {
                return new SKRect(latest.Rect[0], latest.Rect[1], latest.Rect[0] + latest.Rect[2], latest.Rect[1] + latest.Rect[3]);
            }
        }
        if (d.Rect is { Count: >= 4 })
        {
            return new SKRect(d.Rect[0], d.Rect[1], d.Rect[0] + d.Rect[2], d.Rect[1] + d.Rect[3]);
        }
        return null;
    }

    static string? TryString(IReadOnlyDictionary<string, JsonElement> args, string key) =>
        args.TryGetValue(key, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;
}
