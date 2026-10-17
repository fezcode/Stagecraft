using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using SkiaSharp;
using SkiaSharp.Skottie;
using Stagecraft.Render.Effects;
using Stagecraft.Render.VideoIo;
using Stagecraft.Slides.Animations;
using Stagecraft.Slides.Assets;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Theming;
using Stagecraft.Timeline.Events;
using Stagecraft.Timeline.Queries;

namespace Stagecraft.Slides.Rendering;

/// <summary>
/// Media from the take and from files (spec 04 §7): frozen frames (redacted like the video), crops to a target's rect
/// as resolved in the take, fitted by aspect (contain/cover), rounded with a soft shadow; images; Lottie; and a
/// poster placeholder with a "video" badge where playback is not available.
/// </summary>
static class MediaPainter
{
    static readonly ConcurrentDictionary<string, Animation?> Lotties = new(StringComparer.OrdinalIgnoreCase);

    public static void Paint(SlidePaintContext ctx, SlideNode node, ElementAnimationState state)
    {
        var el = node.Data as SlideElement;
        var spec = el?.Media ?? new SlideMediaSpec();
        if (spec.Path is { } p && p.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            Lottie(ctx, node);
            return;
        }

        using var image = Source(ctx, spec, out var label);
        var t = ctx.Theme;
        var slot = node.Rect;
        var radius = node.Radius;
        if (image is null)
        {
            Placeholder(ctx, slot, radius, label, spec.Kind == "video", node.Text == "top");
            return;
        }

        var src = new SKRect(0, 0, image.Width, image.Height);
        var crop = CropRect(ctx, spec, image.Width, image.Height);
        if (crop is { } cr) src = cr;
        var dest = spec.Fit == "cover" ? slot : Contain(slot, src.Width / src.Height, node.Text == "top");
        if (spec.Fit == "cover") src = CoverSource(src, slot.Width / slot.Height);

        if (spec.Shadow != "none") CardPainter.Shadow(ctx.Canvas, dest, radius, t, spec.Shadow == "hard" ? 1.4f : 1f);
        var c = ctx.Canvas;
        c.Save();
        c.ClipRoundRect(new SKRoundRect(dest, radius), SKClipOperation.Intersect, true);
        using var paint = new SKPaint { IsAntialias = true };
        c.DrawImage(image, src, dest, new SKSamplingOptions(SKCubicResampler.Mitchell), paint);
        c.Restore();

        using var border = new SKPaint { Color = t.BorderStrong, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.25f * t.Unit };
        c.DrawRoundRect(dest, radius, radius, border);
        if (spec.Kind == "video") VideoBadge(ctx, dest);
        _ = state;
    }

    /// <summary>The image to show: a (redacted) take frame, a file, or null with a caption for the placeholder.</summary>
    static SKImage? Source(SlidePaintContext ctx, SlideMediaSpec spec, out string label)
    {
        switch (spec.Kind)
        {
            case "image":
            case "video":
            {
                label = spec.Path ?? spec.Kind;
                if (spec.Path is null) return null;
                var path = ctx.Slide.ResolveAssetPath(spec.Path);
                if (spec.Kind == "video")
                {
                    ctx.WarnOnce($"video \"{spec.Path}\": playback inside slides is not supported yet; showing a poster placeholder.");
                    return null;
                }
                var logo = SlideLogos.Load(path, null);
                if (logo is null) ctx.WarnOnce($"image \"{spec.Path}\" not found or unreadable ({path}).");
                return logo?.Image is { } img ? SKImage.FromBitmap(SKBitmap.FromImage(img)) : RasterizeSvg(logo);
            }
            default:
            {
                var at = spec.TakeSeconds ?? 0;
                if (spec.Kind == "clip" && spec.TakeEndSeconds is { } end && end > at)
                {
                    var span = end - at;
                    var local = ctx.Time * spec.Speed;
                    at += spec.Loop ? local % span : Math.Min(local, span);
                }
                label = string.Create(CultureInfo.InvariantCulture, $"frame at take {at:0.0#}s");
                return ctx.Frames is null ? null : TakeFrame(ctx.Frames, ctx.Events, at);
            }
        }
    }

    static SKImage? RasterizeSvg(SlideLogo? logo)
    {
        if (logo is null) return null;
        var size = logo.Size;
        var scale = 1600f / Math.Max(size.Width, size.Height);
        var info = new SKImageInfo(Math.Max(1, (int)(size.Width * scale)), Math.Max(1, (int)(size.Height * scale)));
        using var surface = SKSurface.Create(info);
        logo.Draw(surface.Canvas, new SKRect(0, 0, info.Width, info.Height), 1f);
        return surface.Snapshot();
    }

    /// <summary>A frame of the raw footage with the take's active redactions burnt in (privacy: never show unredacted pixels).</summary>
    internal static SKImage TakeFrame(IVideoFrameSource frames, IReadOnlyList<TakeEvent>? events, double t)
    {
        var raw = frames.GetFrameAtTime(t);
        var info = new SKImageInfo(raw.Width, raw.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var bmp = new SKBitmap(info);
        Marshal.Copy(raw.BgraPixels, 0, bmp.GetPixels(), raw.BgraPixels.Length);
        using var surface = SKSurface.Create(info);
        surface.Canvas.DrawBitmap(bmp, 0, 0);
        if (events is { Count: > 0 })
        {
            var timeline = new TakeTimeline(events);
            EffectsRenderer.ApplyFootageSpaceRedactions(surface.Canvas, bmp, t, timeline.ActiveDirectives(t), events);
        }
        return surface.Snapshot();
    }

    /// <summary><c>crop rect(x, y, w, h)</c>, or the rect a target resolved to in the take nearest the frame time.</summary>
    static SKRect? CropRect(SlidePaintContext ctx, SlideMediaSpec spec, int width, int height)
    {
        SKRect? r = null;
        if (spec.CropRect is [var x, var y, var w, var h]) r = SKRect.Create(x, y, w, h);
        else if (spec.CropTarget is { } target)
        {
            r = ResolveTarget(ctx.Events, target, spec.TakeSeconds ?? 0);
            if (r is null && ctx.Frames is not null) ctx.WarnOnce($"crop: target {target} was not resolved in this take; showing the whole frame.");
            if (r is { } found)
            {
                var pad = Math.Max(12f, Math.Min(found.Width, found.Height) * 0.08f);
                found.Inflate(pad, pad);
                r = found;
            }
        }
        if (r is not { } rect) return null;
        rect.Intersect(new SKRect(0, 0, width, height));
        return rect.Width >= 2 && rect.Height >= 2 ? rect : null;
    }

    internal static SKRect? ResolveTarget(IReadOnlyList<TakeEvent>? events, string selector, double t)
    {
        if (events is null) return null;
        var key = Normalize(selector);
        var name = Quoted(selector);
        var best = events.OfType<TargetResolvedEvent>()
            .Where(e => e.Rect is { Count: 4 } && (Normalize(e.Selector) == key || (name is not null && Normalize(e.Selector).Contains(Normalize(name), StringComparison.Ordinal))))
            .OrderBy(e => Math.Abs(e.T - t) + (e.T > t ? 0.25 : 0))
            .FirstOrDefault();
        return best?.Rect is { } rr ? SKRect.Create(rr[0], rr[1], rr[2], rr[3]) : null;
    }

    static string Normalize(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    static string? Quoted(string s)
    {
        var a = s.IndexOf('"', StringComparison.Ordinal);
        var b = s.LastIndexOf('"');
        return a >= 0 && b > a ? s[(a + 1)..b] : null;
    }

    static SKRect Contain(SKRect slot, float aspect, bool top = false)
    {
        var w = slot.Width;
        var h = w / aspect;
        if (h > slot.Height)
        {
            h = slot.Height;
            w = h * aspect;
        }
        return SKRect.Create(slot.MidX - w / 2, top ? slot.Top : slot.MidY - h / 2, w, h);
    }

    static SKRect CoverSource(SKRect src, float destAspect)
    {
        var srcAspect = src.Width / src.Height;
        if (srcAspect > destAspect)
        {
            var w = src.Height * destAspect;
            return SKRect.Create(src.MidX - w / 2, src.Top, w, src.Height);
        }
        var h = src.Width / destAspect;
        return SKRect.Create(src.Left, src.MidY - h / 2, src.Width, h);
    }

    /// <summary>Draws <paramref name="image"/> filling <paramref name="dest"/> (centre-cropped, aspect kept).</summary>
    public static void DrawCover(SKCanvas canvas, SKImage image, SKRect dest, SKPaint? paint = null)
    {
        var src = CoverSource(new SKRect(0, 0, image.Width, image.Height), dest.Width / dest.Height);
        canvas.DrawImage(image, src, dest, new SKSamplingOptions(SKCubicResampler.Mitchell), paint);
    }

    /// <summary>A designed stand-in when no footage is available (exports without a take): it still reads as a screenshot slot.</summary>
    static void Placeholder(SlidePaintContext ctx, SKRect slot, float radius, string label, bool video, bool top = false)
    {
        var t = ctx.Theme;
        var rect = Contain(slot, 16f / 10f, top);
        CardPainter.Shadow(ctx.Canvas, rect, radius, t, 0.8f);
        var c = ctx.Canvas;
        using var fill = new SKPaint { IsAntialias = true };
        fill.Shader = SKShader.CreateLinearGradient(new SKPoint(rect.Left, rect.Top), new SKPoint(rect.Right, rect.Bottom),
            [SlideTheme.Mix(t.Surface, t.Accent, 0.08f), t.Surface], [0, 1], SKShaderTileMode.Clamp);
        c.DrawRoundRect(rect, radius, radius, fill);

        // Window chrome: three dots and a title bar, so the slot reads as "a screenshot goes here".
        var bar = 40f * t.Unit;
        using var line = new SKPaint { Color = t.Border, IsAntialias = true, StrokeWidth = t.Unit, Style = SKPaintStyle.Stroke };
        c.DrawLine(rect.Left, rect.Top + bar, rect.Right, rect.Top + bar, line);
        using var dot = new SKPaint { Color = t.BorderStrong, IsAntialias = true };
        for (var i = 0; i < 3; i++) c.DrawCircle(rect.Left + 22f * t.Unit + i * 18f * t.Unit, rect.Top + bar / 2, 5f * t.Unit, dot);

        var s = Math.Min(rect.Height * 0.2f, 72f * t.Unit);
        SlideIcons.Draw(c, video ? "lucide:clapperboard" : "lucide:image", SKRect.Create(rect.MidX - s / 2, rect.MidY - s * 0.8f + bar / 2, s, s), t.Muted, null, null);
        var style = SlideStyles.Label(t, t.Muted) with { Align = Text.SlideTextAlign.Center };
        var block = Text.SlideTextLayout.Layout(label, style, rect.Width - 40 * t.Unit);
        TextPainter.DrawStatic(c, block, rect.Left + 20 * t.Unit, rect.MidY + s * 0.45f + bar / 2, t.Muted);
        using var border = new SKPaint { Color = t.BorderStrong, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.25f * t.Unit };
        c.DrawRoundRect(rect, radius, radius, border);
        if (video) VideoBadge(ctx, rect);
    }

    static void VideoBadge(SlidePaintContext ctx, SKRect rect)
    {
        var t = ctx.Theme;
        var h = 34f * t.Unit;
        var badge = SKRect.Create(rect.Left + 16 * t.Unit, rect.Bottom - h - 16 * t.Unit, 104 * t.Unit, h);
        using var bg = new SKPaint { Color = SKColors.Black.WithAlpha(170), IsAntialias = true };
        ctx.Canvas.DrawRoundRect(badge, h / 2, h / 2, bg);
        SlideIcons.Draw(ctx.Canvas, "lucide:play", SKRect.Create(badge.Left + 12 * t.Unit, badge.MidY - 8 * t.Unit, 16 * t.Unit, 16 * t.Unit), SKColors.White, null, null);
        var block = Text.SlideTextLayout.Layout("VIDEO", SlideStyles.Label(t, SKColors.White), 80 * t.Unit);
        TextPainter.DrawStatic(ctx.Canvas, block, badge.Left + 36 * t.Unit, badge.MidY - block.Height / 2, SKColors.White);
    }

    /// <summary>A Lottie animation (Skottie), looping, fitted into the node.</summary>
    public static void Lottie(SlidePaintContext ctx, SlideNode node)
    {
        var el = node.Data as SlideElement;
        var file = el?.Media?.Path ?? el?.Text ?? node.Text;
        if (string.IsNullOrWhiteSpace(file)) return;
        var path = ctx.Slide.ResolveAssetPath(file);
        var anim = LoadLottie(path);
        if (anim is null)
        {
            ctx.WarnOnce($"lottie \"{file}\" not found or invalid ({path}).");
            Placeholder(ctx, node.Rect, node.Radius, Path.GetFileName(file), video: false);
            return;
        }
        DrawLottie(ctx.Canvas, anim, node.Rect, ctx.Time * (el?.Media?.Speed ?? 1));
    }

    internal static Animation? LoadLottie(string path) =>
        Lotties.GetOrAdd(path, p => File.Exists(p) && Animation.TryCreate(p, out var a) ? a : null);

    internal static void DrawLottie(SKCanvas canvas, Animation anim, SKRect rect, double seconds)
    {
        var duration = Math.Max(0.01, anim.Duration.TotalSeconds);
        lock (anim)
        {
            anim.SeekFrameTime(seconds % duration);
            var size = anim.Size;
            var fit = Contain(rect, size.Width / Math.Max(1, size.Height));
            anim.Render(canvas, fit);
        }
    }
}
