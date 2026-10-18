using SkiaSharp;
using Stagecraft.Render.Text;
using Stagecraft.Slides.Animations;
using Stagecraft.Slides.Assets;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Text;
using Stagecraft.Slides.Theming;

namespace Stagecraft.Slides.Rendering;

/// <summary>Surfaces and small parts: cards, pills, badges, dots, lines, shapes, avatars, QR plates and logos.</summary>
static class CardPainter
{
    /// <summary>Soft, layered drop shadow for a rounded rect.</summary>
    public static void Shadow(SKCanvas canvas, SKRect r, float radius, SlideTheme t, float strength = 1f)
    {
        var a = (t.IsDark ? 120 : 34) * strength;
        using var near = new SKPaint { Color = SKColors.Black.WithAlpha((byte)a), IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 6 * t.Unit) };
        using var far = new SKPaint { Color = SKColors.Black.WithAlpha((byte)(a * 0.9f)), IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 34 * t.Unit) };
        var n = r;
        n.Offset(0, 3 * t.Unit);
        var f = r;
        f.Offset(0, 22 * t.Unit);
        f.Inflate(-8 * t.Unit, 0);
        canvas.DrawRoundRect(f, radius, radius, far);
        canvas.DrawRoundRect(n, radius, radius, near);
    }

    public static void Card(SlidePaintContext ctx, SlideNode node, ElementAnimationState state)
    {
        var t = ctx.Theme;
        var c = ctx.Canvas;
        var r = node.Rect;
        var rad = node.Radius;
        Shadow(c, r, rad, t, 0.8f);
        using var fill = new SKPaint { IsAntialias = true };
        fill.Shader = SKShader.CreateLinearGradient(new SKPoint(r.Left, r.Top), new SKPoint(r.Left, r.Bottom),
            [NodePainter.Lift(t, node.Color, t.IsDark ? 0.035f : 0f), node.Color], [0, 1], SKShaderTileMode.Clamp);
        c.DrawRoundRect(r, rad, rad, fill);

        if (node.Color2 is { } glow)
        {
            c.Save();
            c.ClipRoundRect(new SKRoundRect(r, rad), SKClipOperation.Intersect, true);
            using var g = new SKPaint { IsAntialias = true };
            g.Shader = SKShader.CreateRadialGradient(new SKPoint(r.Left + r.Width * 0.1f, r.Top), Math.Max(r.Width, r.Height) * 0.8f,
                [glow.WithAlpha((byte)(t.IsDark ? 34 : 18)), glow.WithAlpha(0)], [0, 1], SKShaderTileMode.Clamp);
            c.DrawRect(r, g);
            c.Restore();
        }

        using var border = new SKPaint { Color = t.Border, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.25f * t.Unit };
        c.DrawRoundRect(r, rad, rad, border);
        if (t.IsDark)
        {
            // A one-pixel top highlight sells the depth of a raised surface.
            c.Save();
            c.ClipRect(new SKRect(r.Left, r.Top, r.Right, r.Top + rad));
            using var hi = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.25f * t.Unit };
            hi.Shader = SKShader.CreateLinearGradient(new SKPoint(r.Left, 0), new SKPoint(r.Right, 0),
                [t.Ink.WithAlpha(0), t.Ink.WithAlpha(40), t.Ink.WithAlpha(0)], [0, 0.5f, 1], SKShaderTileMode.Clamp);
            c.DrawRoundRect(r, rad, rad, hi);
            c.Restore();
        }
        _ = state;
    }

    public static void Pill(SlidePaintContext ctx, SlideNode node)
    {
        var t = ctx.Theme;
        var r = node.Rect;
        using var fill = new SKPaint { Color = node.Color.WithAlpha((byte)(t.IsDark ? 34 : 22)), IsAntialias = true };
        ctx.Canvas.DrawRoundRect(r, node.Radius, node.Radius, fill);
        using var border = new SKPaint { Color = node.Color.WithAlpha((byte)(t.IsDark ? 80 : 60)), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.25f * t.Unit };
        var inner = r;
        inner.Inflate(-0.6f * t.Unit, -0.6f * t.Unit);
        ctx.Canvas.DrawRoundRect(inner, node.Radius, node.Radius, border);
    }

    public static void IconBadge(SlidePaintContext ctx, SlideNode node)
    {
        var t = ctx.Theme;
        var c = ctx.Canvas;
        var r = node.Rect;
        var a2 = node.Color2 ?? t.Accent2;
        using (var glow = new SKPaint { Color = node.Color.WithAlpha((byte)(t.IsDark ? 70 : 40)), IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, r.Height * 0.25f) })
        {
            var g = r;
            g.Inflate(-r.Width * 0.12f, -r.Height * 0.12f);
            g.Offset(0, r.Height * 0.1f);
            c.DrawRoundRect(g, node.Radius, node.Radius, glow);
        }
        using var fill = new SKPaint { IsAntialias = true };
        fill.Shader = SKShader.CreateLinearGradient(new SKPoint(r.Left, r.Top), new SKPoint(r.Right, r.Bottom),
            [SlideTheme.Mix(t.Paper, node.Color, t.IsDark ? 0.30f : 0.14f), SlideTheme.Mix(t.Paper, a2, t.IsDark ? 0.16f : 0.08f)], [0, 1], SKShaderTileMode.Clamp);
        c.DrawRoundRect(r, node.Radius, node.Radius, fill);
        using var border = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f * t.Unit };
        border.Shader = SKShader.CreateLinearGradient(new SKPoint(r.Left, r.Top), new SKPoint(r.Right, r.Bottom),
            [node.Color.WithAlpha(150), a2.WithAlpha(50)], [0, 1], SKShaderTileMode.Clamp);
        var inner = r;
        inner.Inflate(-0.75f * t.Unit, -0.75f * t.Unit);
        c.DrawRoundRect(inner, node.Radius, node.Radius, border);

        var s = r.Height * 0.5f;
        var iconRect = SKRect.Create(r.MidX - s / 2, r.MidY - s / 2, s, s);
        var tint = t.IsDark ? SlideTheme.Mix(node.Color, SKColors.White, 0.45f) : node.Color;
        var tint2 = t.IsDark ? SlideTheme.Mix(a2, SKColors.White, 0.35f) : a2;
        SlideIcons.Draw(c, node.Icon ?? SlideIcons.Fallback, iconRect, tint, tint2, ctx.Warnings, ctx.Slide.BaseDirectory);
    }

    public static void NumberBadge(SlidePaintContext ctx, SlideNode node)
    {
        var t = ctx.Theme;
        var c = ctx.Canvas;
        var r = node.Rect;
        using var paper = new SKPaint { Color = SlideTheme.Mix(t.Paper, node.Color, t.IsDark ? 0.14f : 0.06f), IsAntialias = true };
        c.DrawOval(r, paper);
        using var ring = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2f * t.Unit };
        ring.Shader = SKShader.CreateSweepGradient(new SKPoint(r.MidX, r.MidY), [node.Color, node.Color2 ?? t.Accent2, node.Color]);
        var inner = r;
        inner.Inflate(-t.Unit, -t.Unit);
        c.DrawOval(inner, ring);
        if (node.Icon is { } icon)
        {
            var s = r.Height * 0.46f;
            SlideIcons.Draw(c, icon, SKRect.Create(r.MidX - s / 2, r.MidY - s / 2, s, s), t.AccentText, node.Color2, ctx.Warnings, ctx.Slide.BaseDirectory);
            return;
        }
        var style = new SlideTextStyle(FontRole.Display, 700, r.Height * 0.36f, t.AccentText) { Align = SlideTextAlign.Center, MaxLines = 1, Tracking = -0.02f };
        var block = SlideTextLayout.Layout(node.Text, style, r.Width);
        TextPainter.DrawStatic(c, block, r.Left, r.MidY - block.Height / 2, t.AccentText);
    }

    public static void Dot(SlidePaintContext ctx, SlideNode node)
    {
        var t = ctx.Theme;
        var r = node.Rect;
        using var halo = new SKPaint { Color = node.Color.WithAlpha(60), IsAntialias = true };
        var h = r;
        h.Inflate(r.Width * 0.35f, r.Height * 0.35f);
        ctx.Canvas.DrawOval(h, halo);
        using var ring = new SKPaint { Color = t.Paper, IsAntialias = true };
        ctx.Canvas.DrawOval(r, ring);
        using var dot = new SKPaint { IsAntialias = true };
        dot.Shader = SKShader.CreateLinearGradient(new SKPoint(r.Left, r.Top), new SKPoint(r.Right, r.Bottom), [node.Color, node.Color2 ?? node.Color], [0, 1], SKShaderTileMode.Clamp);
        var d = r;
        d.Inflate(-r.Width * 0.22f, -r.Height * 0.22f);
        ctx.Canvas.DrawOval(d, dot);
    }

    public static void Line(SlidePaintContext ctx, SlideNode node)
    {
        var r = node.Rect;
        var vertical = r.Height > r.Width;
        using var p = new SKPaint { IsAntialias = true };
        var c2 = node.Color2 ?? node.Color;
        p.Shader = vertical
            ? SKShader.CreateLinearGradient(new SKPoint(0, r.Top), new SKPoint(0, r.Bottom), [node.Color.WithAlpha(0), node.Color, c2, c2.WithAlpha(0)], [0, 0.2f, 0.8f, 1], SKShaderTileMode.Clamp)
            : SKShader.CreateLinearGradient(new SKPoint(r.Left, 0), new SKPoint(r.Right, 0), [node.Color, c2], [0, 1], SKShaderTileMode.Clamp);
        ctx.Canvas.DrawRoundRect(r, node.Radius, node.Radius, p);
    }

    public static void Shape(SlidePaintContext ctx, SlideNode node, float drawProgress)
    {
        var el = node.Data as SlideElement;
        var kind = el?.ShapeKind ?? "rect";
        var r = node.Rect;
        using var path = new SKPath();
        switch (kind)
        {
            case "circle": path.AddCircle(r.MidX, r.MidY, Math.Min(r.Width, r.Height) / 2); break;
            case "line": path.MoveTo(r.Left, r.MidY); path.LineTo(r.Right, r.MidY); break;
            case "arrow":
            {
                var head = Math.Min(r.Height, 28 * ctx.Unit);
                path.MoveTo(r.Left, r.MidY);
                path.LineTo(r.Right, r.MidY);
                path.MoveTo(r.Right - head, r.MidY - head * 0.6f);
                path.LineTo(r.Right, r.MidY);
                path.LineTo(r.Right - head, r.MidY + head * 0.6f);
                break;
            }
            default: path.AddRoundRect(r, node.Radius, node.Radius); break;
        }
        var stroked = kind is "line" or "arrow" || node.Color2 is { Alpha: > 0 };
        var trimmed = drawProgress < 0.999f ? Trim(path, drawProgress) : path;
        if (!stroked || kind is "rect" or "circle")
        {
            if (node.Color.Alpha > 0 && kind is "rect" or "circle")
            {
                using var fill = new SKPaint { Color = node.Color.WithAlpha((byte)(node.Color.Alpha * drawProgress)), IsAntialias = true };
                ctx.Canvas.DrawPath(path, fill);
            }
        }
        if (stroked)
        {
            using var stroke = new SKPaint
            {
                Color = kind is "line" or "arrow" && node.Color2 is not { Alpha: > 0 } ? node.Color : node.Color2!.Value,
                IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1, node.StrokeWidth),
                StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round,
            };
            ctx.Canvas.DrawPath(trimmed, stroke);
        }
        if (!ReferenceEquals(trimmed, path)) trimmed.Dispose();
    }

    /// <summary>The first <paramref name="progress"/> of a path's length (stroke draw-on).</summary>
    static SKPath Trim(SKPath path, float progress)
    {
        var result = new SKPath();
        using var measure = new SKPathMeasure(path, false);
        var total = 0f;
        do total += measure.Length; while (measure.NextContour());
        var remaining = total * Math.Clamp(progress, 0, 1);
        using var m2 = new SKPathMeasure(path, false);
        do
        {
            var len = m2.Length;
            if (remaining <= 0) break;
            m2.GetSegment(0, Math.Min(len, remaining), result, true);
            remaining -= len;
        }
        while (m2.NextContour());
        return result;
    }

    public static void Avatar(SlidePaintContext ctx, SlideNode node)
    {
        var t = ctx.Theme;
        var r = node.Rect;
        if (node.Data is SlideElement { Text.Length: > 0 } image && SlideLogos.Load(ctx.Slide.ResolveAssetPath(image.Text), null) is { Image: { } img })
        {
            ctx.Canvas.Save();
            using var clip = new SKPath();
            clip.AddOval(r);
            ctx.Canvas.ClipPath(clip, SKClipOperation.Intersect, true);
            MediaPainter.DrawCover(ctx.Canvas, img, r);
            ctx.Canvas.Restore();
            return;
        }
        using var fill = new SKPaint { IsAntialias = true };
        fill.Shader = SKShader.CreateLinearGradient(new SKPoint(r.Left, r.Top), new SKPoint(r.Right, r.Bottom), [node.Color, node.Color2 ?? node.Color], [0, 1], SKShaderTileMode.Clamp);
        ctx.Canvas.DrawOval(r, fill);
        var style = new SlideTextStyle(FontRole.Display, 700, r.Height * 0.38f, t.OnAccent) { Align = SlideTextAlign.Center, MaxLines = 1 };
        var block = SlideTextLayout.Layout(node.Text, style, r.Width);
        TextPainter.DrawStatic(ctx.Canvas, block, r.Left, r.MidY - block.Height / 2, t.OnAccent);
    }

    /// <summary>A large, faint decorative icon with a soft glow behind it.</summary>
    public static void Glyph(SlidePaintContext ctx, SlideNode node)
    {
        var t = ctx.Theme;
        var r = node.Rect;
        using var glow = new SKPaint { IsAntialias = true };
        glow.Shader = SKShader.CreateRadialGradient(new SKPoint(r.MidX, r.MidY), r.Width * 0.6f,
            [node.Color.WithAlpha((byte)(t.IsDark ? 40 : 22)), node.Color.WithAlpha(0)], [0, 1], SKShaderTileMode.Clamp);
        var g = r;
        g.Inflate(r.Width * 0.2f, r.Height * 0.2f);
        ctx.Canvas.DrawRect(g, glow);
        SlideIcons.Draw(ctx.Canvas, node.Icon ?? SlideIcons.Fallback, r, node.Color, node.Color2, ctx.Warnings, ctx.Slide.BaseDirectory, t.IsDark ? 0.16f : 0.12f);
    }

    public static void Qr(SlidePaintContext ctx, SlideNode node)
    {
        Shadow(ctx.Canvas, node.Rect, node.Rect.Width * 0.06f, ctx.Theme, 0.7f);
        QrRenderer.Draw(ctx.Canvas, node.Rect, node.Text, ctx.Theme, 1f);
    }

    public static void Logo(SlidePaintContext ctx, SlideNode node)
    {
        var t = ctx.Theme;
        var path = ctx.Slide.ResolveAssetPath(node.Text);
        var logo = string.IsNullOrWhiteSpace(node.Text) ? null : SlideLogos.Load(path, null);
        var r = node.Rect;
        if (logo is null)
        {
            ctx.WarnOnce($"slide {ctx.Slide.Layout}: logo \"{node.Text}\" not found ({path}); drawing a placeholder.");
            var s = r.Height;
            var x = node.Data as string == "left" ? r.Left : r.MidX - s / 2;
            var badge = new SlideNode
            {
                Kind = SlideNodeKind.IconBadge, Rect = SKRect.Create(x, r.Top, s, s), Target = node.Target, Color = t.Accent, Color2 = t.Accent2,
                Radius = s * 0.28f, Icon = "lucide:image",
            };
            IconBadge(ctx, badge);
            return;
        }
        var fitted = logo.Fit(r);
        var box = node.Data as string == "left" ? SKRect.Create(r.Left, fitted.Top, fitted.Width, fitted.Height) : fitted;
        logo.Draw(ctx.Canvas, box, 1f);
    }
}
