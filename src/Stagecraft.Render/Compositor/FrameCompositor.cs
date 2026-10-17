using System.Runtime.InteropServices;
using System.Text.Json;
using SkiaSharp;
using Stagecraft.Render.Camera;
using Stagecraft.Render.Cursor;
using Stagecraft.Render.Effects;
using Stagecraft.Render.Overlays;
using Stagecraft.Render.Themes;
using Stagecraft.Render.Timeline;
using Stagecraft.Render.Transitions;
using Stagecraft.Render.VideoIo;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Stagecraft.Timeline.Queries;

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
    public string PresetName { get; init; } = "screen-studio";
    public string? ThemeOverride { get; init; }
    public int? CanvasWidthOverride { get; init; }
    public int? CanvasHeightOverride { get; init; }
    public double? FpsOverride { get; init; }
    public double? FromTimeSeconds { get; init; }
    public double? ToTimeSeconds { get; init; }
    public string? OnlySceneName { get; init; }
    public bool Draft { get; init; }
    public SlideDirectiveRenderCallback? SlideRenderer { get; init; }
}

/// <summary>
/// Pure-function-of-time frame compositor (spec 03 §1–§3):
/// composites background, framed camera-transformed footage (with footage-space redactions applied before framing),
/// footage-space emphasis effects, rotating vector cursor + click ripples, screen-space keycast &amp; captions/callouts,
/// overlay slides, scene transitions, and global effects.
/// </summary>
public sealed class FrameCompositor
{
    readonly TakeManifest manifest;
    readonly IReadOnlyList<TakeEvent> events;
    readonly IVideoFrameSource frameSource;
    readonly RenderPreset preset;
    readonly RenderTheme theme;
    readonly TakeTimeline timeline;
    readonly CursorTrack cursorTrack;
    readonly CameraSimulator cameraSimulator;
    readonly EdlTimeline edl;
    readonly SlideDirectiveRenderCallback? slideRenderer;

    public FrameCompositor(
        TakeManifest manifest,
        IReadOnlyList<TakeEvent> events,
        IVideoFrameSource frameSource,
        RenderSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(frameSource);

        this.manifest = manifest;
        this.events = events;
        this.frameSource = frameSource;
        settings ??= new RenderSettings();
        slideRenderer = settings.SlideRenderer;

        preset = RenderPreset.Resolve(settings.PresetName);
        theme = RenderTheme.Resolve(settings.ThemeOverride ?? preset.Theme);

        var baseW = settings.CanvasWidthOverride ?? frameSource.Width;
        var baseH = settings.CanvasHeightOverride ?? frameSource.Height;
        CanvasWidth = settings.Draft ? Math.Max(64, (baseW / 2) & ~1) : baseW;
        CanvasHeight = settings.Draft ? Math.Max(64, (baseH / 2) & ~1) : baseH;
        Fps = settings.FpsOverride ?? (frameSource.Fps > 0 ? frameSource.Fps : (manifest.Video?.Fps ?? 60.0));

        timeline = new TakeTimeline(events);
        var rawDur = manifest.Duration > 0
            ? manifest.Duration
            : (events.Count > 0 ? events.Max(e => e.T) + 0.1 : 1.0);
        cursorTrack = new CursorTrack(
            events,
            frameSource.Width,
            frameSource.Height,
            rawDur,
            defaultStyle: preset.CursorStyle,
            tiltMode: preset.CursorTilt,
            autoCursor: preset.AutoCursor);

        cameraSimulator = new CameraSimulator(
            events,
            cursorTrack,
            frameSource.Width,
            frameSource.Height,
            rawDur,
            autoZoom: preset.AutoZoom,
            dramatic: preset.DramaticCamera);

        edl = new EdlTimeline(
            events,
            rawDur,
            defaultTransition: preset.DefaultTransition,
            defaultTransitionDuration: preset.DefaultTransitionDuration,
            onlySceneName: settings.OnlySceneName,
            trimFrom: settings.FromTimeSeconds,
            trimTo: settings.ToTimeSeconds);
    }

    public int CanvasWidth { get; }
    public int CanvasHeight { get; }
    public double Fps { get; }
    public RenderPreset Preset => preset;
    public RenderTheme Theme => theme;
    public EdlTimeline Edl => edl;
    public CursorTrack CursorTrack => cursorTrack;
    public CameraSimulator CameraSimulator => cameraSimulator;

    /// <summary>Pure function of output time <paramref name="outputTimeSeconds"/>: renders the exact composite frame.</summary>
    public RawCanvasFrame RenderAtOutputTime(double outputTimeSeconds)
    {
        var sample = edl.SampleAtOutputTime(outputTimeSeconds);
        var mainFrame = RenderSegmentAt(sample.Segment, sample.SourceTimeSeconds, outputTimeSeconds - sample.Segment.OutputStart, outputTimeSeconds);

        if (sample.IncomingTransitionFrom is { } prevSeg && !string.IsNullOrEmpty(sample.TransitionKind))
        {
            var prevFrame = RenderSegmentAt(prevSeg, prevSeg.SourceEnd, prevSeg.OutputEnd - prevSeg.OutputStart, outputTimeSeconds);
            return TransitionCompositor.Composite(prevFrame, mainFrame, sample.TransitionKind, sample.TransitionProgress, RenderTheme.ParseColor(theme.Paper));
        }

        return mainFrame;
    }

    RawCanvasFrame RenderSegmentAt(EdlSegment segment, double sourceT, double segmentElapsed, double outputTime)
    {
        var info = new SKImageInfo(CanvasWidth, CanvasHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;

        if (segment.Kind == EdlSegmentKind.InsertedSlide && segment.SlideDirective is { } slideDir)
        {
            DrawBackground(canvas);
            if (slideRenderer is not null)
            {
                slideRenderer(canvas, CanvasWidth, CanvasHeight, slideDir, segmentElapsed, segment.OutputEnd - segment.OutputStart, theme, frameSource, events);
            }
            else
            {
                DrawBuiltInFallbackSlide(canvas, slideDir, segmentElapsed, segment.OutputEnd - segment.OutputStart);
            }
            return SnapshotToFrame(surface, info);
        }

        // 1. Background (spec 03 §3 layer 1)
        DrawBackground(canvas);

        // 2. Footage preparation with footage-space redactions BEFORE framing (spec 03 §3 layers 2–3)
        var rawFrame = frameSource.GetFrameAtTime(sourceT);
        var activeDirectives = timeline.ActiveDirectives(sourceT);
        var footageInfo = new SKImageInfo(rawFrame.Width, rawFrame.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var rawBmp = new SKBitmap(footageInfo);
        Marshal.Copy(rawFrame.BgraPixels, 0, rawBmp.GetPixels(), rawFrame.BgraPixels.Length);

        using var footageSurface = SKSurface.Create(footageInfo);
        var footageCanvas = footageSurface.Canvas;
        footageCanvas.DrawBitmap(rawBmp, 0, 0);

        EffectsRenderer.ApplyFootageSpaceRedactions(footageCanvas, rawBmp, sourceT, activeDirectives, events);
        EffectsRenderer.DrawFootageSpaceOverlays(footageCanvas, rawBmp, sourceT, activeDirectives, events, theme);

        using var preparedFootageImg = footageSurface.Snapshot();

        // Compute framed destination rect on canvas
        var padPxX = (float)(CanvasWidth * (preset.FramePaddingPercent / 100.0));
        var padPxY = (float)(CanvasHeight * (preset.FramePaddingPercent / 100.0));
        var availW = Math.Max(16f, CanvasWidth - padPxX * 2f);
        var availH = Math.Max(16f, CanvasHeight - padPxY * 2f);
        var fitScale = Math.Min(availW / rawFrame.Width, availH / rawFrame.Height);
        var framedW = rawFrame.Width * fitScale;
        var framedH = rawFrame.Height * fitScale;
        var framedLeft = (CanvasWidth - framedW) * 0.5f;
        var framedTop = (CanvasHeight - framedH) * 0.5f;
        var frameRect = new SKRect(framedLeft, framedTop, framedLeft + framedW, framedTop + framedH);

        // Draw multi-layer soft drop shadow under the framed window
        if (preset.FrameShadow && preset.FramePaddingPercent > 0.1)
        {
            using var shadowPaint = new SKPaint
            {
                Color = new SKColor(0, 0, 0, 140),
                IsAntialias = true,
                Style = SKPaintStyle.Fill,
                ImageFilter = SKImageFilter.CreateDropShadowOnly(0, 14f, theme.ShadowBlur, theme.ShadowBlur, new SKColor(0, 0, 0, 165)),
            };
            canvas.DrawRoundRect(frameRect, preset.FrameCornerRadius, preset.FrameCornerRadius, shadowPaint);
        }

        // Camera transform inside clipped rounded window frame
        var cam = cameraSimulator.SampleAt(sourceT);
        canvas.Save();
        if (preset.FrameCornerRadius > 0.5f)
        {
            using var clipPath = new SKPath();
            clipPath.AddRoundRect(frameRect, preset.FrameCornerRadius, preset.FrameCornerRadius);
            canvas.ClipPath(clipPath, SKClipOperation.Intersect, antialias: true);
        }
        else
        {
            canvas.ClipRect(frameRect);
        }

        // Map footage coordinates (fx, fy) -> canvas coordinates inside frameRect with camera (CenterX, CenterY, Scale)
        SKPoint FootageToCanvas(double fx, double fy)
        {
            var relX = (fx - cam.CenterX) * cam.Scale + (rawFrame.Width * 0.5);
            var relY = (fy - cam.CenterY) * cam.Scale + (rawFrame.Height * 0.5);
            var cx = frameRect.Left + (float)(relX * fitScale + cam.ShakeOffsetX);
            var cy = frameRect.Top + (float)(relY * fitScale + cam.ShakeOffsetY);
            return new SKPoint(cx, cy);
        }

        canvas.Save();
        var topLeft = FootageToCanvas(0, 0);
        var bottomRight = FootageToCanvas(rawFrame.Width, rawFrame.Height);
        var destFootageRect = new SKRect(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
        canvas.DrawImage(preparedFootageImg, destFootageRect);
        canvas.Restore();

        // 4 & 5. Cursor and Click Ripples (spec 03 §3 layers 4–5)
        var cursorState = cursorTrack.SampleAt(sourceT, includeTrail: false);
        if (preset.CursorRipple)
        {
            CursorRenderer.DrawRipples(canvas, cursorState.ActiveRipples, theme, FootageToCanvas);
        }
        CursorRenderer.DrawCursor(canvas, cursorState, preset.CursorSize, theme, FootageToCanvas);

        canvas.Restore(); // End framed window clip

        // Subtle 1px inner border on framed window
        if (preset.FramePaddingPercent > 0.1)
        {
            using var borderPaint = new SKPaint
            {
                Color = new SKColor(255, 255, 255, 34),
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1f,
            };
            canvas.DrawRoundRect(frameRect, preset.FrameCornerRadius, preset.FrameCornerRadius, borderPaint);
        }

        // 6. Screen-space overlays: Keycast, Captions, Callouts, Title Cards, Overlay Slides (spec 03 §3 layer 6)
        KeycastRenderer.Draw(canvas, CanvasWidth, CanvasHeight, sourceT, events, preset.KeycastStyle, theme);
        CaptionAndCalloutRenderer.Draw(canvas, CanvasWidth, CanvasHeight, sourceT, activeDirectives, cursorState.Position, theme, FootageToCanvas);

        foreach (var overSlide in activeDirectives.Where(d => d.Event.Name == "slide"))
        {
            var isOver = overSlide.Event.Args.TryGetValue("over", out var ov) && ov.ValueKind == JsonValueKind.True;
            if (isOver && slideRenderer is not null)
            {
                slideRenderer(
                    canvas,
                    CanvasWidth,
                    CanvasHeight,
                    overSlide.Event,
                    Math.Max(0, sourceT - overSlide.Start),
                    Math.Max(0.5, overSlide.End - overSlide.Start),
                    theme,
                    frameSource,
                    events);
            }
        }

        // 8. Global effects (spec 03 §3 layer 8)
        var outProg = edl.TotalOutputDuration > 0 ? outputTime / edl.TotalOutputDuration : 0.0;
        EffectsRenderer.DrawGlobalEffects(canvas, CanvasWidth, CanvasHeight, outProg, preset.Letterbox, activeDirectives, theme);

        return SnapshotToFrame(surface, info);
    }

    void DrawBackground(SKCanvas canvas)
    {
        var colA = RenderTheme.ParseColor(preset.BackgroundColorA);
        var colB = RenderTheme.ParseColor(preset.BackgroundColorB);
        if (string.Equals(preset.BackgroundKind, "solid", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(preset.BackgroundKind, "full-bleed", StringComparison.OrdinalIgnoreCase))
        {
            canvas.Clear(colA);
            return;
        }

        using var shader = SKShader.CreateLinearGradient(
            new SKPoint(0, 0),
            new SKPoint(CanvasWidth, CanvasHeight),
            [colA, colB],
            [0f, 1f],
            SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = shader };
        canvas.DrawRect(0, 0, CanvasWidth, CanvasHeight, paint);
    }

    void DrawBuiltInFallbackSlide(SKCanvas canvas, DirectiveEvent slideDir, double elapsed, double duration)
    {
        var title = slideDir.Args.TryGetValue("title", out var tEl) && tEl.ValueKind == JsonValueKind.String
            ? (tEl.GetString() ?? "")
            : "Slide";
        var subtitle = slideDir.Args.TryGetValue("subtitle", out var sEl) && sEl.ValueKind == JsonValueKind.String
            ? (sEl.GetString() ?? "")
            : "";

        var alpha = (byte)Math.Clamp((int)(Math.Min(1.0, elapsed / 0.25) * 255), 0, 255);
        var ink = RenderTheme.ParseColor(theme.Ink, alpha);
        var muted = RenderTheme.ParseColor(theme.Muted, alpha);
        using var face = SKTypeface.FromFamilyName(theme.FontDisplay, SKFontStyle.Bold);
        using var font = new SKFont(face, 44f);
        using var paint = new SKPaint { Color = ink, IsAntialias = true };
        canvas.DrawText(title, CanvasWidth * 0.5f, CanvasHeight * 0.46f, SKTextAlign.Center, font, paint);

        if (!string.IsNullOrEmpty(subtitle))
        {
            using var subFont = new SKFont(face, 22f);
            using var subPaint = new SKPaint { Color = muted, IsAntialias = true };
            canvas.DrawText(subtitle, CanvasWidth * 0.5f, CanvasHeight * 0.46f + 44f, SKTextAlign.Center, subFont, subPaint);
        }
    }

    RawCanvasFrame SnapshotToFrame(SKSurface surface, SKImageInfo info)
    {
        using var snapshot = surface.Snapshot();
        var outBytes = new byte[CanvasWidth * CanvasHeight * 4];
        var gc = GCHandle.Alloc(outBytes, GCHandleType.Pinned);
        try
        {
            snapshot.ReadPixels(info, gc.AddrOfPinnedObject(), CanvasWidth * 4, 0, 0);
        }
        finally
        {
            gc.Free();
        }
        return new RawCanvasFrame(CanvasWidth, CanvasHeight, outBytes);
    }

    public async Task<RenderReport> RenderFullVideoAsync(
        IRenderVideoSink sink,
        string takePath,
        string outputPath,
        bool writePosterAndChapters = true,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var totalFrames = Math.Max(1, (int)Math.Ceiling(edl.TotalOutputDuration * Fps));
        await sink.StartAsync(CanvasWidth, CanvasHeight, Fps, outputPath, ct).ConfigureAwait(false);

        var posterFrameIdx = totalFrames / 2;
        RawCanvasFrame? posterFrame = null;

        for (var i = 0; i < totalFrames; i++)
        {
            ct.ThrowIfCancellationRequested();
            var u = i / Fps;
            var frame = RenderAtOutputTime(u);
            if (i == posterFrameIdx)
            {
                posterFrame = frame;
            }
            await sink.WriteFrameAsync(frame, ct).ConfigureAwait(false);
        }

        await sink.CompleteAsync(ct).ConfigureAwait(false);

        var outDir = Path.GetDirectoryName(outputPath) ?? takePath;
        if (writePosterAndChapters && posterFrame is not null && !string.IsNullOrEmpty(outDir))
        {
            try
            {
                FfmpegRenderVideoSink.SaveFramePng(posterFrame, Path.Combine(outDir, "poster.png"));
                if (edl.Chapters.Count > 0)
                {
                    RenderReport.SaveYouTubeChapters(Path.Combine(outDir, "chapters.txt"), edl.Chapters);
                }
            }
            catch
            {
                // Ignore auxiliary file write errors in read-only test paths
            }
        }

        var sensitive = events.OfType<DirectiveEvent>()
            .Where(d => d.Name is "redact" or "blur")
            .Select(d => new SensitiveRegionRecord(d.Name, d.T, d.T + (d.Duration ?? 2.0), Redacted: true))
            .ToList();

        var lateSteps = events.OfType<StepEndEvent>().Count(s => string.Equals(s.Status, "late", StringComparison.OrdinalIgnoreCase));

        return new RenderReport
        {
            TakePath = takePath,
            OutputPath = outputPath,
            Preset = preset.Name,
            Theme = theme.Name,
            CanvasWidth = CanvasWidth,
            CanvasHeight = CanvasHeight,
            Fps = Fps,
            FramesRendered = totalFrames,
            OutputDurationSeconds = Math.Round(edl.TotalOutputDuration, 3),
            SensitiveRegions = sensitive,
            LateStepsCount = lateSteps,
            Warnings = manifest.Warnings,
        };
    }
}
