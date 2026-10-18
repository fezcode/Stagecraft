using System.Runtime.InteropServices;
using SkiaSharp;
using Stagecraft.Render.Cursor;
using Stagecraft.Render.Effects;
using Stagecraft.Render.Overlays;
using Stagecraft.Render.Text;
using Stagecraft.Render.Themes;
using Stagecraft.Render.Timeline;
using Stagecraft.Render.Transitions;

namespace Stagecraft.Render.Compositor;

public sealed partial class FrameCompositor
{
    /// <summary>Renders output time <paramref name="u"/> into <paramref name="frame"/> (canvas-sized) using the worker's scratch surfaces.</summary>
    public void RenderInto(double u, RawCanvasFrame frame, RenderWorker worker)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(worker);
        var handle = GCHandle.Alloc(frame.BgraPixels, GCHandleType.Pinned);
        try
        {
            using var surface = SKSurface.Create(worker.CanvasInfo, handle.AddrOfPinnedObject(), worker.CanvasInfo.RowBytes)
                                ?? throw new RenderException(RenderErrorKind.Settings, "Could not wrap the output buffer");
            Render(surface, u, worker);
            surface.Flush();
        }
        finally
        {
            handle.Free();
        }
    }

    void Render(SKSurface target, double u, RenderWorker worker)
    {
        var canvas = target.Canvas;
        var sample = Edl.SampleAtOutputTime(u);
        if (sample.IncomingTransitionFrom is { } from && sample.TransitionKind is { } kind)
        {
            var a = worker.TransitionA;
            var b = worker.TransitionB;
            // Across a scene boundary in continuous footage both halves show nearly the same picture: draw the cursor and the
            // screen overlays only once (from the incoming half) so nothing is doubled.
            var continuous = from.Kind == EdlSegmentKind.LiveFootage && sample.Segment.Kind == EdlSegmentKind.LiveFootage &&
                             Math.Abs(from.SourceEnd - sample.Segment.SourceStart) < 1e-3;
            DrawSegment(a, from, sample.FromSourceTimeSeconds, u, worker, overlays: !continuous);
            DrawSegment(b, sample.Segment, sample.SourceTimeSeconds, u, worker);
            using var ia = a.Snapshot();
            using var ib = b.Snapshot();
            canvas.Clear(SKColors.Black);
            TransitionCompositor.Composite(canvas, ia, ib, kind, sample.TransitionProgress,
                Theme.ResolveColor(sample.TransitionColor, SKColors.Black), CanvasWidth, CanvasHeight);
            return;
        }
        DrawSegment(target, sample.Segment, sample.SourceTimeSeconds, u, worker);
    }

    void DrawSegment(SKSurface target, EdlSegment segment, double sourceT, double u, RenderWorker worker, bool overlays = true)
    {
        var canvas = target.Canvas;
        canvas.Clear(SKColors.Black);
        if (segment.Kind == EdlSegmentKind.InsertedSlide && segment.SlideDirective is { } slide)
        {
            Backdrop.DrawBackground(canvas, CanvasWidth, CanvasHeight, Preset.Background, Theme);
            var local = Math.Max(0, u - segment.OutputStart);
            var length = segment.OutputEnd - segment.OutputStart;
            if (slideRenderer is not null) slideRenderer(canvas, CanvasWidth, CanvasHeight, slide, local, length, Theme, source, events);
            else FallbackSlide(canvas, slide, local);
            return;
        }
        DrawLive(target, sourceT, u, worker, overlays);
    }

    void DrawLive(SKSurface target, double t, double u, RenderWorker worker, bool overlays = true)
    {
        var canvas = target.Canvas;
        var scene = index.SceneAt(t);
        var fx = EffectState.At(Preset, directives.Effects, t, scene is null ? null : script.Scenes.GetValueOrDefault(scene.Index)?.Background);
        var bar = GlobalEffects.LetterboxBar(CanvasWidth, CanvasHeight, fx.Letterbox);
        var layout = FrameLayout.Compute(CanvasWidth, CanvasHeight, source.Width, source.Height, fx.Frame, fx.PaddingPx, bar);
        var unit = CanvasHeight / 1080f;

        canvas.DrawImage(Backdrop.Get(CanvasWidth, CanvasHeight, fx.Background, layout, fx.Frame.Shadow, Theme), 0, 0);

        var cam = CameraSimulator.SampleAt(t);
        var m = SKMatrix.CreateTranslation(layout.Rect.Left + source.Width / 2f * layout.FitScale + (float)(cam.ShakeOffsetX * unit),
                layout.Rect.Top + source.Height / 2f * layout.FitScale + (float)(cam.ShakeOffsetY * unit))
            .PreConcat(SKMatrix.CreateScale((float)(cam.Scale * layout.FitScale), (float)(cam.Scale * layout.FitScale)))
            .PreConcat(SKMatrix.CreateTranslation((float)-cam.CenterX, (float)-cam.CenterY));
        SKPoint ToCanvas(double x, double y) => m.MapPoint((float)x, (float)y);
        var pixelScale = (float)(cam.Scale * layout.FitScale);

        using var lease = source.Lease(source.IndexAtTime(t));
        var raw = lease.Frame;
        var pin = GCHandle.Alloc(raw.BgraPixels, GCHandleType.Pinned);
        SKImage? redacted = null;
        try
        {
            var info = new SKImageInfo(raw.Width, raw.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var pixmap = new SKPixmap(info, pin.AddrOfPinnedObject(), info.RowBytes);
            using var rawImage = SKImage.FromPixels(pixmap);
            var footage = rawImage;
            if (RedactionRenderer.AnyActive(directives.Regions, t))
            {
                var fs = worker.Footage;
                fs.Canvas.DrawImage(rawImage, 0, 0);
                RedactionRenderer.Apply(fs.Canvas, rawImage, directives.Regions, t);
                redacted = fs.Snapshot();
                footage = redacted;
            }

            // Framed footage through the camera, clipped to the rounded window.
            var clip = new SKRoundRect(layout.Rect, layout.Radius);
            canvas.Save();
            canvas.ClipRoundRect(clip, SKClipOperation.Intersect, antialias: true);
            using (var bg = new SKPaint { Color = RenderTheme.ParseColor(Theme.Paper) })
            {
                canvas.DrawRect(layout.Rect, bg);
            }
            var sampling = pixelScale < 0.75f
                ? new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)
                : new SKSamplingOptions(SKFilterMode.Linear);
            canvas.Save();
            canvas.Concat(in m);
            canvas.DrawImage(footage, 0, 0, sampling);
            canvas.Restore();
            if (cam.RadialBlurStrength > 0.02) ZoomBlur(canvas, footage, m, layout.Rect, (float)cam.RadialBlurStrength, sampling);

            var overlay = new FootageOverlayContext
            {
                Canvas = canvas,
                ToCanvas = ToCanvas,
                PixelScale = pixelScale,
                Unit = unit,
                Theme = Theme,
                Frame = layout.Rect,
                Footage = footage,
                FootageMatrix = m,
            };
            EmphasisRenderer.Draw(overlay, directives.Regions, directives.Magnifiers, directives.Annotations, t);
            if (clickSpotlights.Count > 0) EmphasisRenderer.Draw(overlay, clickSpotlights, [], [], t);
            canvas.Restore();
        }
        finally
        {
            redacted?.Dispose();
            pin.Free();
        }

        if (fx.Frame.Border && !layout.FullBleed)
        {
            using var border = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = Math.Max(1, unit),
                Color = Theme.IsLight ? new SKColor(0, 0, 0, 30) : new SKColor(255, 255, 255, 34),
            };
            var r = layout.Rect;
            r.Inflate(-0.5f, -0.5f);
            canvas.DrawRoundRect(r, layout.Radius, layout.Radius, border);
        }

        var cursorPoint = overlays ? DrawCursorLayer(canvas, t, ToCanvas, layout.Rect, cam.Scale, unit) : null;

        foreach (var burst in GlobalEffects.Active(directives.Confetti, t))
        {
            var origin = burst.At is { } at ? ToCanvas(at.X, at.Y) : new SKPoint(layout.Rect.MidX, layout.Rect.Top + layout.Rect.Height * 0.65f);
            GlobalEffects.Confetti(canvas, origin, t - burst.T, burst.Duration, unit, Theme, (int)(burst.T * 997));
        }

        var screen = new ScreenContext
        {
            Canvas = canvas,
            Surface = target,
            Width = CanvasWidth,
            Height = CanvasHeight,
            Theme = Theme,
            Preset = Preset,
            FootageToCanvas = ToCanvas,
            Cursor = cursorPoint,
            Frame = layout.Rect,
            BottomInset = bar + (fx.ProgressBar ? 6 * unit : 0),
            TopInset = bar,
        };
        foreach (var slide in directives.Slides)
        {
            if (!slide.Over || t < slide.T || t > slide.T + slide.Duration || slideRenderer is null) continue;
            slideRenderer(canvas, CanvasWidth, CanvasHeight, slide.Event, t - slide.T, slide.Duration, Theme, source, events);
        }
        if (overlays)
        {
            KeycastRenderer.Draw(screen, keycast, t);
            CaptionRenderer.Draw(screen, directives.Captions, t);
            CalloutRenderer.Draw(screen, directives.Callouts, t);
            CalloutRenderer.DrawTitleCards(screen, directives.TitleCards, t);
        }

        using (var grade = GlobalEffects.Grade(fx.ColorGrade))
        {
            if (grade is not null)
            {
                // Grade everything drawn so far in one pass (a layer would hide the pixels glass panels read).
                using var graded = target.Snapshot();
                using var paint = new SKPaint { ColorFilter = grade };
                canvas.DrawImage(graded, 0, 0, paint);
            }
        }
        GlobalEffects.Vignette(canvas, CanvasWidth, CanvasHeight, fx.Vignette);
        GlobalEffects.Grain(canvas, CanvasWidth, CanvasHeight, fx.FilmGrain, (int)Math.Round(u * Fps));
        GlobalEffects.Letterbox(canvas, CanvasWidth, CanvasHeight, bar);
        if (fx.ProgressBar)
        {
            var total = Math.Max(1e-6, Edl.TotalOutputDuration);
            GlobalEffects.ProgressBar(canvas, CanvasWidth, CanvasHeight, bar, u / total, [.. Edl.Chapters.Select(c => c.OutputTimeSeconds / total)], Theme);
        }
        if (fx.Watermark is { } mark) GlobalEffects.Watermark(canvas, CanvasWidth, CanvasHeight, bar, mark, script.ProjectDirs, Theme);
    }

    /// <summary>Ripples and the cursor, drawn outside the window clip so the arrow is never cut at the frame edge.</summary>
    SKPoint? DrawCursorLayer(SKCanvas canvas, double t, Func<double, double, SKPoint> toCanvas, SKRect frame, double camScale, float unit)
    {
        var state = CursorTrack.SampleAt(t);
        var cfg = state.Config;
        var hotspot = toCanvas(state.Position.X, state.Position.Y);
        var visible = SKRect.Inflate(frame, 1, 1).Contains(hotspot);
        var showMouse = directives.Keycasts.LastOrDefault(k => k.T <= t)?.ShowMouse ?? Preset.Keycast.ShowMouse;
        var ppu = CursorRenderer.BaseScale * unit * (float)cfg.Size * (cfg.ScaleWithZoom ? (float)camScale : 1);
        var options = new CursorRenderer.Options(ppu, Theme, Preset.Cursor.HighContrast, EffectMotionBlur(t), showMouse);
        if (state.ActiveRipples.Count > 0)
        {
            canvas.Save();
            canvas.ClipRect(frame);
            CursorRenderer.DrawRipples(canvas, state.ActiveRipples, toCanvas, options with { PixelsPerUnit = CursorRenderer.BaseScale * unit });
            canvas.Restore();
        }
        if (!visible || state.Opacity <= 0.01) return null;
        var art = state.Style == "custom" && cfg.File is { } file
            ? CursorLibrary.Custom(file, cfg.Hotspot is { } h ? new SKPoint((float)h.X, (float)h.Y) : null, script.ProjectDirs)
            : CursorLibrary.Get(state.Style);
        var trail = state.TrailPoints.Select(p => toCanvas(p.X, p.Y)).ToList();
        var previous = CursorTrack.SampleAt(t - 1 / Fps).Position;
        CursorRenderer.DrawCursor(canvas, state, art, hotspot, options, trail, toCanvas(previous.X, previous.Y));
        return hotspot;
    }

    bool EffectMotionBlur(double t)
    {
        var on = Preset.Cursor.MotionBlur;
        foreach (var e in directives.Effects)
        {
            if (e.Name == "motion-blur" && t >= e.T && t < e.End) on = !e.Off;
        }
        return on && !settings.Draft;
    }

    /// <summary>Radial zoom blur: the footage redrawn at slightly larger scales around the frame centre, faded.</summary>
    static void ZoomBlur(SKCanvas canvas, SKImage footage, SKMatrix m, SKRect frame, float strength, SKSamplingOptions sampling)
    {
        using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)(70 * strength)) };
        for (var i = 1; i <= 4; i++)
        {
            var s = 1 + 0.012f * i * strength * 3;
            canvas.Save();
            canvas.Concat(SKMatrix.CreateScale(s, s, frame.MidX, frame.MidY).PreConcat(m));
            canvas.DrawImage(footage, 0, 0, sampling, paint);
            canvas.Restore();
        }
    }

    void FallbackSlide(SKCanvas canvas, Stagecraft.Timeline.Events.DirectiveEvent slide, double local)
    {
        var title = slide.Args.TryGetValue("title", out var tEl) && tEl.ValueKind == System.Text.Json.JsonValueKind.String ? tEl.GetString() ?? "" : "";
        var alpha = (byte)Math.Clamp(local / 0.3 * 255, 0, 255);
        using var font = TextKit.Font(FontRole.Display, 800, 72 * CanvasHeight / 1080f);
        TextKit.Draw(canvas, title, CanvasWidth / 2f, CanvasHeight / 2f, font, RenderTheme.ParseColor(Theme.Ink, alpha), SKTextAlign.Center);
    }
}
