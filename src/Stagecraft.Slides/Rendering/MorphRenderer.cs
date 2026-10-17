using SkiaSharp;
using Stagecraft.Slides.Animations;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Rendering.Layouts;
using Stagecraft.Slides.Theming;

namespace Stagecraft.Slides.Rendering;

/// <summary>
/// Draws the first <see cref="SlideDefinition.TransitionDurationSeconds"/> of a <c>morph</c> slide: matched nodes glide
/// from their previous rect and colour to the new ones (text crossfades when an <c>id</c> match changes its words),
/// unmatched previous nodes fade out, unmatched new nodes play their entrance, and the backgrounds crossfade.
/// </summary>
static class MorphRenderer
{
    public static void Draw(SlidePaintContext ctx, SlideScene scene, SlideDefinition previous, SlideRenderOptions options)
    {
        var c = ctx.Canvas;
        var prevScene = SlideLayouts.Build(previous, ctx.Theme);
        var pairs = SlideMorpher.MatchNodes(prevScene, scene);
        var p = (float)SlideEasing.Evaluate("ease-in-out", ctx.Time / Math.Max(0.05, ctx.Slide.TransitionDurationSeconds));

        var prevTime = SlideCompositor.SettledTimeSeconds(previous, ctx.Theme.Width, ctx.Theme.Height, ctx.Theme.Render) + 0.05;
        var prevCtx = SlideCompositor.NewContext(c, ctx.Theme, previous, prevTime, options with { SuppressExit = true }, ctx.Frames, ctx.Events, ctx.Warnings);

        SlideBackgroundRenderer.Draw(ctx, scene.Bounds);
        if (previous.Background != ctx.Slide.Background)
        {
            WithAlpha(c, scene.Bounds, 1 - p, () => SlideBackgroundRenderer.Draw(prevCtx, scene.Bounds));
        }

        var matchedFrom = pairs.Select(m => m.From).ToHashSet();
        var leaving = prevScene.Nodes.Where(n => !matchedFrom.Contains(n)).ToList();
        WithAlpha(c, scene.Bounds, 1 - Math.Clamp(p * 1.8f, 0, 1), () => SlideCompositor.DrawNodes(prevCtx, leaving));

        // Clones carry the in-between colour; they skip their entrance (the glide replaces it).
        var byTarget = pairs.ToDictionary(m => m.To, m => m);
        var clones = new Dictionary<SlideNode, SlideNode>();
        foreach (var m in pairs)
        {
            var clone = m.To.Clone();
            clone.Color = SlideTheme.Mix(m.From.Color, m.To.Color, p);
            clones[m.To] = clone;
        }
        var morphCtx = SlideCompositor.NewContext(c, ctx.Theme, ctx.Slide, ctx.Time, options, ctx.Frames, ctx.Events, ctx.Warnings, clones.Values.ToHashSet());

        foreach (var node in scene.Nodes.Select((n, i) => (n, i)).OrderBy(x => x.n.Z).ThenBy(x => x.i).Select(x => x.n))
        {
            if (!byTarget.TryGetValue(node, out var pair))
            {
                NodePainter.Paint(ctx, node);
                continue;
            }
            var now = SlideMorpher.InterpolateRect(pair.From.Rect, pair.To.Rect, p);
            var sameText = string.Equals(pair.From.Text, pair.To.Text, StringComparison.Ordinal);
            if (!sameText)
            {
                Mapped(c, pair.From.Rect, now, () => WithAlpha(c, Inflated(now), 1 - p, () => NodePainter.Paint(prevCtx, pair.From)));
                Mapped(c, pair.To.Rect, now, () => WithAlpha(c, Inflated(now), p, () => NodePainter.Paint(morphCtx, clones[node])));
            }
            else
            {
                Mapped(c, pair.To.Rect, now, () => NodePainter.Paint(morphCtx, clones[node]));
            }
        }
    }

    static SKRect Inflated(SKRect r)
    {
        r.Inflate(r.Width * 0.5f + 40, r.Height * 0.5f + 40);
        return r;
    }

    static void Mapped(SKCanvas c, SKRect from, SKRect to, Action draw)
    {
        var save = c.Save();
        var m = SlideMorpher.MapRect(from, to);
        c.Concat(in m);
        draw();
        c.RestoreToCount(save);
    }

    static void WithAlpha(SKCanvas c, SKRect bounds, float alpha, Action draw)
    {
        if (alpha <= 0.002f) return;
        if (alpha >= 0.998f)
        {
            draw();
            return;
        }
        using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * alpha)) };
        c.SaveLayer(bounds, paint);
        draw();
        c.Restore();
    }
}
