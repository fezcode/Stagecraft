using SkiaSharp;
using Stagecraft.Render.Directives;
using Stagecraft.Render.Text;
using Stagecraft.Render.Themes;

namespace Stagecraft.Render.Overlays;

/// <summary>
/// <c>callout "text" pointing &lt;target&gt;</c> (spec 03 §7): a label with a curved arrow (with a head) to the target.
/// With <c>side auto</c> it tries eight places around the target and takes the first that stays inside safe margins
/// and covers neither the target, the cursor nor another overlay. Title cards are drawn here too.
/// </summary>
public static class CalloutRenderer
{
    public static void Draw(ScreenContext ctx, IReadOnlyList<CalloutDirective> callouts, double t)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(callouts);
        foreach (var c in callouts)
        {
            if (t < c.T || t > c.T + c.Duration) continue;
            var age = t - c.T;
            var opacity = (float)Math.Min(Math.Clamp(age / 0.22, 0, 1), Math.Clamp((c.T + c.Duration - t) / 0.22, 0, 1));
            var draw = (float)(1 - Math.Pow(1 - Math.Clamp((age - 0.08) / 0.4, 0, 1), 3));
            DrawOne(ctx, c, opacity, draw);
        }
    }

    static readonly (float Dx, float Dy, string Side)[] Candidates =
    [
        (1, -1, "right"), (1, 0, "right"), (1, 1, "right"), (0, 1, "bottom"), (-1, 1, "left"), (-1, 0, "left"), (-1, -1, "left"), (0, -1, "top"),
    ];

    static void DrawOne(ScreenContext ctx, CalloutDirective c, float opacity, float draw)
    {
        var u = ctx.Unit;
        var target = ctx.FootageToCanvas(c.Target.X, c.Target.Y);
        SKRect? targetRect = null;
        if (c.TargetRect is { } r)
        {
            var a = ctx.FootageToCanvas(r.X, r.Y);
            var b = ctx.FootageToCanvas(r.Right, r.Bottom);
            targetRect = new SKRect(a.X, a.Y, b.X, b.Y);
        }
        using var font = TextKit.Font(FontRole.Ui, 600, 26 * u * (float)ctx.Preset.Captions.Scale);
        var w = TextKit.Width(c.Text, font) + 40 * u;
        var h = 54 * u;
        var label = Place(ctx, c.Side, target, targetRect, w, h, u);
        ctx.Occupied.Add(label);

        // Curved arrow from the label edge to just short of the target, drawn on progressively.
        var start = new SKPoint(Math.Clamp(target.X, label.Left, label.Right), Math.Clamp(target.Y, label.Top, label.Bottom));
        if (label.Contains(start)) start = new SKPoint(label.MidX, target.Y < label.MidY ? label.Top : label.Bottom);
        var dir = new SKPoint(target.X - start.X, target.Y - start.Y);
        var len = MathF.Max(1, dir.Length);
        var end = new SKPoint(target.X - dir.X / len * 10 * u, target.Y - dir.Y / len * 10 * u);
        var normal = new SKPoint(-dir.Y / len, dir.X / len);
        var bend = len * 0.22f;
        var control = new SKPoint((start.X + end.X) / 2 + normal.X * bend, (start.Y + end.Y) / 2 + normal.Y * bend);
        var accent = ctx.Theme.ResolveColor("accent");
        using var curve = new SKPath();
        curve.MoveTo(start);
        curve.QuadTo(control, end);
        using var measure = new SKPathMeasure(curve);
        using var partial = new SKPath();
        measure.GetSegment(0, measure.Length * draw, partial, true);
        using var stroke = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 3.4f * u,
            StrokeCap = SKStrokeCap.Round,
            Color = accent.WithAlpha((byte)(255 * opacity)),
        };
        using var halo = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 7 * u, StrokeCap = SKStrokeCap.Round, Color = new SKColor(0, 0, 0, (byte)(70 * opacity)) };
        ctx.Canvas.DrawPath(partial, halo);
        ctx.Canvas.DrawPath(partial, stroke);
        if (draw > 0.97f && measure.GetPositionAndTangent(measure.Length, out var tip, out var tangent))
        {
            var back = new SKPoint(-tangent.X, -tangent.Y);
            var side = new SKPoint(-tangent.Y, tangent.X);
            using var head = new SKPath();
            head.MoveTo(tip.X + tangent.X * 4 * u, tip.Y + tangent.Y * 4 * u);
            head.LineTo(tip.X + back.X * 16 * u + side.X * 9 * u, tip.Y + back.Y * 16 * u + side.Y * 9 * u);
            head.LineTo(tip.X + back.X * 11 * u, tip.Y + back.Y * 11 * u);
            head.LineTo(tip.X + back.X * 16 * u - side.X * 9 * u, tip.Y + back.Y * 16 * u - side.Y * 9 * u);
            head.Close();
            using var fill = new SKPaint { IsAntialias = true, Color = accent.WithAlpha((byte)(255 * opacity)) };
            ctx.Canvas.DrawPath(head, fill);
        }

        var shape = new SKRoundRect(label, h / 2);
        Panels.Shadow(ctx.Canvas, shape, u, opacity);
        using (var body = new SKPaint { IsAntialias = true, Color = RenderTheme.ParseColor(ctx.Theme.Surface).WithAlpha((byte)(250 * opacity)) })
        {
            ctx.Canvas.DrawRoundRect(shape, body);
        }
        using (var rim = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2 * u, Color = accent.WithAlpha((byte)(255 * opacity)) })
        {
            ctx.Canvas.DrawRoundRect(shape, rim);
        }
        var ink = RenderTheme.ParseColor(ctx.Theme.Ink);
        TextKit.Draw(ctx.Canvas, c.Text, label.MidX, TextKit.CenteredBaseline(font, label.Top, label.Height), font, ink.WithAlpha((byte)(255 * opacity)), SKTextAlign.Center);
    }

    static SKRect Place(ScreenContext ctx, string side, SKPoint target, SKRect? targetRect, float w, float h, float u)
    {
        var avoid = (targetRect ?? SKRect.Create(target.X - 1, target.Y - 1, 2, 2));
        avoid.Inflate(14 * u, 14 * u);
        var margin = new SKRect(ctx.Width * 0.04f, ctx.Height * 0.05f + ctx.TopInset, ctx.Width * 0.96f, ctx.Height * 0.95f - ctx.BottomInset);
        var distance = 70 * u;
        SKRect? first = null;
        foreach (var (dx, dy, s) in Candidates)
        {
            if (side != "auto" && side != s) continue;
            var cx = dx > 0 ? avoid.Right + distance + w / 2 : dx < 0 ? avoid.Left - distance - w / 2 : target.X;
            var cy = dy > 0 ? avoid.Bottom + distance * 0.8f + h / 2 : dy < 0 ? avoid.Top - distance * 0.8f - h / 2 : target.Y;
            var rect = SKRect.Create(cx - w / 2, cy - h / 2, w, h);
            first ??= rect;
            var fits = rect.Left >= margin.Left && rect.Right <= margin.Right && rect.Top >= margin.Top && rect.Bottom <= margin.Bottom;
            var coversCursor = ctx.Cursor is { } cur && SKRect.Inflate(rect, 30 * u, 30 * u).Contains(cur);
            var collides = ctx.Occupied.Any(o => o.IntersectsWith(rect)) || rect.IntersectsWith(avoid);
            if (fits && !coversCursor && !collides) return rect;
        }
        var fallback = first ?? SKRect.Create(target.X + distance, target.Y - h / 2, w, h);
        var x = Math.Clamp(fallback.Left, margin.Left, Math.Max(margin.Left, margin.Right - w));
        var y = Math.Clamp(fallback.Top, margin.Top, Math.Max(margin.Top, margin.Bottom - h));
        return SKRect.Create(x, y, w, h);
    }

    /// <summary><c>title-card</c>: an in-video centred title with subtitle over a dimmed frame.</summary>
    public static void DrawTitleCards(ScreenContext ctx, IReadOnlyList<TitleCardDirective> cards, double t)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(cards);
        var u = ctx.Unit;
        foreach (var card in cards)
        {
            if (t < card.T || t > card.T + card.Duration) continue;
            var enter = 1 - Math.Pow(1 - Math.Clamp((t - card.T) / 0.4, 0, 1), 3);
            var exit = Math.Clamp((card.T + card.Duration - t) / 0.3, 0, 1);
            var opacity = (float)Math.Min(enter, exit);
            var paper = RenderTheme.ParseColor(ctx.Theme.Paper);
            using (var dim = new SKPaint { Color = paper.WithAlpha((byte)(170 * opacity)) })
            {
                ctx.Canvas.DrawRect(0, 0, ctx.Width, ctx.Height, dim);
            }
            using var title = TextKit.Font(FontRole.Display, 800, 78 * u);
            using var sub = TextKit.Font(FontRole.Ui, 500, 32 * u);
            var lift = (float)((1 - enter) * 22 * u);
            var cy = ctx.Height / 2f - (card.Subtitle is null ? 0 : 24 * u) + lift;
            var ink = RenderTheme.ParseColor(ctx.Theme.Ink);
            TextKit.Draw(ctx.Canvas, card.Text, ctx.Width / 2f, cy + 26 * u, title, ink.WithAlpha((byte)(255 * opacity)), SKTextAlign.Center);
            using (var bar = new SKPaint { IsAntialias = true, Color = ctx.Theme.ResolveColor("accent").WithAlpha((byte)(255 * opacity)) })
            {
                var bw = (float)(120 * u * enter);
                ctx.Canvas.DrawRoundRect(new SKRoundRect(SKRect.Create(ctx.Width / 2f - bw / 2, cy + 52 * u, bw, 5 * u), 2.5f * u), bar);
            }
            if (card.Subtitle is { } s)
            {
                var muted = RenderTheme.ParseColor(ctx.Theme.Muted);
                TextKit.Draw(ctx.Canvas, s, ctx.Width / 2f, cy + 108 * u, sub, muted.WithAlpha((byte)(255 * opacity)), SKTextAlign.Center);
            }
        }
    }
}
