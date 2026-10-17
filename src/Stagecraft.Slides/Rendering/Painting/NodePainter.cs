using SkiaSharp;
using Stagecraft.Slides.Animations;
using Stagecraft.Slides.Assets;
using Stagecraft.Slides.Theming;

namespace Stagecraft.Slides.Rendering;

/// <summary>Draws one node with its animation state: transform, opacity/blur layer, mask, then the kind's painter.</summary>
static class NodePainter
{
    public static void Paint(SlidePaintContext ctx, SlideNode node)
    {
        if (node.Kind == SlideNodeKind.Text)
        {
            TextPainter.Paint(ctx, node);
            return;
        }

        var state = ctx.State(node);
        if (!state.IsVisible) return;
        var canvas = ctx.Canvas;
        var r = node.Rect;
        var save = canvas.Save();
        Transform(canvas, r, state, node.Rotate);

        var layered = state.Opacity < 0.999f || state.BlurSigma > 0.3f;
        if (layered)
        {
            using var layer = new SKPaint { Color = SKColors.White.WithAlpha((byte)(state.Opacity * 255)) };
            if (state.BlurSigma > 0.3f) layer.ImageFilter = SKImageFilter.CreateBlur(state.BlurSigma, state.BlurSigma);
            var bounds = r;
            bounds.Inflate(r.Width * 0.5f + 80 * ctx.Unit, r.Height * 0.5f + 80 * ctx.Unit);
            canvas.SaveLayer(bounds, layer);
        }
        if (state.MaskProgress < 0.999f && node.Kind is not SlideNodeKind.Shape)
        {
            var clip = r;
            clip.Inflate(4 * ctx.Unit, 4 * ctx.Unit);
            if (r.Height > r.Width * 1.5f) clip.Bottom = clip.Top + clip.Height * state.MaskProgress;
            else clip.Right = clip.Left + clip.Width * state.MaskProgress;
            canvas.ClipRect(clip, SKClipOperation.Intersect, true);
        }

        switch (node.Kind)
        {
            case SlideNodeKind.Card: CardPainter.Card(ctx, node, state); break;
            case SlideNodeKind.Pill: CardPainter.Pill(ctx, node); break;
            case SlideNodeKind.IconBadge: CardPainter.IconBadge(ctx, node); break;
            case SlideNodeKind.NumberBadge: CardPainter.NumberBadge(ctx, node); break;
            case SlideNodeKind.Dot: CardPainter.Dot(ctx, node); break;
            case SlideNodeKind.Line: CardPainter.Line(ctx, node); break;
            case SlideNodeKind.Shape: CardPainter.Shape(ctx, node, state.MaskProgress); break;
            case SlideNodeKind.Avatar: CardPainter.Avatar(ctx, node); break;
            case SlideNodeKind.Glyph: CardPainter.Glyph(ctx, node); break;
            case SlideNodeKind.Icon:
                SlideIcons.Draw(canvas, node.Icon ?? SlideIcons.Fallback, r, node.Color, node.Color2, ctx.Warnings, ctx.Slide.BaseDirectory);
                break;
            case SlideNodeKind.Chip: ChipPainter.Paint(ctx, node); break;
            case SlideNodeKind.Qr: CardPainter.Qr(ctx, node); break;
            case SlideNodeKind.Logo: CardPainter.Logo(ctx, node); break;
            case SlideNodeKind.Media: MediaPainter.Paint(ctx, node, state); break;
            case SlideNodeKind.Code: CodePainter.Paint(ctx, node); break;
            case SlideNodeKind.Lottie: MediaPainter.Lottie(ctx, node); break;
        }

        if (state.Glow > 0.01f) Glow(canvas, r, node.Radius, ctx.Theme, state.Glow);
        if (layered) canvas.Restore();
        canvas.RestoreToCount(save);
    }

    /// <summary>Offsets, then rotation and scale about the node's centre.</summary>
    public static void Transform(SKCanvas canvas, SKRect r, ElementAnimationState s, float extraRotate)
    {
        canvas.Translate(s.OffsetX, s.OffsetY);
        var rot = s.RotationDegrees + extraRotate;
        if (Math.Abs(rot) > 0.01f || Math.Abs(s.ScaleX - 1) > 0.0005f || Math.Abs(s.ScaleY - 1) > 0.0005f)
        {
            canvas.Translate(r.MidX, r.MidY);
            if (Math.Abs(rot) > 0.01f) canvas.RotateDegrees(rot);
            canvas.Scale(s.ScaleX, s.ScaleY);
            canvas.Translate(-r.MidX, -r.MidY);
        }
    }

    static void Glow(SKCanvas canvas, SKRect r, float radius, SlideTheme t, float amount)
    {
        using var p = new SKPaint
        {
            Color = t.Accent.WithAlpha((byte)(150 * amount)),
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 3 * t.Unit,
            MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Outer, 14 * t.Unit),
        };
        canvas.DrawRoundRect(r, radius, radius, p);
    }

    internal static SKColor Alpha(SKColor c, float a) => c.WithAlpha((byte)Math.Clamp(c.Alpha * a, 0, 255));

    internal static SKColor Lift(SlideTheme t, SKColor c, float amount) => SlideTheme.Mix(c, t.IsDark ? SKColors.White : SKColors.Black, amount);
}
