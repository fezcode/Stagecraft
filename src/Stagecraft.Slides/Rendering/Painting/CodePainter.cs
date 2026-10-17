using SkiaSharp;
using Stagecraft.Render.Text;
using Stagecraft.Slides.Rendering.Layouts;
using Stagecraft.Slides.Theming;

namespace Stagecraft.Slides.Rendering;

/// <summary>
/// An editor window: chrome with filename, line numbers, syntax colours, highlighted lines, and an animated diff
/// (removed lines dim and strike through, then added lines sweep in).
/// </summary>
static class CodePainter
{
    public static void Paint(SlidePaintContext ctx, SlideNode node)
    {
        if (node.Data is not CodeData data) return;
        var t = ctx.Theme;
        var c = ctx.Canvas;
        var r = node.Rect;
        var rad = node.Radius;

        CardPainter.Shadow(c, r, rad, t, 1f);
        using (var bg = new SKPaint { Color = t.IsDark ? SlideTheme.Mix(t.Paper, SKColors.Black, 0.25f) : SKColors.White, IsAntialias = true })
        {
            c.DrawRoundRect(r, rad, rad, bg);
        }
        var chrome = 56f * t.Unit;
        c.Save();
        c.ClipRoundRect(new SKRoundRect(r, rad), SKClipOperation.Intersect, true);
        using (var bar = new SKPaint { Color = t.Surface })
        {
            c.DrawRect(new SKRect(r.Left, r.Top, r.Right, r.Top + chrome), bar);
        }
        c.Restore();
        using (var sep = new SKPaint { Color = t.Border, StrokeWidth = t.Unit, IsAntialias = true })
        {
            c.DrawLine(r.Left, r.Top + chrome, r.Right, r.Top + chrome, sep);
        }
        SKColor[] lights = [new(0xff, 0x5f, 0x57), new(0xfe, 0xbc, 0x2e), new(0x28, 0xc8, 0x40)];
        for (var i = 0; i < 3; i++)
        {
            using var dot = new SKPaint { Color = t.IsDark ? lights[i].WithAlpha(210) : lights[i], IsAntialias = true };
            c.DrawCircle(r.Left + 28f * t.Unit + i * 22f * t.Unit, r.Top + chrome / 2, 6.5f * t.Unit, dot);
        }
        if (data.Caption is { } caption)
        {
            var style = new Text.SlideTextStyle(FontRole.Mono, 500, 19f * t.Unit, t.Muted) { Align = Text.SlideTextAlign.Center, MaxLines = 1 };
            var block = Text.SlideTextLayout.Layout(caption, style, r.Width * 0.6f);
            TextPainter.DrawStatic(c, block, r.MidX - r.Width * 0.3f, r.Top + chrome / 2 - block.Height / 2, t.Muted);
        }

        var size = data.FontSize;
        var lh = size * 1.6f;
        var pad = t.Space(4);
        var gutter = 64f * t.Unit;
        var top = r.Top + chrome + pad;
        using var font = new SKFont(FontLibrary.Get(FontRole.Mono, 500), size) { Subpixel = true, Edging = SKFontEdging.Antialias };
        using var numFont = new SKFont(FontLibrary.Get(FontRole.Mono, 400), size * 0.86f) { Subpixel = true, Edging = SKFontEdging.Antialias };
        var removePhase = Math.Clamp((ctx.Time - 1.0) / 0.5, 0, 1);
        var addPhase = Math.Clamp((ctx.Time - 1.35) / 0.55, 0, 1);

        for (var i = 0; i < data.Lines.Count; i++)
        {
            var line = data.Lines[i];
            var y = top + i * lh;
            if (y + lh > r.Bottom + 1) break;
            var state = ctx.State(node, node.Index with { Line = i });
            if (!state.IsVisible) continue;
            var added = data.Diff && line.StartsWith('+');
            var removed = data.Diff && line.StartsWith('-');
            var alpha = state.Opacity * (added ? (float)addPhase : 1f) * (removed ? 1f - 0.55f * (float)removePhase : 1f);
            if (alpha <= 0.003f) continue;

            c.Save();
            c.Translate(state.OffsetX, state.OffsetY);
            var band = new SKRect(r.Left, y, r.Right, y + lh);
            var highlighted = data.Highlights.Contains(i + 1);
            if (highlighted || added || removed)
            {
                var col = added ? t.Success : removed ? t.Danger : t.Accent;
                var sweep = added ? (float)addPhase : 1f;
                using var hp = new SKPaint { Color = NodePainter.Alpha(col.WithAlpha((byte)(t.IsDark ? 44 : 30)), alpha) };
                c.DrawRect(new SKRect(band.Left, band.Top, band.Left + band.Width * sweep, band.Bottom), hp);
                using var bar = new SKPaint { Color = NodePainter.Alpha(col, alpha) };
                c.DrawRect(SKRect.Create(band.Left, band.Top, 3.5f * t.Unit, lh), bar);
            }

            var baseline = y + lh / 2 + size * 0.36f;
            using (var np = new SKPaint { Color = NodePainter.Alpha(t.Muted.WithAlpha(150), alpha), IsAntialias = true })
            {
                c.DrawText((i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), r.Left + pad + gutter - 18f * t.Unit, baseline, SKTextAlign.Right, numFont, np);
            }

            var x = r.Left + pad + gutter;
            var body = line;
            if (added || removed)
            {
                using var sign = new SKPaint { Color = NodePainter.Alpha(added ? t.Success : t.Danger, alpha), IsAntialias = true };
                c.DrawText(line[..1], x - 14f * t.Unit, baseline, SKTextAlign.Right, font, sign);
                body = line.Length > 1 ? line[1..].TrimStart(' ') : "";
                if (line.Length > 1 && line[1] == ' ' && line.Length > 2) body = line[2..];
            }
            var lineStart = x;
            foreach (var token in SyntaxHighlighter.Tokenize(body, data.Language))
            {
                using var tp = new SKPaint { Color = NodePainter.Alpha(removed ? t.Muted : ColorFor(token.Kind, t), alpha), IsAntialias = true };
                c.DrawText(token.Text, x, baseline, font, tp);
                x += font.MeasureText(token.Text);
            }
            if (removed && removePhase > 0)
            {
                using var strike = new SKPaint { Color = NodePainter.Alpha(t.Danger, alpha), StrokeWidth = 2f * t.Unit, IsAntialias = true };
                var midY = baseline - size * 0.3f;
                c.DrawLine(lineStart, midY, lineStart + (x - lineStart) * (float)removePhase, midY, strike);
            }
            c.Restore();
        }

        using var border = new SKPaint { Color = t.BorderStrong, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.25f * t.Unit };
        c.DrawRoundRect(r, rad, rad, border);
    }

    public static SKColor ColorFor(CodeTokenKind kind, SlideTheme t) => (kind, t.IsDark) switch
    {
        (CodeTokenKind.Keyword, true) => SlideTheme.Mix(t.Accent, SKColors.White, 0.42f),
        (CodeTokenKind.Keyword, false) => t.Accent,
        (CodeTokenKind.String, true) => new SKColor(0x86, 0xe1, 0xb0),
        (CodeTokenKind.String, false) => new SKColor(0x15, 0x80, 0x3d),
        (CodeTokenKind.Number, true) => new SKColor(0xf7, 0xb2, 0x67),
        (CodeTokenKind.Number, false) => new SKColor(0xb4, 0x53, 0x09),
        (CodeTokenKind.Function, true) => SlideTheme.Mix(t.Accent2, SKColors.White, 0.25f),
        (CodeTokenKind.Function, false) => new SKColor(0x03, 0x69, 0xa1),
        (CodeTokenKind.Type, true) => new SKColor(0xff, 0xd8, 0x7a),
        (CodeTokenKind.Type, false) => new SKColor(0x7c, 0x3a, 0xed),
        (CodeTokenKind.Comment, _) => t.Muted,
        (CodeTokenKind.Punctuation, _) => SlideTheme.Mix(t.Ink, t.Muted, 0.45f),
        _ => SlideTheme.Mix(t.Ink, t.Muted, 0.12f),
    };
}
