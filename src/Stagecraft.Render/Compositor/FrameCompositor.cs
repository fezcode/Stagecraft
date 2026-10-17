using SkiaSharp;
using Stagecraft.Render.Camera;
using Stagecraft.Render.Cursor;
using Stagecraft.Render.Directives;
using Stagecraft.Render.Geometry;
using Stagecraft.Render.Overlays;
using Stagecraft.Render.Themes;
using Stagecraft.Render.Timeline;
using Stagecraft.Render.Timing;
using Stagecraft.Render.VideoIo;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Render.Compositor;

/// <summary>Optional delegate used by Phase 3 (<c>Stagecraft.Slides</c>) to render inserted and overlay hero slides onto the canvas.</summary>
public delegate void SlideDirectiveRenderCallback(
    SKCanvas canvas,
    int canvasWidth,
    int canvasHeight,
    DirectiveEvent slideDirective,
    double localElapsedSeconds,
    double slideDurationSeconds,
    RenderTheme theme,
    IVideoFrameSource? frameSource,
    IReadOnlyList<TakeEvent> events);

public sealed record RenderSettings
{
    /// <summary>Preset name or JSON path; null = the script's <c>use preset</c>, else <c>screen-studio</c>.</summary>
    public string? PresetName { get; init; }

    /// <summary>Theme name or JSON path; null = the script's <c>theme</c>, else the preset's.</summary>
    public string? ThemeOverride { get; init; }

    public int? CanvasWidthOverride { get; init; }
    public int? CanvasHeightOverride { get; init; }
    public double? FpsOverride { get; init; }

    /// <summary>Source (take) time range to render.</summary>
    public double? FromTimeSeconds { get; init; }

    public double? ToTimeSeconds { get; init; }
    public string? OnlySceneName { get; init; }
    public bool Draft { get; init; }
    public SlideDirectiveRenderCallback? SlideRenderer { get; init; }

    /// <summary>Header settings and scene options from the take's script copy.</summary>
    public ScriptInfo? Script { get; init; }

    /// <summary>Output format: GIF defaults to ≤ 960 px wide at 15 fps.</summary>
    public string? Format { get; init; }

    /// <summary>Encoder codec choice passed to the sink.</summary>
    public string Codec { get; init; } = "auto";

    /// <summary>
    /// Canvas when neither --size nor the script's <c>canvas</c> gives one: false = the source size (footage shrinks
    /// into the padding; previews), true = grow the canvas so the footage stays 1:1 inside the padding (renders).
    /// </summary>
    public bool KeepFootageScale { get; init; }

    /// <summary>Parallel render workers; null = cores − 1 (max 8), bounded by memory.</summary>
    public int? Workers { get; init; }
}

/// <summary>
/// Pure-function-of-time compositor (spec 03 §1–§3). Pre-passes (cursor tilt, camera, keycast, EDL) run once; then any
/// output time renders independently: background + shadow (cached), redacted footage through the camera inside the
/// rounded frame, footage-space emphasis, cursor and ripples, screen-space keycast/captions/callouts/title cards and
/// overlay slides laid out without collisions, transitions between two live renders, and global effects.
/// </summary>
public sealed partial class FrameCompositor
{
    readonly TakeManifest manifest;
    readonly IReadOnlyList<TakeEvent> events;
    readonly IVideoFrameSource source;
    readonly RenderSettings settings;
    readonly TakeIndex index;
    readonly TakeDirectives directives;
    readonly ScriptInfo script;
    readonly KeycastTrack keycast;
    readonly List<RegionDirective> clickSpotlights = [];
    readonly SlideDirectiveRenderCallback? slideRenderer;

    public FrameCompositor(TakeManifest manifest, IReadOnlyList<TakeEvent> events, IVideoFrameSource frameSource, RenderSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(frameSource);
        this.manifest = manifest;
        this.events = events;
        source = frameSource;
        this.settings = settings ??= new RenderSettings();
        slideRenderer = settings.SlideRenderer;
        script = settings.Script ?? ScriptInfo.Empty;
        var dirs = script.ProjectDirs;

        Preset = RenderPreset.Resolve(settings.PresetName ?? script.Preset ?? "screen-studio", dirs);
        Theme = RenderTheme.Load(settings.ThemeOverride ?? script.Theme ?? Preset.Theme, dirs).WithOverrides(script.ThemeOverrides);

        index = new TakeIndex(events, manifest.Duration);
        directives = DirectiveReader.Read(index);
        (CanvasWidth, CanvasHeight) = ChooseCanvas();
        // --fps, then a preset that fixes its rate (docs-gif), then the script's canvas, then the take's.
        Fps = settings.FpsOverride ?? (Preset.Output.Fps > 0 ? Preset.Output.Fps : script.Fps > 0 ? script.Fps : 0);
        if (Fps <= 0) Fps = IsGif ? 15 : frameSource.Fps > 0 ? frameSource.Fps : manifest.Video?.Fps ?? 60;
        if (IsGif) Fps = Math.Min(Fps, 15);

        CursorTrack = new CursorTrack(index, directives, Preset.Cursor, frameSource.Width, frameSource.Height, script.AutoCursor);
        CameraSimulator = new CameraSimulator(index, directives, CursorTrack, Preset.Camera, frameSource.Width, frameSource.Height);
        keycast = new KeycastTrack(index, directives, Preset.Keycast, script.Keycast);
        Edl = new EdlTimeline(index, directives, script, Preset.Transition.Name, Preset.Transition.Seconds,
            settings.OnlySceneName, settings.FromTimeSeconds, settings.ToTimeSeconds);
        if (Preset.Effects.SpotlightOnClicks) BuildClickSpotlights();
    }

    public int CanvasWidth { get; }
    public int CanvasHeight { get; }
    public double Fps { get; }
    public RenderPreset Preset { get; }
    public RenderTheme Theme { get; }
    public EdlTimeline Edl { get; }
    public CursorTrack CursorTrack { get; }
    public CameraSimulator CameraSimulator { get; }
    public TakeDirectives Directives => directives;
    public KeycastTrack Keycast => keycast;

    bool IsGif => string.Equals(settings.Format, "gif", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// --size, else the script's <c>canvas</c>, else the source size or (<see cref="RenderSettings.KeepFootageScale"/>) a
    /// canvas that keeps the footage at 1:1 inside the preset's padding;
    /// then the preset's (or GIF's) maximum width, then half size for --draft. Always even.
    /// </summary>
    (int W, int H) ChooseCanvas()
    {
        double w, h;
        if (settings.CanvasWidthOverride is { } ow && settings.CanvasHeightOverride is { } oh)
        {
            (w, h) = (ow, oh);
        }
        else if (script.CanvasWidth > 0 && script.CanvasHeight > 0)
        {
            (w, h) = (script.CanvasWidth, script.CanvasHeight);
        }
        else if (!settings.KeepFootageScale)
        {
            (w, h) = (source.Width, source.Height);
        }
        else
        {
            var f = Math.Clamp(Preset.Frame.PaddingPercent / 100.0, 0, 0.3);
            var pad = f * source.Height / (1 - 2 * f);
            (w, h) = (source.Width + 2 * pad, source.Height + 2 * pad);
        }
        var maxW = Preset.Output.MaxWidth > 0 ? Preset.Output.MaxWidth : IsGif ? 960 : 0;
        if (maxW > 0 && w > maxW && settings.CanvasWidthOverride is null)
        {
            h = h * maxW / w;
            w = maxW;
        }
        if (settings.Draft)
        {
            w /= 2;
            h /= 2;
        }
        return (Math.Max(64, (int)Math.Round(w / 2) * 2), Math.Max(64, (int)Math.Round(h / 2) * 2));
    }

    /// <summary>Presentation preset: briefly spotlight what each click hit (the resolved element of the click's step).</summary>
    void BuildClickSpotlights()
    {
        foreach (var down in index.Downs)
        {
            var hit = index.Resolved.LastOrDefault(r => r.Step == down.Step && r.T <= down.T + 1e-6 && r.Rect is { Count: >= 4 });
            if (hit?.Rect is not { } rect || rect[2] >= source.Width * 0.8) continue;
            var box = new Box(rect[0], rect[1], rect[2], rect[3]);
            clickSpotlights.Add(new RegionDirective(down.T - 0.1, down.T + 0.9, RegionKind.Spotlight, new TrackedRect("click", [(down.T, box)]))
            {
                DimPercent = 45,
            });
        }
    }

    /// <summary>Renders the frame at output time <paramref name="outputTimeSeconds"/> into a new buffer (Studio previews).</summary>
    public RawCanvasFrame RenderAtOutputTime(double outputTimeSeconds)
    {
        var frame = new RawCanvasFrame(CanvasWidth, CanvasHeight, new byte[CanvasWidth * CanvasHeight * 4]);
        using var worker = new RenderWorker(CanvasWidth, CanvasHeight, source.Width, source.Height);
        RenderInto(outputTimeSeconds, frame, worker);
        return frame;
    }
}
