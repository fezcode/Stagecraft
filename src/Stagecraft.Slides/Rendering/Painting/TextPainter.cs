using SkiaSharp;
using Stagecraft.Slides.Animations;
using Stagecraft.Slides.Rendering.Layouts;
using Stagecraft.Slides.Text;

namespace Stagecraft.Slides.Rendering;

/// <summary>
/// Draws laid-out text with its animation: per-word, per-character or per-line staggered entrances, typewriter (with
/// caret), scramble, count-up numbers, wipe/mask reveals, and the shine, glow and highlight emphases.
/// </summary>
static class TextPainter
{
    public static void Paint(SlidePaintContext ctx, SlideNode node)
    {
        if (node.Block is not { } block || node.Style is not { } style) return;
        var c = ctx.Canvas;
        var r = node.Rect;
        var ns = ctx.State(node);

        if (node.Data is CountUpData cu && ns.CountUpFactor < 0.999)
        {
            var text = SlideAnimationEngine.FormatCountUpStat(cu.Raw, ns.CountUpFactor, cu.From);
            block = SlideTextLayout.Layout(text, style with { MinScale = block.Scale }, r.Width);
        }
        else if (ns.Kind == "scramble" && ns.TextRevealProgress < 0.999f)
        {
            block = SlideTextLayout.Layout(SlideAnimationEngine.FormatAnimatedText(node.Text, ns), style, r.Width);
        }

        var mode = SlideAnimationEngine.TextStagger(ctx.Slide, node.Target);
        var perUnit = mode != "none";
        if (!perUnit && !ns.IsVisible) return;

        var save = c.Save();
        if (Math.Abs(node.Rotate) > 0.01f)
        {
            c.Translate(r.MidX, r.MidY);
            c.RotateDegrees(node.Rotate);
            c.Translate(-r.MidX, -r.MidY);
        }

        // Static clips first (the text moves inside them), then the node transform.
        var size = block.FontSize;
        if (ns.MaskProgress < 0.999f)
        {
            var clip = new SKRect(r.Left - size, r.Top - size * 0.3f, r.Right + size, r.Bottom + size * 0.3f);
            if (ns.Kind != "mask-reveal") clip.Right = clip.Left + (clip.Width) * ns.MaskProgress;
            c.ClipRect(clip, SKClipOperation.Intersect, true);
        }
        if (!perUnit) NodePainter.Transform(c, r, ns, 0);

        if (ns.HighlightSweepProgress > 0.001f) Highlight(c, block, r, ctx, ns.HighlightSweepProgress);

        var shine = ns.ShineProgress is > 0.001f and < 0.999f;
        if (shine)
        {
            var layerRect = r;
            layerRect.Inflate(size, size);
            c.SaveLayer(layerRect, null);
        }

        var totalChars = block.Lines.SelectMany(l => l.Words).Select(w => w.CharStart + w.Text.Length).DefaultIfEmpty(0).Max();
        var reveal = ns.Kind == "typewriter" ? (int)Math.Round(totalChars * ns.TextRevealProgress) : int.MaxValue;
        if (ns.Glow > 0.01f)
        {
            Draw(ctx, node, block, r, perUnit ? mode : "none", ns, reveal, glow: ns.Glow);
        }
        var caret = Draw(ctx, node, block, r, perUnit ? mode : "none", ns, reveal, glow: 0);

        if (ns.Kind == "typewriter" && ns.TextRevealProgress < 0.999f && caret is { } cp)
        {
            using var cpaint = new SKPaint { Color = ctx.Theme.Accent, IsAntialias = true };
            c.DrawRoundRect(SKRect.Create(cp.X + size * 0.06f, cp.Y - size * 0.78f, Math.Max(2, size * 0.07f), size * 0.95f), size * 0.03f, size * 0.03f, cpaint);
        }

        if (shine) Shine(c, r, size, ns.ShineProgress);
        c.RestoreToCount(save);
    }

    /// <summary>Draws every word; returns the caret position after the last revealed glyph.</summary>
    static SKPoint? Draw(SlidePaintContext ctx, SlideNode node, SlideTextBlock block, SKRect r, string mode, ElementAnimationState ns, int reveal, float glow)
    {
        var c = ctx.Canvas;
        SKPoint? caret = null;
        using var paint = new SKPaint { IsAntialias = true };
        var baseColor = glow > 0 ? ctx.Theme.Accent : node.Color;
        if (glow > 0)
        {
            paint.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, block.FontSize * 0.22f);
        }
        else if (node.Color2 is { } c2)
        {
            paint.Shader = SKShader.CreateLinearGradient(new SKPoint(0, r.Top), new SKPoint(0, r.Bottom), [node.Color, c2], [0.2f, 1f], SKShaderTileMode.Clamp);
        }

        foreach (var line in block.Lines)
        {
            foreach (var word in line.Words)
            {
                if (word.CharStart >= reveal) continue;
                var x = r.Left + word.X;
                var y = r.Top + line.Baseline;
                var glyphLimit = reveal - word.CharStart;
                if (mode == "chars")
                {
                    for (var g = 0; g < word.Run.Glyphs.Length; g++)
                    {
                        if (word.Run.Clusters[g] >= glyphLimit) continue;
                        var idx = node.Index with { Line = line.LineIndex, Word = word.WordIndex, Char = word.CharStart + word.Run.Clusters[g] };
                        var gs = ctx.State(node, idx);
                        if (!gs.IsVisible) continue;
                        var gw = g + 1 < word.Run.X.Length ? word.Run.X[g + 1] - word.Run.X[g] : word.Width - word.Run.X[g];
                        DrawRun(c, word.Run, g, 1, x, y, gs, paint, baseColor, glow, x + word.Run.X[g] + gw / 2, block.FontSize);
                    }
                }
                else
                {
                    var state = mode == "none" ? null : ctx.State(node, node.Index with { Line = line.LineIndex, Word = word.WordIndex, Char = word.CharStart });
                    if (state is not null && !state.IsVisible) continue;
                    var count = word.Run.Glyphs.Length;
                    if (glyphLimit < word.Text.Length) count = word.Run.Clusters.Count(cl => cl < glyphLimit);
                    if (mode == "none") paint.Color = NodePainter.Alpha(baseColor, ns.Opacity * (glow > 0 ? glow * 0.8f : 1));
                    DrawRun(c, word.Run, 0, count, x, y, state, paint, baseColor, glow, x + word.Width / 2, block.FontSize, mode == "none" ? ns.BlurSigma : 0);
                    var end = count >= word.Run.Glyphs.Length ? word.Width : (count < word.Run.X.Length ? word.Run.X[count] : word.Width);
                    caret = new SKPoint(x + end, y);
                }
            }
        }
        return caret;
    }

    static void DrawRun(SKCanvas c, ShapedRun run, int start, int count, float x, float baseline, ElementAnimationState? state, SKPaint paint,
        SKColor baseColor, float glow, float centreX, float size, float nodeBlur = 0)
    {
        if (count <= 0) return;
        using var blob = Blob(run, start, count);
        if (blob is null) return;
        var save = c.Save();
        if (state is not null)
        {
            paint.Color = NodePainter.Alpha(baseColor, state.Opacity * (glow > 0 ? glow * 0.8f : 1));
            c.Translate(state.OffsetX, state.OffsetY);
            if (Math.Abs(state.ScaleX - 1) > 0.001f || Math.Abs(state.ScaleY - 1) > 0.001f || Math.Abs(state.RotationDegrees) > 0.01f)
            {
                var cy = baseline - size * 0.35f;
                c.Translate(centreX, cy);
                c.RotateDegrees(state.RotationDegrees);
                c.Scale(state.ScaleX, state.ScaleY);
                c.Translate(-centreX, -cy);
            }
        }
        var blur = state?.BlurSigma ?? nodeBlur;
        var previous = paint.MaskFilter;
        if (blur > 0.3f && glow <= 0) paint.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, blur);
        c.DrawText(blob, x, baseline, paint);
        if (!ReferenceEquals(previous, paint.MaskFilter))
        {
            paint.MaskFilter?.Dispose();
            paint.MaskFilter = previous;
        }
        c.RestoreToCount(save);
    }

    internal static SKTextBlob? Blob(ShapedRun run, int start, int count)
    {
        using var font = new SKFont(run.Typeface, run.Size) { Subpixel = true, Edging = SKFontEdging.Antialias, Hinting = SKFontHinting.None };
        using var builder = new SKTextBlobBuilder();
        var buffer = builder.AllocateHorizontalRun(font, count, 0);
        buffer.SetGlyphs(run.Glyphs.AsSpan(start, count));
        buffer.SetPositions(run.X.AsSpan(start, count));
        return builder.Build();
    }

    /// <summary>Draws a block without animation (badges, avatars).</summary>
    public static void DrawStatic(SKCanvas c, SlideTextBlock block, float x, float y, SKColor color)
    {
        using var paint = new SKPaint { IsAntialias = true, Color = color };
        foreach (var line in block.Lines)
        {
            foreach (var word in line.Words)
            {
                using var blob = Blob(word.Run, 0, word.Run.Glyphs.Length);
                if (blob is not null) c.DrawText(blob, x + word.X, y + line.Baseline, paint);
            }
        }
    }

    /// <summary>A marker sweep under each line (emphasis <c>highlight</c>).</summary>
    static void Highlight(SKCanvas c, SlideTextBlock block, SKRect r, SlidePaintContext ctx, float progress)
    {
        using var p = new SKPaint { Color = ctx.Theme.Accent.WithAlpha((byte)(ctx.Theme.IsDark ? 120 : 80)), IsAntialias = true };
        var s = block.FontSize;
        foreach (var line in block.Lines)
        {
            if (line.Words.Count == 0) continue;
            var left = r.Left + line.Words[0].X - s * 0.08f;
            var width = line.Width + s * 0.16f;
            var rect = new SKRect(left, r.Top + line.Baseline - s * 0.36f, left + width * progress, r.Top + line.Baseline + s * 0.1f);
            c.DrawRoundRect(rect, s * 0.08f, s * 0.08f, p);
        }
    }

    /// <summary>A diagonal sheen sweeping across the text (emphasis <c>shine</c>); must run inside a layer holding the text.</summary>
    static void Shine(SKCanvas c, SKRect r, float size, float progress)
    {
        var band = Math.Max(size * 1.6f, r.Width * 0.18f);
        var x = r.Left - band + (r.Width + band * 2) * progress;
        using var p = new SKPaint { BlendMode = SKBlendMode.SrcATop, IsAntialias = true };
        p.Shader = SKShader.CreateLinearGradient(new SKPoint(x - band / 2, r.Top), new SKPoint(x + band / 2, r.Bottom),
            [SKColors.White.WithAlpha(0), SKColors.White.WithAlpha(210), SKColors.White.WithAlpha(0)], [0, 0.5f, 1], SKShaderTileMode.Clamp);
        var rr = r;
        rr.Inflate(size, size);
        c.DrawRect(rr, p);
        c.Restore();
    }
}
