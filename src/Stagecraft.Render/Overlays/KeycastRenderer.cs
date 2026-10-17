using SkiaSharp;
using Stagecraft.Render.Text;
using Stagecraft.Render.Themes;

namespace Stagecraft.Render.Overlays;

/// <summary>
/// Draws the keycast (spec 03 §6) in three genuinely different styles — <c>pill</c> (key chips in a dark capsule),
/// <c>bar</c> (one wide bar "Ctrl + Shift + P"), <c>minimal</c> (small shadowed text in the corner) — at the bottom,
/// top or next to the cursor, with a 160 ms rise-and-fade entrance and crossfade on replacement.
/// </summary>
public static class KeycastRenderer
{
    public static void Draw(ScreenContext ctx, KeycastTrack track, double t)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(track);
        var visible = track.VisibleAt(t).ToList();
        if (visible.Count == 0) return;
        var u = ctx.Unit;
        var lane = 0f;
        var topLane = 0f;
        foreach (var (entry, opacity, rise) in visible)
        {
            var size = Measure(entry, t, u);
            var style = entry.Style;
            float x, y;
            var lift = (float)((1 - rise) * 14 * u);
            if (style.Style == "minimal")
            {
                x = ctx.Width - 36 * u - size.Width;
                y = ctx.Height - ctx.BottomInset - 30 * u - size.Height + lift;
            }
            else if (style.Position == "top")
            {
                x = (ctx.Width - size.Width) / 2;
                y = ctx.TopInset + 34 * u - lift;
            }
            else if (style.Position == "cursor" && ctx.Cursor is { } c)
            {
                x = Math.Clamp(c.X + 28 * u, 16 * u, ctx.Width - size.Width - 16 * u);
                y = Math.Clamp(c.Y + 34 * u + lift, 16 * u, ctx.Height - size.Height - 16 * u);
            }
            else
            {
                x = (ctx.Width - size.Width) / 2;
                y = ctx.Height - ctx.BottomInset - 34 * u - size.Height + lift;
            }
            var rect = SKRect.Create(x, y, size.Width, size.Height);
            DrawEntry(ctx, entry, t, rect, (float)opacity, u);
            ctx.Occupied.Add(rect);
            if (style.Position == "top" && style.Style != "minimal") topLane = Math.Max(topLane, (float)((size.Height + 34 * u) * opacity));
            else if (style.Position != "cursor" || style.Style == "minimal") lane = Math.Max(lane, (float)((size.Height + 30 * u) * opacity));
        }
        ctx.BottomInset += lane;
        ctx.TopInset += topLane;
    }

    static SKSize Measure(KeycastEntry e, double t, float u)
    {
        switch (e.Style.Style)
        {
            case "minimal":
            {
                using var font = TextKit.Font(FontRole.Ui, 600, 24 * u);
                return new SKSize(TextKit.Width(Text(e, t), font) + (e.Kind == KeycastKind.Mouse ? 26 * u : 0), 30 * u);
            }
            case "bar":
            {
                using var font = TextKit.Font(FontRole.Ui, 600, 30 * u);
                var w = TextKit.Width(Text(e, t), font) + 64 * u + (e.Kind == KeycastKind.Mouse ? 34 * u : 0);
                return new SKSize(Math.Max(300 * u, w), 66 * u);
            }
            default:
            {
                using var font = Font(e, u);
                float inner;
                if (e.Kind == KeycastKind.Chord)
                {
                    inner = e.Keys.Sum(k => Math.Max(46 * u, TextKit.Width(k, font) + 32 * u)) + (e.Keys.Count - 1) * 8 * u;
                }
                else
                {
                    inner = TextKit.Width(Text(e, t), font) + 36 * u + (e.Kind == KeycastKind.Mouse ? 30 * u : 0);
                }
                return new SKSize(Math.Max(inner + 20 * u, 72 * u), 72 * u);
            }
        }
    }

    static SKFont Font(KeycastEntry e, float u) =>
        e.Kind == KeycastKind.Typed ? TextKit.Font(FontRole.Mono, 500, 30 * u) : TextKit.Font(FontRole.Ui, 600, 28 * u);

    static string Text(KeycastEntry e, double t) =>
        e.Kind == KeycastKind.Chord && e.Style.Style == "bar" ? string.Join("  +  ", e.Keys) : e.TextAt(t);

    static void DrawEntry(ScreenContext ctx, KeycastEntry e, double t, SKRect rect, float opacity, float u)
    {
        var canvas = ctx.Canvas;
        var theme = ctx.Theme;
        var fg = RenderTheme.ParseColor(theme.KeycastFg);
        var bg = RenderTheme.ParseColor(theme.KeycastBg);
        switch (e.Style.Style)
        {
            case "minimal":
            {
                using var font = TextKit.Font(FontRole.Ui, 600, 24 * u);
                var x = rect.Left;
                if (e.Kind == KeycastKind.Mouse)
                {
                    MouseGlyph(canvas, new SKRect(x, rect.Top + 4 * u, x + 16 * u, rect.Top + 26 * u), e.Button, fg, theme, opacity);
                    x += 26 * u;
                }
                using var shadow = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, (byte)(170 * opacity)), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 3 * u) };
                var baseline = TextKit.CenteredBaseline(font, rect.Top, rect.Height);
                canvas.DrawText(Text(e, t), x, baseline + 1.5f * u, SKTextAlign.Left, font, shadow);
                TextKit.Draw(canvas, Text(e, t), x, baseline, font, SKColors.White.WithAlpha((byte)(240 * opacity)));
                return;
            }
            case "bar":
            {
                var shape = new SKRoundRect(rect, 16 * u);
                Panels.Glass(canvas, shape, theme, u, opacity, theme.CaptionGlassBlur, ctx.Surface);
                using var accentBar = new SKPaint { IsAntialias = true, Color = theme.ResolveColor("accent").WithAlpha((byte)(255 * opacity)) };
                canvas.DrawRoundRect(new SKRoundRect(SKRect.Create(rect.Left + 14 * u, rect.Bottom - 7 * u, rect.Width - 28 * u, 3 * u), 1.5f * u), accentBar);
                using var font = TextKit.Font(FontRole.Ui, 600, 30 * u);
                var text = Text(e, t);
                var textW = TextKit.Width(text, font) + (e.Kind == KeycastKind.Mouse ? 34 * u : 0);
                var x = rect.MidX - textW / 2;
                if (e.Kind == KeycastKind.Mouse)
                {
                    MouseGlyph(canvas, new SKRect(x, rect.MidY - 13 * u, x + 18 * u, rect.MidY + 13 * u), e.Button, fg, theme, opacity);
                    x += 34 * u;
                }
                TextKit.Draw(canvas, text, x, TextKit.CenteredBaseline(font, rect.Top, rect.Height - 4 * u), font, fg.WithAlpha((byte)(fg.Alpha * opacity)));
                return;
            }
            default:
                DrawPill(canvas, e, t, rect, theme, fg, bg, opacity, u);
                return;
        }
    }

    static void DrawPill(SKCanvas canvas, KeycastEntry e, double t, SKRect rect, RenderTheme theme, SKColor fg, SKColor bg, float opacity, float u)
    {
        var capsule = new SKRoundRect(rect, rect.Height / 2);
        Panels.Shadow(canvas, capsule, u, opacity);
        using (var body = new SKPaint { IsAntialias = true, Color = bg.WithAlpha((byte)(bg.Alpha * opacity)) })
        {
            canvas.DrawRoundRect(capsule, body);
        }
        using (var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1, u), Color = fg.WithAlpha((byte)(36 * opacity)) })
        {
            canvas.DrawRoundRect(capsule, rim);
        }
        using var font = Font(e, u);
        if (e.Kind == KeycastKind.Chord)
        {
            var chipFill = Panels.Lighten(bg.WithAlpha(255), theme.IsLight ? -0.04f : 0.09f);
            var x = rect.Left + 10 * u;
            foreach (var key in e.Keys)
            {
                var w = Math.Max(46 * u, TextKit.Width(key, font) + 32 * u);
                var chip = new SKRoundRect(SKRect.Create(x, rect.Top + 10 * u, w, rect.Height - 20 * u), 12 * u);
                Panels.KeyChip(canvas, chip, chipFill, fg.WithAlpha(46), u, opacity);
                TextKit.Draw(canvas, key, chip.Rect.MidX, TextKit.CenteredBaseline(font, chip.Rect.Top, chip.Rect.Height), font,
                    fg.WithAlpha((byte)(fg.Alpha * opacity)), SKTextAlign.Center);
                x += w + 8 * u;
            }
            return;
        }

        var text = e.TextAt(t);
        var tx = rect.Left + 28 * u;
        if (e.Kind == KeycastKind.Mouse)
        {
            MouseGlyph(canvas, new SKRect(tx, rect.MidY - 14 * u, tx + 19 * u, rect.MidY + 14 * u), e.Button, fg, theme, opacity);
            tx += 30 * u;
        }
        var baseline = TextKit.CenteredBaseline(font, rect.Top, rect.Height);
        TextKit.Draw(canvas, text, tx, baseline, font, fg.WithAlpha((byte)(fg.Alpha * opacity)));
        if (e.Kind == KeycastKind.Typed && !e.Secret && t - e.Typed[^1].T < KeycastTrack.Linger - 0.2)
        {
            // A caret right after the text while typing goes on.
            var cx = tx + TextKit.Width(text, font) + 3 * u;
            using var caret = new SKPaint { IsAntialias = true, Color = theme.ResolveColor("accent").WithAlpha((byte)(230 * opacity)) };
            canvas.DrawRoundRect(new SKRoundRect(SKRect.Create(cx, rect.MidY - 15 * u, 3 * u, 30 * u), 1.5f * u), caret);
        }
    }

    /// <summary>A tiny mouse with the pressed button lit in the accent colour.</summary>
    static void MouseGlyph(SKCanvas canvas, SKRect r, string? button, SKColor fg, RenderTheme theme, float opacity)
    {
        using var outline = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1.2f, r.Width * 0.1f), Color = fg.WithAlpha((byte)(220 * opacity)) };
        var body = new SKRoundRect(r, r.Width / 2);
        using var lit = new SKPaint { IsAntialias = true, Color = theme.ResolveColor("accent").WithAlpha((byte)(255 * opacity)) };
        canvas.Save();
        canvas.ClipRoundRect(body, antialias: true);
        var half = r.MidX;
        var top = SKRect.Create(button == "right" ? half : r.Left, r.Top, button == "middle" ? 0 : r.Width / 2, r.Height * 0.45f);
        if (button == "middle") top = SKRect.Create(r.MidX - r.Width * 0.12f, r.Top + r.Height * 0.12f, r.Width * 0.24f, r.Height * 0.28f);
        canvas.DrawRect(top, lit);
        canvas.Restore();
        canvas.DrawRoundRect(body, outline);
        canvas.DrawLine(r.MidX, r.Top, r.MidX, r.Top + r.Height * 0.45f, outline);
    }
}
