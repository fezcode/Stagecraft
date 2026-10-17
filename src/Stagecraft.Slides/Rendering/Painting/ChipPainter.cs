using SkiaSharp;
using Stagecraft.Render.Text;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Text;
using Stagecraft.Slides.Theming;

namespace Stagecraft.Slides.Rendering;

/// <summary>Key-chord chips: each key a raised keycap, followed by the label, in a soft capsule.</summary>
static class ChipPainter
{
    static IReadOnlyList<string> Keys(SlideElement chip) =>
        string.IsNullOrWhiteSpace(chip.KeysChord)
            ? []
            : chip.KeysChord.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(KeyName).ToList();

    static string KeyName(string k) => k.ToLowerInvariant() switch
    {
        "ctrl" or "control" => "Ctrl",
        "shift" => "Shift",
        "alt" => "Alt",
        "win" or "meta" or "super" => "Win",
        "cmd" or "command" => "⌘",
        "enter" or "return" => "Enter",
        "esc" or "escape" => "Esc",
        "tab" => "Tab",
        "space" => "Space",
        "up" or "arrowup" => "↑",
        "down" or "arrowdown" => "↓",
        "left" or "arrowleft" => "←",
        "right" or "arrowright" => "→",
        "backspace" => "⌫",
        "delete" or "del" => "Del",
        var s when s.Length == 1 => s.ToUpperInvariant(),
        var s => char.ToUpperInvariant(s[0]) + s[1..],
    };

    static SlideTextStyle KeyStyle(SlideTheme t) => new(FontRole.Ui, 600, 25f * t.Unit, t.Ink) { MaxLines = 1, LineHeight = 1.1f };

    static SlideTextStyle LabelStyle(SlideTheme t) => new(FontRole.Ui, 500, 27f * t.Unit, t.Ink) { MaxLines = 1, LineHeight = 1.2f };

    static string? Label(SlideElement chip) => chip.Label ?? (string.IsNullOrEmpty(chip.Text) ? null : chip.Text);

    public static SKSize Measure(SlideElement chip, SlideTheme t)
    {
        ArgumentNullException.ThrowIfNull(chip);
        var (w, h) = Geometry(chip, t, out _);
        return new SKSize(w, h);
    }

    static (float W, float H) Geometry(SlideElement chip, SlideTheme t, out List<(string Key, float Width)> caps)
    {
        var pad = 9f * t.Unit;
        var capH = 48f * t.Unit;
        var gap = 6f * t.Unit;
        caps = Keys(chip).Select(k => (k, Math.Max(capH, SlideTextLayout.MeasureWidth(k, KeyStyle(t)) + 24f * t.Unit))).ToList();
        var w = pad * 2 + caps.Sum(c => c.Width) + gap * Math.Max(0, caps.Count - 1);
        if (Label(chip) is { } label)
        {
            w += (caps.Count > 0 ? 14f * t.Unit : 10f * t.Unit) + SlideTextLayout.MeasureWidth(label, LabelStyle(t)) + 8f * t.Unit;
        }
        return (w, capH + pad * 2);
    }

    public static void Paint(SlidePaintContext ctx, SlideNode node)
    {
        if (node.Data is not SlideElement chip) return;
        var t = ctx.Theme;
        var c = ctx.Canvas;
        var r = node.Rect;
        Geometry(chip, t, out var caps);
        var pad = 9f * t.Unit;
        var capH = 48f * t.Unit;

        CardPainter.Shadow(c, r, r.Height / 2, t, 0.45f);
        using var bg = new SKPaint { Color = t.Surface, IsAntialias = true };
        c.DrawRoundRect(r, r.Height / 2, r.Height / 2, bg);
        using var border = new SKPaint { Color = t.BorderStrong, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.25f * t.Unit };
        c.DrawRoundRect(r, r.Height / 2, r.Height / 2, border);

        var x = r.Left + pad;
        var y = r.Top + pad;
        foreach (var (key, w) in caps)
        {
            var cap = SKRect.Create(x, y, w, capH);
            var rad = 10f * t.Unit;
            using var edge = new SKPaint { Color = SlideTheme.Mix(t.SurfaceRaised, SKColors.Black, t.IsDark ? 0.45f : 0.12f), IsAntialias = true };
            c.DrawRoundRect(cap, rad, rad, edge);
            var face = cap;
            face.Bottom -= 3f * t.Unit;
            using var top = new SKPaint { IsAntialias = true };
            top.Shader = SKShader.CreateLinearGradient(new SKPoint(0, face.Top), new SKPoint(0, face.Bottom),
                [NodePainter.Lift(t, t.SurfaceRaised, 0.06f), t.SurfaceRaised], [0, 1], SKShaderTileMode.Clamp);
            c.DrawRoundRect(face, rad, rad, top);
            using var capBorder = new SKPaint { Color = t.Border, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = t.Unit };
            c.DrawRoundRect(cap, rad, rad, capBorder);

            var style = KeyStyle(t) with { Align = SlideTextAlign.Center };
            var block = SlideTextLayout.Layout(key, style, w);
            TextPainter.DrawStatic(c, block, cap.Left, face.MidY - block.Height / 2, t.Ink);
            x += w + 6f * t.Unit;
        }

        if (Label(chip) is { } label)
        {
            x += caps.Count > 0 ? 8f * t.Unit : 10f * t.Unit;
            var block = SlideTextLayout.Layout(label, LabelStyle(t), r.Right - x);
            TextPainter.DrawStatic(c, block, x, r.MidY - block.Height / 2, caps.Count > 0 ? SlideTheme.Mix(t.Ink, t.Muted, 0.3f) : t.Ink);
        }
    }
}
