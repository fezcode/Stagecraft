using System.Globalization;
using System.Runtime.InteropServices;
using SkiaSharp;
using Stagecraft.Render;
using Stagecraft.Render.Compositor;
using Stagecraft.Render.Themes;
using Stagecraft.Render.VideoIo;
using Stagecraft.Slides.Rendering;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Studio.ViewModels;

/// <summary>
/// Live preview view model (spec 05 §4.5):
/// renders frames at the playhead using <see cref="FrameCompositor"/> and <see cref="SlideCompositor"/>
/// (half-res while scrubbing, full-res when paused), with an LRU frame cache, safe-area / resolved-rect / cursor-path overlays,
/// and side-by-side A/B preset comparison.
/// </summary>
public sealed class PreviewViewModel : ObservableObject
{
    readonly Dictionary<string, RawCanvasFrame> frameCache = new(StringComparer.Ordinal);
    readonly LinkedList<string> lruOrder = new();
    const int MaxCacheEntries = 48;

    TakeManifest? manifest;
    IReadOnlyList<TakeEvent> events = [];
    IVideoFrameSource? frameSource;
    string presetName = "screen-studio";
    string? comparePresetName;
    bool isScrubbing;
    bool showSafeAreas;
    bool showResolvedTargetRects;
    bool showCursorPath;
    double lastRenderedTimeSeconds;
    int cacheHits;
    int cacheMisses;

    public string PresetName
    {
        get => presetName;
        set
        {
            if (SetProperty(ref presetName, value))
            {
                InvalidateCache();
            }
        }
    }

    public string? ComparePresetName
    {
        get => comparePresetName;
        set
        {
            if (SetProperty(ref comparePresetName, value))
            {
                InvalidateCache();
            }
        }
    }

    public bool IsScrubbing
    {
        get => isScrubbing;
        set => SetProperty(ref isScrubbing, value);
    }

    public bool ShowSafeAreas
    {
        get => showSafeAreas;
        set => SetProperty(ref showSafeAreas, value);
    }

    public bool ShowResolvedTargetRects
    {
        get => showResolvedTargetRects;
        set => SetProperty(ref showResolvedTargetRects, value);
    }

    public bool ShowCursorPath
    {
        get => showCursorPath;
        set => SetProperty(ref showCursorPath, value);
    }

    public double LastRenderedTimeSeconds => lastRenderedTimeSeconds;
    public int CacheHits => cacheHits;
    public int CacheMisses => cacheMisses;

    public void AttachTake(TakeManifest takeManifest, IReadOnlyList<TakeEvent> takeEvents, IVideoFrameSource source)
    {
        ArgumentNullException.ThrowIfNull(takeManifest);
        ArgumentNullException.ThrowIfNull(takeEvents);
        ArgumentNullException.ThrowIfNull(source);
        manifest = takeManifest;
        events = takeEvents;
        frameSource = source;
        InvalidateCache();
    }

    string? lastSyncedScriptText;

    public void SyncFromScript(EditorViewModel editor, TimelineViewModel timeline)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(timeline);
        if (manifest is not null) return; // Keep real take if attached
        if (string.Equals(lastSyncedScriptText, editor.Text, StringComparison.Ordinal) && events.Count > 0)
        {
            return;
        }
        lastSyncedScriptText = editor.Text;

        var synthEvents = new List<TakeEvent>();

        // 1. Emit slide directives from the checked script so EdlTimeline inserts animated Hero Slides
        if (editor.LastCheckResult?.Script is { } script)
        {
            var slides = Stagecraft.Slides.Model.SlideParser.ExtractSlidesFromScript(script);
            foreach (var slide in slides)
            {
                var args = new Dictionary<string, System.Text.Json.JsonElement>
                {
                    ["layout"] = System.Text.Json.JsonSerializer.SerializeToElement(slide.Layout),
                };
                foreach (var el in slide.Elements)
                {
                    if (!string.IsNullOrEmpty(el.Text))
                    {
                        args[el.Verb] = System.Text.Json.JsonSerializer.SerializeToElement(el.Text);
                    }
                    else if (el.Items.Count > 0)
                    {
                        args["bullets"] = System.Text.Json.JsonSerializer.SerializeToElement(el.Items);
                    }
                }
                synthEvents.Add(new DirectiveEvent
                {
                    T = 0.0,
                    Name = "slide",
                    Duration = slide.DurationSeconds,
                    Args = args,
                });
            }
        }

        // 2. Smooth 60 Hz pointer trajectory across the simulated app window (sidebar tab -> center pane drop target)
        const double dragStart = 0.25;
        const double dragEnd = 1.45;
        for (var t = 0.0; t <= 4.0; t += 1.0 / 60.0)
        {
            double x;
            double y;
            if (t < dragStart)
            {
                x = 105;
                y = 148;
            }
            else if (t <= dragEnd)
            {
                var u = (t - dragStart) / (dragEnd - dragStart);
                var s = u * u * (3.0 - 2.0 * u); // smoothstep
                var arc = Math.Sin(u * Math.PI) * -38.0;
                x = 105 + (460 - 105) * s;
                y = 148 + (265 - 148) * s + arc;
            }
            else if (t <= 2.4)
            {
                var u = (t - dragEnd) / (2.4 - dragEnd);
                var s = u * u * (3.0 - 2.0 * u);
                x = 460 + (580 - 460) * s;
                y = 265 + (195 - 265) * s;
            }
            else
            {
                x = 580;
                y = 195;
            }

            synthEvents.Add(new PointerMoveEvent
            {
                T = Math.Round(t, 4),
                X = (int)Math.Round(x),
                Y = (int)Math.Round(y),
                Sx = (int)Math.Round(x),
                Sy = (int)Math.Round(y),
            });
        }

        synthEvents.Add(new PointerDownEvent { T = dragStart, X = 105, Y = 148, Button = "left" });
        synthEvents.Add(new PointerUpEvent { T = dragEnd, X = 460, Y = 265, Button = "left" });
        synthEvents.Add(new PointerDownEvent { T = 2.42, X = 580, Y = 195, Button = "left" });
        synthEvents.Add(new PointerUpEvent { T = 2.50, X = 580, Y = 195, Button = "left" });

        // 3. Map render directives (caption, zoom) into source time (offsetting by any leading slide duration)
        var slideOffset = synthEvents.OfType<DirectiveEvent>().Where(d => d.Name == "slide").Sum(d => d.Duration ?? 0.0);
        foreach (var block in timeline.Blocks)
        {
            var srcStart = Math.Max(0.0, block.StartSeconds - slideOffset);
            var dur = Math.Max(0.25, block.EndSeconds - block.StartSeconds);

            if (string.Equals(block.Verb, "caption", StringComparison.OrdinalIgnoreCase))
            {
                var text = ExtractQuotedString(block.Label) ?? block.Label;
                synthEvents.Add(new DirectiveEvent
                {
                    T = srcStart,
                    Name = "caption",
                    Duration = dur,
                    Args = new Dictionary<string, System.Text.Json.JsonElement>
                    {
                        ["text"] = System.Text.Json.JsonSerializer.SerializeToElement(text),
                        ["position"] = System.Text.Json.JsonSerializer.SerializeToElement("bottom"),
                    },
                });
            }
            else if (string.Equals(block.Verb, "zoom to", StringComparison.OrdinalIgnoreCase))
            {
                synthEvents.Add(new DirectiveEvent
                {
                    T = srcStart,
                    Name = "zoom to",
                    Duration = dur,
                    Args = new Dictionary<string, System.Text.Json.JsonElement>
                    {
                        ["factor"] = System.Text.Json.JsonSerializer.SerializeToElement(1.6),
                        ["x"] = System.Text.Json.JsonSerializer.SerializeToElement(460.0),
                        ["y"] = System.Text.Json.JsonSerializer.SerializeToElement(265.0),
                    },
                });
            }
            else if (string.Equals(block.Verb, "zoom out", StringComparison.OrdinalIgnoreCase))
            {
                synthEvents.Add(new DirectiveEvent
                {
                    T = srcStart,
                    Name = "zoom out",
                    Duration = dur,
                    Args = new Dictionary<string, System.Text.Json.JsonElement>(),
                });
            }
        }

        events = synthEvents.OrderBy(e => e.T).ToList();
        InvalidateCache();
    }

    static string? ExtractQuotedString(string input)
    {
        var first = input.IndexOf('"', StringComparison.Ordinal);
        if (first < 0) return null;
        var last = input.LastIndexOf('"');
        return last > first ? input[(first + 1)..last] : null;
    }

    public void InvalidateCache()
    {
        frameCache.Clear();
        lruOrder.Clear();
    }

    public RawCanvasFrame RenderFrameAt(double outputTimeSeconds)
    {
        lastRenderedTimeSeconds = Math.Max(0.0, outputTimeSeconds);
        OnPropertyChanged(nameof(LastRenderedTimeSeconds));

        var activeManifest = manifest ?? CreateDefaultPreviewManifest();
        var activeSource = frameSource ?? new SyntheticPreviewFrameSource(960, 540);
        var draft = isScrubbing;
        var quantizedTime = Math.Round(lastRenderedTimeSeconds * 60.0) / 60.0;

        var cacheKey = string.Create(
            CultureInfo.InvariantCulture,
            $"{presetName}|{comparePresetName ?? ""}|{draft}|{showSafeAreas}|{showResolvedTargetRects}|{showCursorPath}|{quantizedTime:0.0000}");

        if (frameCache.TryGetValue(cacheKey, out var cached))
        {
            cacheHits++;
            return cached;
        }

        cacheMisses++;
        var compositor = new FrameCompositor(
            activeManifest,
            events,
            activeSource,
            new RenderSettings
            {
                PresetName = presetName,
                Draft = draft,
                SlideRenderer = SlideCompositor.RenderSlideDirective,
            });

        var baseFrame = compositor.RenderAtOutputTime(quantizedTime);

        if (!string.IsNullOrWhiteSpace(comparePresetName))
        {
            var compB = new FrameCompositor(
                activeManifest,
                events,
                activeSource,
                new RenderSettings
                {
                    PresetName = comparePresetName,
                    Draft = draft,
                    SlideRenderer = SlideCompositor.RenderSlideDirective,
                });
            var rightFrame = compB.RenderAtOutputTime(quantizedTime);
            baseFrame = MergeSideBySide(baseFrame, rightFrame);
        }

        if (showSafeAreas || showResolvedTargetRects || showCursorPath)
        {
            baseFrame = DrawDiagnosticOverlays(baseFrame, compositor, quantizedTime);
        }

        StoreInCache(cacheKey, baseFrame);
        return baseFrame;
    }

    static RawCanvasFrame MergeSideBySide(RawCanvasFrame left, RawCanvasFrame right)
    {
        var w = left.Width;
        var h = left.Height;
        var merged = left.CopyPixels();
        var splitX = w / 2;
        for (var y = 0; y < h; y++)
        {
            var rowOffset = y * w * 4;
            var startByte = rowOffset + splitX * 4;
            var len = (w - splitX) * 4;
            if (startByte + len <= right.BgraPixels.Length && startByte + len <= merged.BgraPixels.Length)
            {
                Buffer.BlockCopy(right.BgraPixels, startByte, merged.BgraPixels, startByte, len);
            }
        }
        return merged;
    }

    RawCanvasFrame DrawDiagnosticOverlays(RawCanvasFrame frame, FrameCompositor compositor, double outputTime)
    {
        var info = new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var bmp = new SKBitmap(info);
        Marshal.Copy(frame.BgraPixels, 0, bmp.GetPixels(), frame.BgraPixels.Length);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        canvas.DrawBitmap(bmp, 0, 0);

        if (showSafeAreas)
        {
            using var safePaint = new SKPaint
            {
                Color = new SKColor(56, 189, 248, 160),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.5f,
                IsAntialias = true,
            };
            var mx = frame.Width * 0.05f;
            var my = frame.Height * 0.05f;
            canvas.DrawRect(new SKRect(mx, my, frame.Width - mx, frame.Height - my), safePaint);
        }

        if (showResolvedTargetRects)
        {
            using var rectPaint = new SKPaint
            {
                Color = new SKColor(34, 197, 94, 210),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 2f,
                IsAntialias = true,
            };
            foreach (var tr in events.OfType<TargetResolvedEvent>())
            {
                if (tr.Rect is { Count: >= 4 })
                {
                    canvas.DrawRect(new SKRect(tr.Rect[0], tr.Rect[1], tr.Rect[0] + tr.Rect[2], tr.Rect[1] + tr.Rect[3]), rectPaint);
                }
            }
        }

        if (showCursorPath)
        {
            using var pathPaint = new SKPaint
            {
                Color = new SKColor(244, 114, 182, 190),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 2f,
                IsAntialias = true,
            };
            using var skPath = new SKPath();
            var first = true;
            for (var t = 0.0; t <= outputTime; t += 0.05)
            {
                var pt = compositor.CursorTrack.SampleAt(t).Position;
                if (first)
                {
                    skPath.MoveTo((float)pt.X, (float)pt.Y);
                    first = false;
                }
                else
                {
                    skPath.LineTo((float)pt.X, (float)pt.Y);
                }
            }
            if (!first) canvas.DrawPath(skPath, pathPaint);
        }

        using var snap = surface.Snapshot();
        var bytes = new byte[frame.Width * frame.Height * 4];
        var gc = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            snap.ReadPixels(info, gc.AddrOfPinnedObject(), frame.Width * 4, 0, 0);
        }
        finally
        {
            gc.Free();
        }
        return new RawCanvasFrame(frame.Width, frame.Height, bytes);
    }

    void StoreInCache(string key, RawCanvasFrame frame)
    {
        if (frameCache.Count >= MaxCacheEntries && lruOrder.First is { } oldest)
        {
            frameCache.Remove(oldest.Value);
            lruOrder.RemoveFirst();
        }
        frameCache[key] = frame;
        lruOrder.AddLast(key);
    }

    static TakeManifest CreateDefaultPreviewManifest() => new()
    {
        StagecraftVersion = "0.1.0",
        CreatedUtc = "2026-10-17T00:00:00Z",
        Status = TakeStatus.Complete,
        Script = new ScriptRef("preview.stage", "sha256:0"),
        Clock = new ClockInfo("qpc", 10_000_000, 1000),
        Duration = 5.0,
        Video = new VideoInfo("raw.mkv", 960, 540, 60.0, 300, "libx264", "yuv444p"),
    };

    sealed class SyntheticPreviewFrameSource(int width, int height) : IVideoFrameSource
    {
        public int Width { get; } = width;
        public int Height { get; } = height;
        public double Fps => 60.0;
        public int FrameCount => 300;

        public RawCanvasFrame GetFrameAtIndex(int frameIndex) => GetFrameAtTime(frameIndex / Fps);

        public RawCanvasFrame GetFrameAtTime(double seconds)
        {
            var info = new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info);
            var c = surface.Canvas;
            c.Clear(new SKColor(17, 20, 28));

            using var fill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
            using var stroke = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f };
            using var font = new SKFont(SKTypeface.Default, 13f);
            using var smallFont = new SKFont(SKTypeface.Default, 11.5f);
            using var titleFont = new SKFont(SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold), 12.5f);

            // Top titlebar
            fill.Color = new SKColor(24, 28, 39);
            c.DrawRect(new SKRect(0, 0, Width, 34), fill);
            fill.Color = new SKColor(148, 163, 184);
            c.DrawText("clockt — workspace: production", 16, 22, SKTextAlign.Left, titleFont, fill);

            // Left sidebar
            fill.Color = new SKColor(20, 24, 34);
            c.DrawRect(new SKRect(0, 34, 200, Height), fill);
            stroke.Color = new SKColor(38, 45, 64);
            c.DrawLine(200, 34, 200, Height, stroke);

            var merged = seconds >= 1.45;
            string[] tabs = merged
                ? ["api + web (merged)", "worker", "tests"]
                : ["api", "web", "worker", "tests"];

            for (var i = 0; i < tabs.Length; i++)
            {
                var top = 52 + i * 42;
                var rect = new SKRect(12, top, 188, top + 34);
                var isSelected = i == 0 || (!merged && i == 1 && seconds >= 0.2 && seconds < 1.45);
                fill.Color = isSelected ? new SKColor(79, 70, 229, 95) : new SKColor(30, 36, 50);
                c.DrawRoundRect(rect, 6, 6, fill);
                if (isSelected)
                {
                    stroke.Color = new SKColor(99, 102, 241);
                    c.DrawRoundRect(rect, 6, 6, stroke);
                }
                fill.Color = new SKColor(241, 245, 249);
                c.DrawText(tabs[i], 26, top + 22, SKTextAlign.Left, font, fill);
            }

            // Main terminal area
            var paneArea = new SKRect(214, 48, Width - 14, Height - 14);
            if (!merged)
            {
                DrawTerminalPane(c, paneArea, "pane: api — GET /health 200 OK", [
                    "$ clockt serve --port 8080",
                    "[06:20:01] INFO  api     GET /health 200 OK (1.2ms)",
                    "[06:20:02] INFO  api     POST /v1/merge 200 OK (3.4ms)",
                    "[06:20:03] INFO  worker  queue depth = 0, ready",
                ], fill, stroke, font, smallFont);

                // Drop target overlay while dragging
                if (seconds >= 0.35 && seconds < 1.45)
                {
                    var dropZone = new SKRect(320, 160, 620, 360);
                    fill.Color = new SKColor(99, 102, 241, 55);
                    c.DrawRoundRect(dropZone, 10, 10, fill);
                    stroke.Color = new SKColor(129, 140, 248, 220);
                    c.DrawRoundRect(dropZone, 10, 10, stroke);
                    fill.Color = new SKColor(224, 231, 255);
                    c.DrawText("Drop onto middle to merge tabs", 470, 265, SKTextAlign.Center, titleFont, fill);
                }
            }
            else
            {
                var midX = (paneArea.Left + paneArea.Right) * 0.5f;
                var leftPane = new SKRect(paneArea.Left, paneArea.Top, midX - 6, paneArea.Bottom);
                var rightPane = new SKRect(midX + 6, paneArea.Top, paneArea.Right, paneArea.Bottom);
                DrawTerminalPane(c, leftPane, "pane 1: api (:8080)", [
                    "$ clockt serve --port 8080",
                    "[06:20:01] GET /health 200 OK",
                    "[06:20:04] Tab merged without restart",
                ], fill, stroke, font, smallFont);
                DrawTerminalPane(c, rightPane, "pane 2: web (vite hmr)", [
                    "$ npm run dev",
                    "VITE v6.0 ready in 142 ms",
                    "hmr update /src/App.tsx (merged)",
                ], fill, stroke, font, smallFont);
            }

            using var snap = surface.Snapshot();
            var bytes = new byte[Width * Height * 4];
            var gc = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                snap.ReadPixels(info, gc.AddrOfPinnedObject(), Width * 4, 0, 0);
            }
            finally
            {
                gc.Free();
            }
            return new RawCanvasFrame(Width, Height, bytes);
        }

        static void DrawTerminalPane(
            SKCanvas c,
            SKRect bounds,
            string header,
            string[] lines,
            SKPaint fill,
            SKPaint stroke,
            SKFont font,
            SKFont smallFont)
        {
            fill.Color = new SKColor(13, 16, 23);
            c.DrawRoundRect(bounds, 8, 8, fill);
            stroke.Color = new SKColor(45, 55, 72);
            c.DrawRoundRect(bounds, 8, 8, stroke);

            var hdrRect = new SKRect(bounds.Left, bounds.Top, bounds.Right, bounds.Top + 30);
            fill.Color = new SKColor(26, 32, 44);
            c.DrawRoundRect(hdrRect, 8, 8, fill);
            fill.Color = new SKColor(56, 189, 248);
            c.DrawText(header, bounds.Left + 14, bounds.Top + 20, SKTextAlign.Left, font, fill);

            for (var i = 0; i < lines.Length; i++)
            {
                fill.Color = i == 0 ? new SKColor(74, 222, 128) : new SKColor(203, 213, 225);
                c.DrawText(lines[i], bounds.Left + 14, bounds.Top + 56 + i * 24, SKTextAlign.Left, smallFont, fill);
            }
        }

        public void Dispose() { }
    }
}
