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

    public void SyncFromScript(EditorViewModel editor, TimelineViewModel timeline)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(timeline);
        if (manifest is not null) return; // Keep real take if attached

        var synthEvents = new List<TakeEvent>
        {
            new PointerMoveEvent { T = 0.0, X = 180, Y = 140, Sx = 180, Sy = 140 },
            new PointerMoveEvent { T = Math.Max(1.0, timeline.DurationSeconds * 0.5), X = 480, Y = 270, Sx = 480, Sy = 270 },
            new PointerMoveEvent { T = Math.Max(2.0, timeline.DurationSeconds), X = 640, Y = 340, Sx = 640, Sy = 340 },
        };

        foreach (var block in timeline.Blocks)
        {
            if (string.Equals(block.Verb, "caption", StringComparison.OrdinalIgnoreCase))
            {
                var text = ExtractQuotedString(block.Label) ?? block.Label;
                synthEvents.Add(new DirectiveEvent
                {
                    T = block.StartSeconds,
                    Name = "caption",
                    Duration = Math.Max(0.1, block.EndSeconds - block.StartSeconds),
                    Args = new Dictionary<string, System.Text.Json.JsonElement>
                    {
                        ["text"] = System.Text.Json.JsonSerializer.SerializeToElement(text),
                        ["position"] = System.Text.Json.JsonSerializer.SerializeToElement("bottom"),
                    },
                });
            }
            else if (block.Verb.StartsWith("zoom", StringComparison.OrdinalIgnoreCase))
            {
                synthEvents.Add(new DirectiveEvent
                {
                    T = block.StartSeconds,
                    Name = "zoom to",
                    Duration = Math.Max(0.1, block.EndSeconds - block.StartSeconds),
                    Args = new Dictionary<string, System.Text.Json.JsonElement>
                    {
                        ["factor"] = System.Text.Json.JsonSerializer.SerializeToElement(1.5),
                        ["x"] = System.Text.Json.JsonSerializer.SerializeToElement(480.0),
                        ["y"] = System.Text.Json.JsonSerializer.SerializeToElement(270.0),
                    },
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

    sealed class SyntheticPreviewFrameSource : IVideoFrameSource
    {
        readonly RawCanvasFrame frame;

        public SyntheticPreviewFrameSource(int width, int height)
        {
            Width = width;
            Height = height;
            frame = RawCanvasFrame.CreateSolid(width, height, 28, 24, 20);
        }

        public int Width { get; }
        public int Height { get; }
        public double Fps => 60.0;
        public int FrameCount => 300;
        public RawCanvasFrame GetFrameAtIndex(int frameIndex) => frame;
        public RawCanvasFrame GetFrameAtTime(double seconds) => frame;
        public void Dispose() { }
    }
}
