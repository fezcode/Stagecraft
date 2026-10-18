using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SkiaSharp;
using Stagecraft.Render;
using Stagecraft.Render.Themes;
using Stagecraft.Render.VideoIo;
using Stagecraft.Slides.Animations;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Rendering.Layouts;
using Stagecraft.Slides.Theming;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Slides.Rendering;

/// <summary>Per-render switches.</summary>
public sealed record SlideRenderOptions
{
    /// <summary>Hold the final state instead of playing exits (exports).</summary>
    public bool SuppressExit { get; init; }

    /// <summary>Paint the theme background under overlay cards (exports have no footage behind them).</summary>
    public bool OverlayBackdrop { get; init; }

    /// <summary>Take time of the footage under the slide.</summary>
    public double FootageTime { get; init; }
}

/// <summary>
/// Renders slides as a pure function of time (spec 04): lay out → background → nodes with animation state, with morph
/// continuity from the previous slide and overlay cards over live footage.
/// </summary>
public static class SlideCompositor
{
    static readonly ConditionalWeakTable<DirectiveEvent, SlideDefinition> Parsed = new();

    /// <summary>Callback matching <c>SlideDirectiveRenderCallback</c> in <c>Stagecraft.Render.Compositor.FrameCompositor</c>.</summary>
    public static void RenderSlideDirective(
        SKCanvas canvas,
        int canvasWidth,
        int canvasHeight,
        DirectiveEvent slideDirective,
        double localElapsedSeconds,
        double slideDurationSeconds,
        RenderTheme theme,
        IVideoFrameSource? frameSource,
        IReadOnlyList<TakeEvent> events)
    {
        ArgumentNullException.ThrowIfNull(slideDirective);
        ArgumentNullException.ThrowIfNull(events);
        var slide = Parsed.GetValue(slideDirective, SlideParser.FromDirectiveEvent) with { DurationSeconds = slideDurationSeconds };
        SlideDefinition? previous = null;
        if (slide.MorphFromPrevious)
        {
            var prevEvt = events.OfType<DirectiveEvent>().Where(d => d.Name == "slide" && d.T < slideDirective.T - 1e-3).MaxBy(d => d.T);
            if (prevEvt is not null) previous = Parsed.GetValue(prevEvt, SlideParser.FromDirectiveEvent);
        }
        var options = new SlideRenderOptions { FootageTime = slideDirective.T + (slide.IsOverlay ? localElapsedSeconds : 0) };
        Render(canvas, canvasWidth, canvasHeight, slide, localElapsedSeconds, theme, options, frameSource, events, previous, null);
    }

    public static RawCanvasFrame RenderSlideToFrame(
        SlideDefinition slide,
        int canvasWidth,
        int canvasHeight,
        double elapsedSeconds,
        RenderTheme theme,
        IVideoFrameSource? frameSource = null,
        IReadOnlyList<TakeEvent>? events = null,
        SlideDefinition? previousSlide = null,
        List<string>? warningsOut = null,
        SlideRenderOptions? options = null)
    {
        var info = new SKImageInfo(canvasWidth, canvasHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        surface.Canvas.Clear(SKColors.Black);
        Render(surface.Canvas, canvasWidth, canvasHeight, slide, elapsedSeconds, theme, options ?? new SlideRenderOptions { OverlayBackdrop = true },
            frameSource, events, previousSlide, warningsOut);
        var bytes = new byte[canvasWidth * canvasHeight * 4];
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            surface.ReadPixels(info, handle.AddrOfPinnedObject(), canvasWidth * 4, 0, 0);
        }
        finally
        {
            handle.Free();
        }
        return new RawCanvasFrame(canvasWidth, canvasHeight, bytes);
    }

    /// <summary>Compatibility overload (no options; overlays are drawn over the theme background).</summary>
    public static void RenderSlide(
        SKCanvas canvas,
        int canvasWidth,
        int canvasHeight,
        SlideDefinition slide,
        double elapsedSeconds,
        RenderTheme theme,
        IVideoFrameSource? frameSource = null,
        IReadOnlyList<TakeEvent>? events = null,
        SlideDefinition? previousSlide = null,
        List<string>? warningsOut = null) =>
        Render(canvas, canvasWidth, canvasHeight, slide, elapsedSeconds, theme, new SlideRenderOptions { OverlayBackdrop = true },
            frameSource, events, previousSlide, warningsOut);

    public static void Render(
        SKCanvas canvas,
        int canvasWidth,
        int canvasHeight,
        SlideDefinition slide,
        double t,
        RenderTheme theme,
        SlideRenderOptions? options,
        IVideoFrameSource? frameSource,
        IReadOnlyList<TakeEvent>? events,
        SlideDefinition? previousSlide,
        List<string>? warningsOut)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(slide);
        ArgumentNullException.ThrowIfNull(theme);
        options ??= new SlideRenderOptions();
        var st = SlideTheme.For(theme, canvasWidth, canvasHeight);
        var scene = SlideLayouts.Build(slide, st);
        var ctx = NewContext(canvas, st, slide, t, options, frameSource, events, scene.Warnings);

        var morphing = slide.MorphFromPrevious && previousSlide is not null && t < slide.TransitionDurationSeconds && !slide.IsOverlay;
        if (slide.IsOverlay)
        {
            DrawOverlay(ctx, scene, options);
        }
        else if (morphing)
        {
            MorphRenderer.Draw(ctx, scene, previousSlide!, options);
        }
        else
        {
            SlideBackgroundRenderer.Draw(ctx, scene.Bounds);
            DrawNodes(ctx, scene.Nodes);
        }

        if (warningsOut is not null)
        {
            foreach (var w in slide.Warnings.Concat(scene.Warnings).Distinct(StringComparer.Ordinal))
            {
                if (!warningsOut.Contains(w)) warningsOut.Add(w);
            }
        }
    }

    internal static SlidePaintContext NewContext(SKCanvas canvas, SlideTheme theme, SlideDefinition slide, double t, SlideRenderOptions options,
        IVideoFrameSource? frames, IReadOnlyList<TakeEvent>? events, List<string> warnings, IReadOnlySet<SlideNode>? morphed = null) => new()
        {
            Canvas = canvas,
            Theme = theme,
            Slide = slide,
            Time = t,
            Duration = slide.DurationSeconds,
            FootageTime = options.FootageTime,
            Frames = frames,
            Events = events,
            SuppressExit = options.SuppressExit,
            Warnings = warnings,
            Morphed = morphed ?? new HashSet<SlideNode>(),
        };

    internal static void DrawNodes(SlidePaintContext ctx, IEnumerable<SlideNode> nodes)
    {
        foreach (var node in nodes.Select((n, i) => (n, i)).OrderBy(p => p.n.Z).ThenBy(p => p.i).Select(p => p.n))
        {
            NodePainter.Paint(ctx, node);
        }
    }

    /// <summary>An overlay card: rises in, frosted over the footage, and fades out at its end.</summary>
    static void DrawOverlay(SlidePaintContext ctx, SlideScene scene, SlideRenderOptions options)
    {
        var c = ctx.Canvas;
        if (options.OverlayBackdrop)
        {
            SlideBackgroundRenderer.Auto(ctx, new SKRect(0, 0, ctx.Theme.Width, ctx.Theme.Height));
        }
        var card = SlideAnimationEngine.Evaluate(ctx.Slide, AnimationTarget.Of("overlay"), ctx.Time, ctx.Duration, default, ctx.Unit, ctx.SuppressExit);
        if (!card.IsVisible) return;
        var save = c.Save();
        c.Translate(card.OffsetX, card.OffsetY);
        using var layer = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * card.Opacity)) };
        var bounds = scene.Bounds;
        bounds.Inflate(80 * ctx.Unit, 80 * ctx.Unit);
        if (card.Opacity < 0.999f) c.SaveLayer(bounds, layer);
        if (ctx.Slide.Background.Kind is "auto") SlideBackgroundRenderer.GlassCard(ctx, scene.Bounds);
        else
        {
            c.Save();
            c.ClipRoundRect(new SKRoundRect(scene.Bounds, ctx.Theme.Radius), SKClipOperation.Intersect, true);
            SlideBackgroundRenderer.Draw(ctx, scene.Bounds);
            c.Restore();
        }
        DrawNodes(ctx, scene.Nodes);
        c.RestoreToCount(save);
    }

    /// <summary>When every element has finished entering (the time a "final state" export should show).</summary>
    public static double SettledTimeSeconds(SlideDefinition slide, int canvasWidth, int canvasHeight, RenderTheme theme)
    {
        ArgumentNullException.ThrowIfNull(slide);
        ArgumentNullException.ThrowIfNull(theme);
        var scene = SlideLayouts.Build(slide, SlideTheme.For(theme, canvasWidth, canvasHeight));
        var settled = 0.0;
        foreach (var node in scene.Nodes)
        {
            var idx = node.Index;
            if (node.Block is { } block && block.Lines.Count > 0)
            {
                var words = block.Lines.SelectMany(l => l.Words).ToList();
                idx = idx with
                {
                    Line = block.Lines.Count - 1,
                    Word = words.Count == 0 ? 0 : words.Max(w => w.WordIndex),
                    Char = words.Count == 0 ? 0 : words.Max(w => w.CharStart + w.Text.Length - 1),
                };
            }
            if (node.Data is CodeData code)
            {
                idx = idx with { Line = code.Lines.Count - 1 };
                if (code.Diff) settled = Math.Max(settled, 1.9);
            }
            settled = Math.Max(settled, SlideAnimationEngine.SettledTime(slide, node.Target, idx));
        }
        if (slide.IsOverlay) settled = Math.Max(settled, SlideAnimationEngine.SettledTime(slide, AnimationTarget.Of("overlay"), default));
        return settled;
    }
}
