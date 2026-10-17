using System.Runtime.InteropServices;
using SkiaSharp;
using Stagecraft.Render;
using Stagecraft.Render.Effects;
using Stagecraft.Render.Themes;
using Stagecraft.Render.VideoIo;
using Stagecraft.Slides.Animations;
using Stagecraft.Slides.Layouts;
using Stagecraft.Slides.Model;
using Stagecraft.Timeline.Events;
using Stagecraft.Timeline.Queries;

namespace Stagecraft.Slides.Rendering;

/// <summary>
/// Pure-function-of-time compositor for PowerPoint-grade hero slides (spec 04):
/// renders all 11 layouts, staggered animations, morph continuity, take frame media, vector icons, key-chord chips, and QR codes.
/// </summary>
public static class SlideCompositor
{
    /// <summary>
    /// Callback matching <c>SlideDirectiveRenderCallback</c> in <c>Stagecraft.Render.Compositor.FrameCompositor</c>.
    /// </summary>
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
        var slide = SlideParser.FromDirectiveEvent(slideDirective);
        SlideDefinition? prevSlide = null;
        if (slide.MorphFromPrevious)
        {
            var prevEvt = events.OfType<DirectiveEvent>()
                .Where(d => d.Name == "slide" && d.T < slideDirective.T - 1e-3)
                .OrderBy(d => d.T)
                .LastOrDefault();
            if (prevEvt is not null)
            {
                prevSlide = SlideParser.FromDirectiveEvent(prevEvt);
            }
        }

        RenderSlide(canvas, canvasWidth, canvasHeight, slide, localElapsedSeconds, theme, frameSource, events, prevSlide, warningsOut: null);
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
        List<string>? warningsOut = null)
    {
        var info = new SKImageInfo(canvasWidth, canvasHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        RenderSlide(surface.Canvas, canvasWidth, canvasHeight, slide, elapsedSeconds, theme, frameSource, events, previousSlide, warningsOut);

        using var snap = surface.Snapshot();
        var bytes = new byte[canvasWidth * canvasHeight * 4];
        var gc = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            snap.ReadPixels(info, gc.AddrOfPinnedObject(), canvasWidth * 4, 0, 0);
        }
        finally
        {
            gc.Free();
        }
        return new RawCanvasFrame(canvasWidth, canvasHeight, bytes);
    }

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
        List<string>? warningsOut = null)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(slide);
        ArgumentNullException.ThrowIfNull(theme);

        var layout = SlideLayoutEngine.Compute(slide, canvasWidth, canvasHeight);
        ComputedSlideLayout? prevLayout = previousSlide is not null && slide.MorphFromPrevious
            ? SlideLayoutEngine.Compute(previousSlide, canvasWidth, canvasHeight)
            : null;
        var morphMatches = previousSlide is not null && slide.MorphFromPrevious
            ? SlideMorpher.MatchElements(previousSlide, slide)
            : [];

        SlideBackgroundRenderer.DrawBackground(canvas, layout.Bounds, slide, theme, elapsedSeconds, frameSource);

        var scale = canvasHeight / 1080f;
        var displaySize = Math.Max(24f, 64f * scale);
        var titleSize = Math.Max(20f, 48f * scale);
        var subtitleSize = Math.Max(15f, 26f * scale);
        var bodySize = Math.Max(14f, 22f * scale);

        SKRect ResolveSlot(string slotName, SlideElement? el)
        {
            var targetRect = layout.Slots.TryGetValue(slotName, out var r) ? r : layout.Bounds;
            if (prevLayout is not null && el is not null && elapsedSeconds < slide.TransitionDurationSeconds)
            {
                var matched = morphMatches.FirstOrDefault(m => ReferenceEquals(m.To, el));
                if (matched.From is not null && prevLayout.Slots.TryGetValue(matched.From.Verb, out var fromRect))
                {
                    var p = Math.Clamp(elapsedSeconds / Math.Max(0.1, slide.TransitionDurationSeconds), 0.0, 1.0);
                    return SlideMorpher.InterpolateRect(fromRect, targetRect, p);
                }
            }
            return targetRect;
        }

        switch (layout.LayoutName)
        {
            case "hero":
            {
                if (slide.FirstElement("kicker") is { } kicker)
                {
                    DrawAnimatedTextSlot(canvas, ResolveSlot("kicker", kicker), kicker, "kicker", slide, elapsedSeconds, subtitleSize * 0.82f, theme.Accent, theme, SKTextAlign.Center, bold: true, warningsOut);
                }
                if (slide.FirstElement("title") is { } title)
                {
                    DrawAnimatedTextSlot(canvas, ResolveSlot("title", title), title, "title", slide, elapsedSeconds, displaySize, theme.Ink, theme, SKTextAlign.Center, bold: true, warningsOut);
                }
                if (slide.FirstElement("subtitle") is { } sub)
                {
                    DrawAnimatedTextSlot(canvas, ResolveSlot("subtitle", sub), sub, "subtitle", slide, elapsedSeconds, subtitleSize, theme.Muted, theme, SKTextAlign.Center, bold: false, warningsOut);
                }
                break;
            }

            case "feature":
            {
                if (slide.FirstElement("icon") is { } iconEl && layout.Slots.TryGetValue("icon", out var iconRect))
                {
                    var state = SlideAnimationEngine.Evaluate(slide, "icon", iconEl.Id, elapsedSeconds, slide.DurationSeconds);
                    DrawVectorIconBadge(canvas, iconRect, iconEl.Icon ?? "lucide:sparkles", theme, state);
                }
                if (slide.FirstElement("title") is { } title)
                {
                    DrawAnimatedTextSlot(canvas, ResolveSlot("title", title), title, "title", slide, elapsedSeconds, titleSize, theme.Ink, theme, SKTextAlign.Left, bold: true, warningsOut);
                }
                if (slide.FirstElement("bullets") is { } bullets && layout.Slots.TryGetValue("bullets", out var bulRect))
                {
                    DrawBulletsList(canvas, bulRect, bullets, slide, elapsedSeconds, bodySize, theme);
                }
                if (slide.FirstElement("chip") is { } chip && layout.Slots.TryGetValue("chip", out var chipRect))
                {
                    var state = SlideAnimationEngine.Evaluate(slide, "chip", chip.Id, elapsedSeconds, slide.DurationSeconds);
                    DrawKeyChip(canvas, chipRect, chip, theme, state);
                }
                if ((slide.FirstElement("media") ?? slide.FirstElement("image")) is { } media && layout.Slots.TryGetValue("media", out var mediaRect))
                {
                    var state = SlideAnimationEngine.Evaluate(slide, "media", media.Id, elapsedSeconds, slide.DurationSeconds);
                    DrawTakeMediaSlot(canvas, mediaRect, media, theme, state, frameSource, events);
                }
                break;
            }

            case "split":
            {
                var divState = SlideAnimationEngine.Evaluate(slide, "divider", null, elapsedSeconds, slide.DurationSeconds);
                if (slide.FirstElement("left") is { } leftEl && layout.Slots.TryGetValue("left", out var leftRect))
                {
                    DrawSplitHalf(canvas, leftRect, leftEl, slide, elapsedSeconds, bodySize, theme, frameSource, events);
                }
                if (slide.FirstElement("right") is { } rightEl && layout.Slots.TryGetValue("right", out var rightRect))
                {
                    DrawSplitHalf(canvas, rightRect, rightEl, slide, elapsedSeconds, bodySize, theme, frameSource, events);
                }
                // Divider line between left and right
                if (layout.Slots.TryGetValue("left", out var lr) && layout.Slots.TryGetValue("right", out var rr))
                {
                    var midX = (lr.Right + rr.Left) * 0.5f;
                    var h = (lr.Bottom - lr.Top) * divState.MaskProgress;
                    using var divPaint = new SKPaint
                    {
                        Color = RenderTheme.ParseColor(theme.Accent, (byte)(210 * divState.Opacity)),
                        StrokeWidth = 3f,
                        IsAntialias = true,
                    };
                    canvas.DrawLine(midX, lr.Top, midX, lr.Top + h, divPaint);
                }
                break;
            }

            case "steps":
            case "timeline":
            {
                if (slide.FirstElement("title") is { } title)
                {
                    DrawAnimatedTextSlot(canvas, ResolveSlot("title", title), title, "title", slide, elapsedSeconds, titleSize, theme.Ink, theme, SKTextAlign.Left, bold: true, warningsOut);
                }
                var items = slide.FirstElement("bullets")?.Items ?? slide.Elements.Where(e => e.Verb is "label" or "stat" or "text").Select(e => e.Text).ToList();
                for (var i = 0; i < Math.Min(items.Count, layout.ItemSlots.Count); i++)
                {
                    var slot = layout.ItemSlots[i];
                    var state = SlideAnimationEngine.Evaluate(slide, "bullets", null, elapsedSeconds, slide.DurationSeconds, staggerIndex: i);
                    DrawStepOrTimelineCard(canvas, slot, i + 1, items[i], bodySize, theme, state, isTimeline: layout.LayoutName == "timeline");
                }
                break;
            }

            case "grid":
            {
                if (slide.FirstElement("title") is { } title)
                {
                    DrawAnimatedTextSlot(canvas, ResolveSlot("title", title), title, "title", slide, elapsedSeconds, titleSize, theme.Ink, theme, SKTextAlign.Left, bold: true, warningsOut);
                }
                var items = slide.FirstElement("bullets")?.Items ?? slide.Elements.Where(e => e.Verb != "title").Select(e => e.Text).ToList();
                for (var i = 0; i < Math.Min(items.Count, layout.ItemSlots.Count); i++)
                {
                    var slot = layout.ItemSlots[i];
                    var state = SlideAnimationEngine.Evaluate(slide, "bullets", null, elapsedSeconds, slide.DurationSeconds, staggerIndex: i);
                    DrawStepOrTimelineCard(canvas, slot, i + 1, items[i], bodySize, theme, state, isTimeline: false);
                }
                break;
            }

            case "code":
            {
                if (slide.FirstElement("title") is { } title)
                {
                    DrawAnimatedTextSlot(canvas, ResolveSlot("title", title), title, "title", slide, elapsedSeconds, titleSize, theme.Ink, theme, SKTextAlign.Left, bold: true, warningsOut);
                }
                if (slide.FirstElement("code") is { } codeEl && layout.Slots.TryGetValue("code", out var codeRect))
                {
                    var state = SlideAnimationEngine.Evaluate(slide, "code", codeEl.Id, elapsedSeconds, slide.DurationSeconds);
                    DrawCodeCard(canvas, codeRect, codeEl, bodySize * 0.85f, theme, state);
                }
                break;
            }

            case "quote":
            {
                if (slide.FirstElement("quote") is { } qEl)
                {
                    var quoted = qEl with { Text = $"“{qEl.Text}”" };
                    DrawAnimatedTextSlot(canvas, ResolveSlot("quote", qEl), quoted, "quote", slide, elapsedSeconds, titleSize * 0.92f, theme.Ink, theme, SKTextAlign.Center, bold: true, warningsOut);
                }
                if (slide.FirstElement("author") is { } aEl)
                {
                    var auth = aEl with { Text = $"— {aEl.Text}" };
                    DrawAnimatedTextSlot(canvas, ResolveSlot("author", aEl), auth, "author", slide, elapsedSeconds, subtitleSize, theme.Accent, theme, SKTextAlign.Center, bold: false, warningsOut);
                }
                break;
            }

            case "stats":
            {
                if (slide.FirstElement("title") is { } title)
                {
                    DrawAnimatedTextSlot(canvas, ResolveSlot("title", title), title, "title", slide, elapsedSeconds, titleSize, theme.Ink, theme, SKTextAlign.Center, bold: true, warningsOut);
                }
                var stats = slide.ElementsOf("stat").ToList();
                for (var i = 0; i < Math.Min(stats.Count, layout.ItemSlots.Count); i++)
                {
                    var slot = layout.ItemSlots[i];
                    var statEl = stats[i];
                    var state = SlideAnimationEngine.Evaluate(slide, "stat", statEl.Id, elapsedSeconds, slide.DurationSeconds, staggerIndex: i);
                    DrawStatCard(canvas, slot, statEl, displaySize * 1.15f, subtitleSize * 0.9f, theme, state);
                }
                break;
            }

            case "end":
            {
                if (slide.FirstElement("logo") is { } logoEl && layout.Slots.TryGetValue("logo", out var logoRect))
                {
                    var state = SlideAnimationEngine.Evaluate(slide, "logo", logoEl.Id, elapsedSeconds, slide.DurationSeconds);
                    DrawVectorIconBadge(canvas, logoRect, "lucide:terminal", theme, state);
                }
                if (slide.FirstElement("title") is { } title)
                {
                    DrawAnimatedTextSlot(canvas, ResolveSlot("title", title), title, "title", slide, elapsedSeconds, titleSize, theme.Ink, theme, SKTextAlign.Center, bold: true, warningsOut);
                }
                if (slide.FirstElement("subtitle") is { } sub)
                {
                    DrawAnimatedTextSlot(canvas, ResolveSlot("subtitle", sub), sub, "subtitle", slide, elapsedSeconds, subtitleSize, theme.Muted, theme, SKTextAlign.Center, bold: false, warningsOut);
                }
                if (slide.FirstElement("qr") is { } qrEl && layout.Slots.TryGetValue("qr", out var qrRect))
                {
                    var state = SlideAnimationEngine.Evaluate(slide, "qr", qrEl.Id, elapsedSeconds, slide.DurationSeconds);
                    DrawQrMatrix(canvas, qrRect, qrEl.Text, theme, state);
                }
                break;
            }

            default: // blank layout + free elements
            {
                foreach (var el in slide.Elements)
                {
                    var fx = (float)((el.Placement?.XPercent ?? 50.0) / 100.0 * canvasWidth);
                    var fy = (float)((el.Placement?.YPercent ?? 50.0) / 100.0 * canvasHeight);
                    var fw = (float)((el.Placement?.WidthPercent ?? 40.0) / 100.0 * canvasWidth);
                    var fh = (float)((el.Placement?.HeightPercent ?? 20.0) / 100.0 * canvasHeight);
                    var rect = new SKRect(fx - fw * 0.5f, fy - fh * 0.5f, fx + fw * 0.5f, fy + fh * 0.5f);
                    var state = SlideAnimationEngine.Evaluate(slide, el.Verb, el.Id, elapsedSeconds, slide.DurationSeconds);

                    if (el.Verb == "shape")
                    {
                        DrawFreeShape(canvas, rect, el, theme, state);
                    }
                    else
                    {
                        DrawAnimatedTextSlot(canvas, rect, el, el.Verb, slide, elapsedSeconds, bodySize, theme.Ink, theme, SKTextAlign.Center, bold: true, warningsOut);
                    }
                }
                break;
            }
        }
    }

    static void DrawAnimatedTextSlot(
        SKCanvas canvas,
        SKRect slot,
        SlideElement element,
        string slotName,
        SlideDefinition slide,
        double elapsed,
        float baseFontSize,
        string colorHex,
        RenderTheme theme,
        SKTextAlign align,
        bool bold,
        List<string>? warningsOut)
    {
        var state = SlideAnimationEngine.Evaluate(slide, slotName, element.Id, elapsed, slide.DurationSeconds);
        if (state.Opacity < 0.01f) return;

        var rawText = SlideAnimationEngine.FormatAnimatedText(element.Text, state);
        if (string.IsNullOrEmpty(rawText)) return;

        using var typeface = SKTypeface.FromFamilyName(
            bold ? theme.FontDisplay : theme.FontBody,
            bold ? SKFontStyle.Bold : SKFontStyle.Normal);

        // Auto-shrink font size when text overflows slot width (spec 04 §10)
        var fontSize = baseFontSize;
        using var font = new SKFont(typeface, fontSize);
        var measured = font.MeasureText(rawText);
        var maxAllowedWidth = Math.Max(40f, slot.Width * 0.96f);
        if (measured > maxAllowedWidth)
        {
            var scaleDown = Math.Max(0.45f, maxAllowedWidth / measured);
            fontSize *= scaleDown;
            font.Size = fontSize;
            warningsOut?.Add($"Slide '{slide.Layout}' slot '{slotName}' overflowed ({measured:0}px > {maxAllowedWidth:0}px); auto-shrunk font to {fontSize:0.0}px.");
        }

        canvas.Save();
        if (state.MaskProgress < 0.999f)
        {
            var clipRect = new SKRect(slot.Left, slot.Top, slot.Left + slot.Width * state.MaskProgress, slot.Bottom);
            canvas.ClipRect(clipRect);
        }

        var tx = align switch
        {
            SKTextAlign.Center => slot.MidX + state.OffsetX,
            SKTextAlign.Right => slot.Right + state.OffsetX,
            _ => slot.Left + state.OffsetX,
        };
        var ty = slot.MidY + fontSize * 0.35f + state.OffsetY;

        canvas.Translate(tx, ty);
        if (Math.Abs(state.RotationDegrees + (element.Placement?.RotateDegrees ?? 0f)) > 0.01f)
        {
            canvas.RotateDegrees(state.RotationDegrees + (element.Placement?.RotateDegrees ?? 0f));
        }
        if (Math.Abs(state.ScaleX - 1f) > 0.001f || Math.Abs(state.ScaleY - 1f) > 0.001f)
        {
            canvas.Scale(state.ScaleX, state.ScaleY);
        }

        var alpha = (byte)Math.Clamp((int)(state.Opacity * 255), 0, 255);
        using var paint = new SKPaint
        {
            Color = RenderTheme.ParseColor(colorHex, alpha),
            IsAntialias = true,
        };
        if (state.BlurSigma > 0.2f)
        {
            paint.ImageFilter = SKImageFilter.CreateBlur(state.BlurSigma, state.BlurSigma);
        }

        canvas.DrawText(rawText, 0, 0, align, font, paint);
        canvas.Restore();
    }

    static void DrawBulletsList(
        SKCanvas canvas,
        SKRect slot,
        SlideElement bulletsElement,
        SlideDefinition slide,
        double elapsed,
        float fontSize,
        RenderTheme theme)
    {
        var items = bulletsElement.Items;
        if (items.Count == 0) return;

        using var typeface = SKTypeface.FromFamilyName(theme.FontBody, SKFontStyle.Normal);
        using var font = new SKFont(typeface, fontSize);
        var rowH = Math.Min(fontSize * 2.1f, slot.Height / Math.Max(1, items.Count));

        for (var i = 0; i < items.Count; i++)
        {
            var state = SlideAnimationEngine.Evaluate(slide, "bullets", bulletsElement.Id, elapsed, slide.DurationSeconds, staggerIndex: i);
            if (state.Opacity < 0.01f) continue;

            var alpha = (byte)Math.Clamp((int)(state.Opacity * 255), 0, 255);
            var y = slot.Top + (i + 0.65f) * rowH + state.OffsetY;
            var x = slot.Left + state.OffsetX;

            using var dotPaint = new SKPaint { Color = RenderTheme.ParseColor(theme.Accent, alpha), IsAntialias = true, Style = SKPaintStyle.Fill };
            using var txtPaint = new SKPaint { Color = RenderTheme.ParseColor(theme.Ink, alpha), IsAntialias = true };

            canvas.DrawCircle(x + 8f, y - fontSize * 0.32f, 5f, dotPaint);
            canvas.DrawText(items[i], x + 26f, y, SKTextAlign.Left, font, txtPaint);
        }
    }

    static void DrawVectorIconBadge(SKCanvas canvas, SKRect rect, string iconSpec, RenderTheme theme, ElementAnimationState state)
    {
        if (state.Opacity < 0.01f) return;
        var alpha = (byte)Math.Clamp((int)(state.Opacity * 255), 0, 255);

        canvas.Save();
        canvas.Translate(rect.MidX + state.OffsetX, rect.MidY + state.OffsetY);
        canvas.Scale(state.ScaleX, state.ScaleY);

        var r = Math.Min(rect.Width, rect.Height) * 0.5f;
        var badgeRect = new SKRect(-r, -r, r, r);
        using var bgPaint = new SKPaint { Color = RenderTheme.ParseColor(theme.Accent, (byte)(alpha * 0.22f)), IsAntialias = true, Style = SKPaintStyle.Fill };
        using var strokePaint = new SKPaint
        {
            Color = RenderTheme.ParseColor(theme.Accent, alpha),
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2.5f,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
        };
        canvas.DrawRoundRect(badgeRect, 12f, 12f, bgPaint);

        // Draw crisp vector icon glyph inside badge
        var s = r * 0.45f;
        if (iconSpec.Contains("merge", StringComparison.OrdinalIgnoreCase))
        {
            canvas.DrawCircle(-s * 0.6f, -s * 0.6f, 3.5f, strokePaint);
            canvas.DrawCircle(-s * 0.6f, s * 0.6f, 3.5f, strokePaint);
            canvas.DrawCircle(s * 0.6f, 0f, 3.5f, strokePaint);
            canvas.DrawLine(-s * 0.6f, -s * 0.4f, -s * 0.6f, s * 0.4f, strokePaint);
            canvas.DrawLine(-s * 0.4f, -s * 0.5f, s * 0.4f, 0f, strokePaint);
        }
        else
        {
            // Terminal / chevron prompt glyph
            canvas.DrawLine(-s * 0.6f, -s * 0.4f, -s * 0.1f, 0f, strokePaint);
            canvas.DrawLine(-s * 0.1f, 0f, -s * 0.6f, s * 0.4f, strokePaint);
            canvas.DrawLine(s * 0.05f, s * 0.4f, s * 0.6f, s * 0.4f, strokePaint);
        }

        canvas.Restore();
    }

    static void DrawKeyChip(SKCanvas canvas, SKRect slot, SlideElement chip, RenderTheme theme, ElementAnimationState state)
    {
        if (state.Opacity < 0.01f) return;
        var alpha = (byte)Math.Clamp((int)(state.Opacity * 255), 0, 255);
        var chord = (chip.KeysChord ?? chip.Text).ToUpperInvariant();
        var label = chip.Label ?? "";

        using var monoFace = SKTypeface.FromFamilyName(theme.FontMono, SKFontStyle.Bold);
        using var font = new SKFont(monoFace, 16f);
        var full = string.IsNullOrEmpty(label) ? chord : $"{chord}  ·  {label}";
        var w = font.MeasureText(full) + 32f;
        var pill = new SKRect(slot.Left + state.OffsetX, slot.Top + state.OffsetY, slot.Left + state.OffsetX + w, slot.Top + state.OffsetY + 38f);

        using var bgPaint = new SKPaint { Color = RenderTheme.ParseColor(theme.Surface, alpha), IsAntialias = true, Style = SKPaintStyle.Fill };
        using var borderPaint = new SKPaint { Color = RenderTheme.ParseColor(theme.Accent, alpha), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f };
        using var txtPaint = new SKPaint { Color = RenderTheme.ParseColor(theme.Ink, alpha), IsAntialias = true };

        canvas.DrawRoundRect(pill, 10f, 10f, bgPaint);
        canvas.DrawRoundRect(pill, 10f, 10f, borderPaint);
        canvas.DrawText(full, pill.MidX, pill.MidY + 6f, SKTextAlign.Center, font, txtPaint);
    }

    static void DrawTakeMediaSlot(
        SKCanvas canvas,
        SKRect slot,
        SlideElement media,
        RenderTheme theme,
        ElementAnimationState state,
        IVideoFrameSource? frameSource,
        IReadOnlyList<TakeEvent>? events)
    {
        if (state.Opacity < 0.01f) return;
        var alpha = (byte)Math.Clamp((int)(state.Opacity * 255), 0, 255);
        var r = new SKRect(slot.Left + state.OffsetX, slot.Top + state.OffsetY, slot.Right + state.OffsetX, slot.Bottom + state.OffsetY);

        if ((media.Media?.Shadow != "none"))
        {
            using var shadowPaint = new SKPaint
            {
                Color = new SKColor(0, 0, 0, (byte)(alpha * 0.55f)),
                IsAntialias = true,
                ImageFilter = SKImageFilter.CreateDropShadowOnly(0, 10f, 18f, 18f, new SKColor(0, 0, 0, (byte)(alpha * 0.65f))),
            };
            canvas.DrawRoundRect(r, (media.Media?.Rounded ?? 12f), (media.Media?.Rounded ?? 12f), shadowPaint);
        }

        canvas.Save();
        using var clip = new SKPath();
        clip.AddRoundRect(r, (media.Media?.Rounded ?? 12f), (media.Media?.Rounded ?? 12f));
        canvas.ClipPath(clip, SKClipOperation.Intersect, antialias: true);

        if (frameSource is not null)
        {
            var t = media.Media?.TakeSeconds ?? 0.0;
            var raw = frameSource.GetFrameAtTime(t);
            var info = new SKImageInfo(raw.Width, raw.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var bmp = new SKBitmap(info);
            Marshal.Copy(raw.BgraPixels, 0, bmp.GetPixels(), raw.BgraPixels.Length);

            if (events is not null)
            {
                var tl = new TakeTimeline(events);
                using var surf = SKSurface.Create(info);
                surf.Canvas.DrawBitmap(bmp, 0, 0);
                EffectsRenderer.ApplyFootageSpaceRedactions(surf.Canvas, bmp, t, tl.ActiveDirectives(t), events);
                using var snap = surf.Snapshot();
                using var paint = new SKPaint { Color = new SKColor(255, 255, 255, alpha) };
                canvas.DrawImage(snap, r, paint);
            }
            else
            {
                using var paint = new SKPaint { Color = new SKColor(255, 255, 255, alpha) };
                canvas.DrawBitmap(bmp, r, paint);
            }
        }
        else
        {
            using var placeholder = new SKPaint { Color = RenderTheme.ParseColor(theme.Surface, alpha), Style = SKPaintStyle.Fill };
            canvas.DrawRect(r, placeholder);
        }

        canvas.Restore();
        using var border = new SKPaint { Color = RenderTheme.ParseColor(theme.Accent, (byte)(alpha * 0.5f)), Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f, IsAntialias = true };
        canvas.DrawRoundRect(r, (media.Media?.Rounded ?? 12f), (media.Media?.Rounded ?? 12f), border);
    }

    static void DrawSplitHalf(
        SKCanvas canvas,
        SKRect slot,
        SlideElement sideElement,
        SlideDefinition slide,
        double elapsed,
        float fontSize,
        RenderTheme theme,
        IVideoFrameSource? frameSource,
        IReadOnlyList<TakeEvent>? events)
    {
        var labelEl = sideElement.Children.FirstOrDefault(c => c.Verb == "label") ?? new SlideElement { Verb = "label", Text = sideElement.Label ?? sideElement.Verb.ToUpperInvariant() };
        var mediaEl = sideElement.Children.FirstOrDefault(c => c.Verb is "media" or "image");

        var labelSlot = new SKRect(slot.Left, slot.Top, slot.Right, slot.Top + 44f);
        var bodySlot = new SKRect(slot.Left, slot.Top + 52f, slot.Right, slot.Bottom);

        DrawAnimatedTextSlot(canvas, labelSlot, labelEl, "label", slide, elapsed, fontSize, theme.Accent, theme, SKTextAlign.Center, bold: true, warningsOut: null);
        if (mediaEl is not null)
        {
            var state = SlideAnimationEngine.Evaluate(slide, "media", mediaEl.Id, elapsed, slide.DurationSeconds);
            DrawTakeMediaSlot(canvas, bodySlot, mediaEl, theme, state, frameSource, events);
        }
    }

    static void DrawStepOrTimelineCard(
        SKCanvas canvas,
        SKRect slot,
        int stepNumber,
        string text,
        float fontSize,
        RenderTheme theme,
        ElementAnimationState state,
        bool isTimeline)
    {
        if (state.Opacity < 0.01f) return;
        var alpha = (byte)Math.Clamp((int)(state.Opacity * 255), 0, 255);
        var card = new SKRect(slot.Left + state.OffsetX, slot.Top + state.OffsetY, slot.Right + state.OffsetX, slot.Bottom + state.OffsetY);

        using var bgPaint = new SKPaint { Color = RenderTheme.ParseColor(theme.Surface, (byte)(alpha * 0.85f)), IsAntialias = true, Style = SKPaintStyle.Fill };
        using var borderPaint = new SKPaint { Color = RenderTheme.ParseColor(theme.Accent, (byte)(alpha * 0.65f)), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f };
        canvas.DrawRoundRect(card, 14f, 14f, bgPaint);
        canvas.DrawRoundRect(card, 14f, 14f, borderPaint);

        using var face = SKTypeface.FromFamilyName(theme.FontDisplay, SKFontStyle.Bold);
        using var numFont = new SKFont(face, fontSize * 1.1f);
        using var bodyFont = new SKFont(face, fontSize * 0.88f);
        using var accentPaint = new SKPaint { Color = RenderTheme.ParseColor(theme.Accent, alpha), IsAntialias = true };
        using var inkPaint = new SKPaint { Color = RenderTheme.ParseColor(theme.Ink, alpha), IsAntialias = true };

        var badgeText = isTimeline ? $"M{stepNumber}" : $"0{stepNumber}";
        canvas.DrawText(badgeText, card.Left + 20f, card.Top + 36f, SKTextAlign.Left, numFont, accentPaint);
        canvas.DrawText(text, card.Left + 20f, card.MidY + 12f, SKTextAlign.Left, bodyFont, inkPaint);
    }

    static void DrawCodeCard(SKCanvas canvas, SKRect slot, SlideElement codeEl, float fontSize, RenderTheme theme, ElementAnimationState state)
    {
        if (state.Opacity < 0.01f) return;
        var alpha = (byte)Math.Clamp((int)(state.Opacity * 255), 0, 255);
        var card = new SKRect(slot.Left + state.OffsetX, slot.Top + state.OffsetY, slot.Right + state.OffsetX, slot.Bottom + state.OffsetY);

        using var bgPaint = new SKPaint { Color = RenderTheme.ParseColor(theme.Surface, alpha), IsAntialias = true, Style = SKPaintStyle.Fill };
        canvas.DrawRoundRect(card, 14f, 14f, bgPaint);

        using var mono = SKTypeface.FromFamilyName(theme.FontMono, SKFontStyle.Normal);
        using var font = new SKFont(mono, fontSize);
        var lines = (codeEl.Text ?? "").Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var lineH = fontSize * 1.55f;

        for (var i = 0; i < lines.Length; i++)
        {
            var lineNo = i + 1;
            var y = card.Top + 32f + i * lineH;
            if (y > card.Bottom - 12f) break;

            var line = lines[i];
            var isHighlighted = codeEl.HighlightLines.Contains(lineNo) || line.StartsWith('+');
            if (isHighlighted)
            {
                var hlRect = new SKRect(card.Left + 8f, y - fontSize, card.Right - 8f, y + fontSize * 0.4f);
                using var hlPaint = new SKPaint { Color = RenderTheme.ParseColor(theme.Accent, (byte)(alpha * 0.22f)), Style = SKPaintStyle.Fill };
                canvas.DrawRoundRect(hlRect, 6f, 6f, hlPaint);
            }

            using var txtPaint = new SKPaint
            {
                Color = RenderTheme.ParseColor(line.StartsWith('-') ? theme.Danger : (line.StartsWith('+') ? theme.Ok : theme.Ink), alpha),
                IsAntialias = true,
            };
            canvas.DrawText(line, card.Left + 24f, y, SKTextAlign.Left, font, txtPaint);
        }
    }

    static void DrawStatCard(
        SKCanvas canvas,
        SKRect slot,
        SlideElement statEl,
        float numberFontSize,
        float labelFontSize,
        RenderTheme theme,
        ElementAnimationState state)
    {
        if (state.Opacity < 0.01f) return;
        var alpha = (byte)Math.Clamp((int)(state.Opacity * 255), 0, 255);
        var card = new SKRect(slot.Left + state.OffsetX, slot.Top + state.OffsetY, slot.Right + state.OffsetX, slot.Bottom + state.OffsetY);

        using var bgPaint = new SKPaint { Color = RenderTheme.ParseColor(theme.Surface, (byte)(alpha * 0.78f)), IsAntialias = true, Style = SKPaintStyle.Fill };
        canvas.DrawRoundRect(card, 16f, 16f, bgPaint);

        var formattedNum = SlideAnimationEngine.FormatCountUpStat(statEl.Text, state.CountUpFactor);
        using var face = SKTypeface.FromFamilyName(theme.FontDisplay, SKFontStyle.Bold);
        using var numFont = new SKFont(face, numberFontSize);
        using var lblFont = new SKFont(face, labelFontSize);
        using var accentPaint = new SKPaint { Color = RenderTheme.ParseColor(theme.Accent, alpha), IsAntialias = true };
        using var mutedPaint = new SKPaint { Color = RenderTheme.ParseColor(theme.Muted, alpha), IsAntialias = true };

        canvas.DrawText(formattedNum, card.MidX, card.MidY - 6f, SKTextAlign.Center, numFont, accentPaint);
        if (!string.IsNullOrEmpty(statEl.Label))
        {
            canvas.DrawText(statEl.Label, card.MidX, card.MidY + labelFontSize * 1.45f, SKTextAlign.Center, lblFont, mutedPaint);
        }
    }

    static void DrawQrMatrix(SKCanvas canvas, SKRect rect, string content, RenderTheme theme, ElementAnimationState state)
    {
        if (state.Opacity < 0.01f) return;
        var alpha = (byte)Math.Clamp((int)(state.Opacity * 255), 0, 255);
        const int cells = 21;
        var cellW = rect.Width / cells;
        var cellH = rect.Height / cells;

        using var bg = new SKPaint { Color = new SKColor(255, 255, 255, alpha), Style = SKPaintStyle.Fill };
        using var fg = new SKPaint { Color = RenderTheme.ParseColor(theme.Paper, alpha), Style = SKPaintStyle.Fill };
        canvas.DrawRoundRect(rect, 8f, 8f, bg);

        var hash = content.GetHashCode(StringComparison.Ordinal);
        for (var r = 1; r < cells - 1; r++)
        {
            for (var c = 1; c < cells - 1; c++)
            {
                var finder = (r < 7 && c < 7) || (r < 7 && c >= cells - 7) || (r >= cells - 7 && c < 7);
                var bit = finder
                    ? (r is 1 or 5 || c is 1 or 5 || (r is >= 2 and <= 4 && c is >= 2 and <= 4))
                    : (((hash ^ (r * 37 + c * 101)) & 1) != 0);
                if (bit)
                {
                    canvas.DrawRect(rect.Left + c * cellW, rect.Top + r * cellH, cellW, cellH, fg);
                }
            }
        }
    }

    static void DrawFreeShape(SKCanvas canvas, SKRect rect, SlideElement el, RenderTheme theme, ElementAnimationState state)
    {
        if (state.Opacity < 0.01f) return;
        var alpha = (byte)Math.Clamp((int)(state.Opacity * 255), 0, 255);
        var fillHex = el.FillColor ?? theme.Accent;
        using var paint = new SKPaint { Color = RenderTheme.ParseColor(fillHex, alpha), IsAntialias = true, Style = SKPaintStyle.Fill };
        if (string.Equals(el.ShapeKind, "circle", StringComparison.OrdinalIgnoreCase))
        {
            canvas.DrawCircle(rect.MidX, rect.MidY, Math.Min(rect.Width, rect.Height) * 0.5f, paint);
        }
        else
        {
            canvas.DrawRoundRect(rect, 12f, 12f, paint);
        }
    }
}
