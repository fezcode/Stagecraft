using System.Text.Json;
using SkiaSharp;
using Stagecraft.Render.Themes;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Queries;

namespace Stagecraft.Render.Overlays;

/// <summary>
/// Renders <c>caption</c> (<c>lower-third</c>, <c>subtitle</c>, <c>bubble</c>, <c>tag</c>),
/// <c>callout</c> (with 8-side auto-placement to avoid covering target &amp; cursor), and <c>title-card</c>
/// directives with optional <c>typewriter|words|fade</c> animation (spec 03 §7).
/// </summary>
public static class CaptionAndCalloutRenderer
{
    public static void Draw(
        SKCanvas canvas,
        int canvasWidth,
        int canvasHeight,
        double sourceTime,
        IReadOnlyList<DirectiveSlice> activeDirectives,
        FractionalPoint? cursorCapturePos,
        RenderTheme theme,
        Func<double, double, SKPoint> toCanvasPoint)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(activeDirectives);
        ArgumentNullException.ThrowIfNull(theme);
        ArgumentNullException.ThrowIfNull(toCanvasPoint);

        foreach (var slice in activeDirectives)
        {
            var d = slice.Event;
            var dur = Math.Max(0.2, slice.End - slice.Start);
            var localT = Math.Max(0.0, sourceTime - slice.Start);
            var progress = Math.Clamp(localT / dur, 0.0, 1.0);

            if (d.Name == "caption")
            {
                DrawCaption(canvas, canvasWidth, canvasHeight, d.Args, localT, dur, progress, theme, toCanvasPoint, d.Point);
            }
            else if (d.Name == "callout")
            {
                DrawCallout(canvas, canvasWidth, canvasHeight, d.Args, d.Point, d.Rect, cursorCapturePos, theme, toCanvasPoint);
            }
            else if (d.Name == "title-card")
            {
                DrawTitleCard(canvas, canvasWidth, canvasHeight, d.Args, localT, dur, theme);
            }
        }
    }

    static void DrawCaption(
        SKCanvas canvas,
        int canvasW,
        int canvasH,
        IReadOnlyDictionary<string, JsonElement> args,
        double localT,
        double dur,
        double progress,
        RenderTheme theme,
        Func<double, double, SKPoint> toCanvasPoint,
        IReadOnlyList<int>? point)
    {
        var fullText = TryString(args, "text") ?? TryString(args, "title") ?? "";
        if (string.IsNullOrEmpty(fullText)) return;

        var style = (TryString(args, "style") ?? "lower-third").ToLowerInvariant();
        var anim = (TryString(args, "animate") ?? "fade").ToLowerInvariant();
        var visibleText = ApplyTextAnimation(fullText, anim, progress);

        var alpha = ComputeFadeAlpha(localT, dur);
        using var typeface = SKTypeface.FromFamilyName(theme.FontDisplay, SKFontStyle.Bold);
        using var font = new SKFont(typeface, style == "tag" ? 15f : 22f);
        var textWidth = font.MeasureText(visibleText);

        var padX = 22f;
        var boxW = textWidth + padX * 2f;
        var boxH = style == "tag" ? 34f : 48f;

        float bx = (canvasW - boxW) * 0.5f;
        float by = canvasH - boxH - 68f;
        if (style is "bubble" or "tag" && point is { Count: >= 2 })
        {
            var anchor = toCanvasPoint(point[0], point[1]);
            bx = Math.Clamp(anchor.X - boxW * 0.5f, 16f, canvasW - boxW - 16f);
            by = Math.Clamp(anchor.Y - boxH - 18f, 16f, canvasH - boxH - 16f);
        }

        var rect = new SKRect(bx, by, bx + boxW, by + boxH);
        var bg = RenderTheme.ParseColor(theme.Paper, (byte)(alpha * 0.88f));
        var accent = RenderTheme.ParseColor(theme.Accent, alpha);
        var ink = RenderTheme.ParseColor(theme.Ink, alpha);

        using var bgPaint = new SKPaint { Color = bg, IsAntialias = true, Style = SKPaintStyle.Fill };
        using var borderPaint = new SKPaint { Color = accent, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2f };
        using var textPaint = new SKPaint { Color = ink, IsAntialias = true };

        canvas.DrawRoundRect(rect, 12f, 12f, bgPaint);
        canvas.DrawRoundRect(rect, 12f, 12f, borderPaint);
        canvas.DrawText(visibleText, bx + padX, by + boxH * 0.66f, SKTextAlign.Left, font, textPaint);
    }

    static void DrawCallout(
        SKCanvas canvas,
        int canvasW,
        int canvasH,
        IReadOnlyDictionary<string, JsonElement> args,
        IReadOnlyList<int>? point,
        IReadOnlyList<int>? rect,
        FractionalPoint? cursorPos,
        RenderTheme theme,
        Func<double, double, SKPoint> toCanvasPoint)
    {
        var text = TryString(args, "text") ?? "";
        if (string.IsNullOrEmpty(text)) return;

        var tx = point is { Count: >= 2 } ? point[0] : (rect is { Count: >= 4 } ? rect[0] + rect[2] / 2.0 : canvasW * 0.5);
        var ty = point is { Count: >= 2 } ? point[1] : (rect is { Count: >= 4 } ? rect[1] + rect[3] / 2.0 : canvasH * 0.5);
        var targetPt = toCanvasPoint(tx, ty);
        var cursorPt = cursorPos is { } cp ? toCanvasPoint(cp.X, cp.Y) : new SKPoint(-1000, -1000);

        using var typeface = SKTypeface.FromFamilyName(theme.FontUi, SKFontStyle.Bold);
        using var font = new SKFont(typeface, 17f);
        var boxW = font.MeasureText(text) + 28f;
        var boxH = 38f;

        var boxRect = ChooseSafeCalloutRect(targetPt, cursorPt, boxW, boxH, canvasW, canvasH);
        var accent = RenderTheme.ParseColor(theme.Accent);
        var paper = RenderTheme.ParseColor(theme.Paper, 235);
        var ink = RenderTheme.ParseColor(theme.Ink);

        // Curved arrow from box center to targetPt
        using (var arrowPaint = new SKPaint
        {
            Color = accent,
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2.5f,
        })
        {
            using var path = new SKPath();
            var startX = boxRect.MidX;
            var startY = boxRect.MidY;
            var ctrlX = (startX + targetPt.X) * 0.5f;
            var ctrlY = startY;
            path.MoveTo(startX, startY);
            path.QuadTo(ctrlX, ctrlY, targetPt.X, targetPt.Y);
            canvas.DrawPath(path, arrowPaint);
        }

        using var bgPaint = new SKPaint { Color = paper, IsAntialias = true, Style = SKPaintStyle.Fill };
        using var borderPaint = new SKPaint { Color = accent, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2f };
        using var textPaint = new SKPaint { Color = ink, IsAntialias = true };

        canvas.DrawRoundRect(boxRect, 9f, 9f, bgPaint);
        canvas.DrawRoundRect(boxRect, 9f, 9f, borderPaint);
        canvas.DrawText(text, boxRect.Left + 14f, boxRect.Top + boxH * 0.67f, SKTextAlign.Left, font, textPaint);
    }

    public static SKRect ChooseSafeCalloutRect(SKPoint targetPt, SKPoint cursorPt, float boxW, float boxH, int canvasW, int canvasH)
    {
        // Try 8 directions around targetPt and pick the first within safe margins that avoids cursorPt (spec 03 §7)
        (float Dx, float Dy)[] offsets =
        [
            (0f, -64f), (0f, 64f), (-boxW * 0.7f - 40f, 0f), (boxW * 0.7f + 40f, 0f),
            (-boxW * 0.6f, -56f), (boxW * 0.6f, -56f), (-boxW * 0.6f, 56f), (boxW * 0.6f, 56f),
        ];

        const float margin = 16f;
        foreach (var (dx, dy) in offsets)
        {
            var cx = targetPt.X + dx;
            var cy = targetPt.Y + dy;
            var candidate = new SKRect(cx - boxW * 0.5f, cy - boxH * 0.5f, cx + boxW * 0.5f, cy + boxH * 0.5f);
            if (candidate.Left >= margin && candidate.Right <= canvasW - margin &&
                candidate.Top >= margin && candidate.Bottom <= canvasH - margin &&
                !candidate.Contains(cursorPt.X, cursorPt.Y))
            {
                return candidate;
            }
        }

        var clampedX = Math.Clamp(targetPt.X - boxW * 0.5f, margin, Math.Max(margin, canvasW - boxW - margin));
        var clampedY = Math.Clamp(targetPt.Y - boxH - 40f, margin, Math.Max(margin, canvasH - boxH - margin));
        return new SKRect(clampedX, clampedY, clampedX + boxW, clampedY + boxH);
    }

    static void DrawTitleCard(
        SKCanvas canvas,
        int canvasW,
        int canvasH,
        IReadOnlyDictionary<string, JsonElement> args,
        double localT,
        double dur,
        RenderTheme theme)
    {
        var title = TryString(args, "title") ?? TryString(args, "text") ?? "";
        var subtitle = TryString(args, "subtitle") ?? "";
        var alpha = ComputeFadeAlpha(localT, dur);

        using var dimPaint = new SKPaint { Color = new SKColor(8, 10, 16, (byte)(alpha * 0.72f)) };
        canvas.DrawRect(0, 0, canvasW, canvasH, dimPaint);

        var ink = RenderTheme.ParseColor(theme.Ink, alpha);
        var muted = RenderTheme.ParseColor(theme.Muted, alpha);
        using var titleFace = SKTypeface.FromFamilyName(theme.FontDisplay, SKFontStyle.Bold);
        using var titleFont = new SKFont(titleFace, 42f);
        using var titlePaint = new SKPaint { Color = ink, IsAntialias = true };

        canvas.DrawText(title, canvasW * 0.5f, canvasH * 0.48f, SKTextAlign.Center, titleFont, titlePaint);
        if (!string.IsNullOrEmpty(subtitle))
        {
            using var subFont = new SKFont(titleFace, 22f);
            using var subPaint = new SKPaint { Color = muted, IsAntialias = true };
            canvas.DrawText(subtitle, canvasW * 0.5f, canvasH * 0.48f + 40f, SKTextAlign.Center, subFont, subPaint);
        }
    }

    static string ApplyTextAnimation(string text, string anim, double progress)
    {
        if (anim == "typewriter")
        {
            var count = Math.Clamp((int)Math.Ceiling(progress * 2.0 * text.Length), 1, text.Length);
            return text[..count];
        }
        if (anim == "words")
        {
            var words = text.Split(' ');
            var count = Math.Clamp((int)Math.Ceiling(progress * 2.0 * words.Length), 1, words.Length);
            return string.Join(' ', words.Take(count));
        }
        return text;
    }

    static byte ComputeFadeAlpha(double localT, double dur)
    {
        var fadeIn = Math.Clamp(localT / 0.18, 0.0, 1.0);
        var fadeOut = Math.Clamp((dur - localT) / 0.18, 0.0, 1.0);
        return (byte)Math.Clamp((int)(Math.Min(fadeIn, fadeOut) * 255), 0, 255);
    }

    static string? TryString(IReadOnlyDictionary<string, JsonElement> args, string key) =>
        args.TryGetValue(key, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;
}
