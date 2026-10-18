using SkiaSharp;
using Stagecraft.Render.Directives;
using Stagecraft.Render.Text;
using Stagecraft.Render.Themes;

namespace Stagecraft.Render.Overlays;

/// <summary>
/// Captions (spec 03 §7): <c>lower-third</c> (frosted-glass panel), <c>subtitle</c> (text on a dark backdrop),
/// <c>bubble</c> (speech bubble with a tail at its target), <c>tag</c> (small accent chip). Bottom and top captions
/// stack in the layout lanes above/below the keycast; <c>animate typewriter|words|fade</c> reveal the text.
/// </summary>
public static class CaptionRenderer
{
    const double In = 0.28;
    const double Out = 0.24;

    public static void Draw(ScreenContext ctx, IReadOnlyList<CaptionDirective> captions, double t)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(captions);
        foreach (var c in captions)
        {
            if (t < c.T || t > c.T + c.Duration) continue;
            var enter = Ease(Math.Clamp((t - c.T) / In, 0, 1));
            var exit = Ease(Math.Clamp((c.T + c.Duration - t) / Out, 0, 1));
            var opacity = (float)Math.Min(enter, exit);
            if (opacity <= 0.004) continue;
            var text = Reveal(c, t);
            if (c.Anchor == CaptionAnchor.Target && c.TargetPoint is { } p) DrawAtTarget(ctx, c, text, ctx.FootageToCanvas(p.X, p.Y), opacity, (float)enter);
            else DrawInLane(ctx, c, text, opacity, (float)enter);
        }
    }

    static double Ease(double u) => 1 - Math.Pow(1 - u, 3);

    static string Reveal(CaptionDirective c, double t)
    {
        var span = Math.Min(1.4, c.Duration * 0.5);
        var p = Math.Clamp((t - c.T) / span, 0, 1);
        switch (c.Animate)
        {
            case "typewriter":
                return c.Text[..(int)Math.Round(c.Text.Length * p)];
            case "words":
            {
                var words = c.Text.Split(' ');
                return string.Join(' ', words.Take((int)Math.Ceiling(words.Length * p)));
            }
            default:
                return c.Text;
        }
    }

    static float Scale(ScreenContext ctx) => (float)ctx.Preset.Captions.Scale;

    static void DrawInLane(ScreenContext ctx, CaptionDirective c, string text, float opacity, float enter)
    {
        var u = ctx.Unit;
        var s = Scale(ctx);
        var (font, padX, padY) = c.Style switch
        {
            "subtitle" => (TextKit.Font(FontRole.Ui, 500, 32 * u * s), 22 * u, 12 * u),
            "tag" => (TextKit.Font(FontRole.Ui, 600, 22 * u * s), 16 * u, 8 * u),
            _ => (TextKit.Font(FontRole.Display, 600, 34 * u * s), 30 * u, 20 * u),
        };
        using (font)
        {
            var maxW = ctx.Width * 0.62f;
            var lines = TextKit.Wrap(c.Text, font, maxW - 2 * padX);
            var shown = TextKit.Wrap(text, font, maxW - 2 * padX);
            var lineH = TextKit.LineHeight(font);
            var w = lines.Max(l => TextKit.Width(l, font)) + 2 * padX + (c.Style is "lower-third" ? 14 * u : 0);
            var h = lineH * lines.Count + 2 * padY;
            var x = (ctx.Width - w) / 2;
            var lift = (1 - enter) * 16 * u;
            float y;
            if (c.Anchor == CaptionAnchor.Top)
            {
                y = ctx.TopInset + 34 * u - lift;
                ctx.TopInset += (h + 18 * u) * opacity;
            }
            else
            {
                y = ctx.Height - ctx.BottomInset - 34 * u - h + lift;
                ctx.BottomInset += (h + 18 * u) * opacity;
            }
            var rect = SKRect.Create(x, y, w, h);
            ctx.Occupied.Add(rect);
            DrawBox(ctx, c.Style, rect, opacity, u);
            var textX = rect.Left + padX + (c.Style is "lower-third" ? 14 * u : 0);
            var baseline = rect.Top + padY - font.Metrics.Ascent;
            var color = c.Style == "tag" ? RenderTheme.ParseColor("#ffffff") : c.Style == "subtitle" ? SKColors.White : RenderTheme.ParseColor(ctx.Theme.Ink);
            foreach (var line in shown)
            {
                TextKit.Draw(ctx.Canvas, line, c.Style is "lower-third" ? textX : rect.MidX, baseline, font,
                    color.WithAlpha((byte)(color.Alpha * opacity)), c.Style is "lower-third" ? SKTextAlign.Left : SKTextAlign.Center);
                baseline += lineH;
            }
        }
    }

    static void DrawBox(ScreenContext ctx, string style, SKRect rect, float opacity, float u)
    {
        var canvas = ctx.Canvas;
        switch (style)
        {
            case "subtitle":
            {
                using var p = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, (byte)(150 * opacity)) };
                canvas.DrawRoundRect(new SKRoundRect(rect, 10 * u), p);
                return;
            }
            case "tag":
            {
                var shape = new SKRoundRect(rect, rect.Height / 2);
                Panels.Shadow(canvas, shape, u, opacity);
                using var p = new SKPaint { IsAntialias = true, Color = ctx.Theme.ResolveColor("accent").WithAlpha((byte)(240 * opacity)) };
                canvas.DrawRoundRect(shape, p);
                return;
            }
            default:
            {
                var shape = new SKRoundRect(rect, 18 * u);
                Panels.Glass(canvas, shape, ctx.Theme, u, opacity, ctx.Theme.CaptionGlassBlur, ctx.Surface);
                using var stripe = new SKPaint { IsAntialias = true, Color = ctx.Theme.ResolveColor("accent").WithAlpha((byte)(255 * opacity)) };
                canvas.DrawRoundRect(new SKRoundRect(SKRect.Create(rect.Left + 16 * u, rect.Top + 16 * u, 5 * u, rect.Height - 32 * u), 2.5f * u), stripe);
                return;
            }
        }
    }

    /// <summary>A bubble (or tag) next to its target: above it when there is room, else below, tail pointing at it.</summary>
    static void DrawAtTarget(ScreenContext ctx, CaptionDirective c, string text, SKPoint target, float opacity, float enter)
    {
        var u = ctx.Unit;
        using var font = TextKit.Font(FontRole.Ui, 600, (c.Style == "tag" ? 22 : 28) * u * Scale(ctx));
        var padX = 22 * u;
        var padY = 14 * u;
        var lines = TextKit.Wrap(c.Text, font, ctx.Width * 0.4f);
        var shown = TextKit.Wrap(text, font, ctx.Width * 0.4f);
        var lineH = TextKit.LineHeight(font);
        var w = lines.Max(l => TextKit.Width(l, font)) + 2 * padX;
        var h = lineH * lines.Count + 2 * padY;
        var gap = 26 * u;
        var above = target.Y - gap - h > 24 * u;
        var y = above ? target.Y - gap - h : target.Y + gap;
        y += (above ? 1 : -1) * (1 - enter) * 10 * u;
        var x = Math.Clamp(target.X - w / 2, 20 * u, ctx.Width - w - 20 * u);
        var rect = SKRect.Create(x, y, w, h);
        ctx.Occupied.Add(rect);
        var fill = c.Style == "tag" ? ctx.Theme.ResolveColor("accent") : RenderTheme.ParseColor(ctx.Theme.Surface);
        var ink = c.Style == "tag" ? SKColors.White : RenderTheme.ParseColor(ctx.Theme.Ink);

        using var path = new SKPath();
        path.AddRoundRect(new SKRoundRect(rect, c.Style == "tag" ? h / 2 : 16 * u));
        if (c.Style != "tag")
        {
            var tx = Math.Clamp(target.X, rect.Left + 24 * u, rect.Right - 24 * u);
            var edge = above ? rect.Bottom - 1 : rect.Top + 1;
            using var tail = new SKPath();
            tail.MoveTo(tx - 12 * u, edge);
            tail.LineTo(target.X + (tx - target.X) * 0.35f, above ? target.Y - 8 * u : target.Y + 8 * u);
            tail.LineTo(tx + 12 * u, edge);
            tail.Close();
            using var union = path.Op(tail, SKPathOp.Union);
            if (union is not null)
            {
                path.Reset();
                path.AddPath(union);
            }
        }
        using (var shadow = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, (byte)(80 * opacity)), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 10 * u) })
        {
            ctx.Canvas.Save();
            ctx.Canvas.Translate(0, 5 * u);
            ctx.Canvas.DrawPath(path, shadow);
            ctx.Canvas.Restore();
        }
        using (var body = new SKPaint { IsAntialias = true, Color = fill.WithAlpha((byte)(245 * opacity)) })
        {
            ctx.Canvas.DrawPath(path, body);
        }
        using (var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f * u, Color = ctx.Theme.ResolveColor("accent").WithAlpha((byte)(150 * opacity)) })
        {
            if (c.Style != "tag") ctx.Canvas.DrawPath(path, rim);
        }
        var baseline = rect.Top + padY - font.Metrics.Ascent;
        foreach (var line in shown)
        {
            TextKit.Draw(ctx.Canvas, line, rect.MidX, baseline, font, ink.WithAlpha((byte)(ink.Alpha * opacity)), SKTextAlign.Center);
            baseline += lineH;
        }
    }
}
