using SkiaSharp;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Theming;

namespace Stagecraft.Slides.Rendering;

/// <summary>
/// An animated mesh gradient: five large, soft colour fields kept towards the edges, drifting on smooth
/// deterministic noise (<c>drift</c>) or pulsing in size (<c>breathe</c>). Colours are deepened for dark themes and
/// neutral colours (e.g. <c>ink</c>) become the second accent, so the mesh is rich but never washes out; a calm,
/// darker centre keeps titles, kickers and muted subtitles readable.
/// </summary>
static class MeshBackground
{
    // Base positions (fractions of the canvas) sit near the edges and corners, away from the text column.
    static readonly (float X, float Y, float R, float Fx, float Fy, float Phase)[] Fields =
    [
        (0.08f, 0.12f, 0.62f, 0.31f, 0.23f, 0.0f),
        (0.92f, 0.18f, 0.58f, 0.19f, 0.29f, 1.7f),
        (0.82f, 0.95f, 0.66f, 0.27f, 0.17f, 3.1f),
        (0.14f, 0.90f, 0.54f, 0.23f, 0.33f, 4.4f),
        (0.50f, -0.10f, 0.50f, 0.15f, 0.21f, 5.6f),
    ];

    public static void Draw(SlidePaintContext ctx, SKRect b, SlideBackgroundSpec bg)
    {
        var t = ctx.Theme;
        var c = ctx.Canvas;
        c.DrawRect(b, SlideBackgroundRenderer.Fill(t.Paper));

        var colors = Palette(t, bg);
        var mode = bg.AnimationMode ?? "drift";
        var time = ctx.Time * Math.Max(0, bg.Speed);
        var size = Math.Max(b.Width, b.Height);
        for (var i = 0; i < Fields.Length; i++)
        {
            var f = Fields[i];
            var dx = 0f;
            var dy = 0f;
            var scale = 1f;
            if (mode == "drift")
            {
                dx = (float)(Math.Sin(time * f.Fx + f.Phase) * 0.09 + Math.Sin(time * f.Fy * 1.7 + f.Phase * 2) * 0.04);
                dy = (float)(Math.Cos(time * f.Fy + f.Phase) * 0.08 + Math.Sin(time * f.Fx * 1.3 + f.Phase) * 0.03);
            }
            else if (mode == "breathe")
            {
                scale = 1f + 0.12f * (float)Math.Sin(time * 0.9 + f.Phase);
            }
            var centre = new SKPoint(b.Left + b.Width * (f.X + dx), b.Top + b.Height * (f.Y + dy));
            var alpha = t.IsDark ? 0.74f : 0.4f;
            SlideBackgroundRenderer.Glow(c, centre, size * f.R * scale, colors[i % colors.Count], alpha);
        }

        // Calm centre: a soft paper-coloured scrim behind the text column, then a vignette for depth.
        using var scrim = new SKPaint { IsAntialias = true };
        scrim.Shader = SKShader.CreateRadialGradient(new SKPoint(b.MidX, b.MidY), Math.Max(b.Width, b.Height) * 0.5f,
            [t.Paper.WithAlpha((byte)(t.IsDark ? 236 : 226)), t.Paper.WithAlpha((byte)(t.IsDark ? 190 : 160)), t.Paper.WithAlpha(0)],
            [0, 0.55f, 1], SKShaderTileMode.Clamp);
        c.DrawRect(b, scrim);
        SlideBackgroundRenderer.Vignette(c, b, t, t.IsDark ? 0.5f : 0.12f);
    }

    static List<SKColor> Palette(SlideTheme t, SlideBackgroundSpec bg)
    {
        var requested = (bg.Colors ?? []).Select(n => t.Resolve(n, t.Accent)).ToList();
        if (requested.Count == 0) requested = [t.Accent, t.Accent2];
        var result = new List<SKColor>();
        foreach (var col in requested)
        {
            // Colours that sit at the text end of the scale (ink on dark, ink on light) would wash the mesh out or
            // muddy it; they become the second accent instead.
            var lum = SlideTheme.Luminance(col);
            col.ToHsl(out var h, out var s, out var l);
            var c = s < 15f || (t.IsDark ? lum > 0.6 : lum < 0.12) ? t.Accent2 : col;
            c.ToHsl(out h, out s, out l);
            c = t.IsDark
                ? SKColor.FromHsl(h, Math.Min(100, s * 1.05f), Math.Min(l, 58f))
                : SKColor.FromHsl(h, Math.Min(100, s * 0.9f), Math.Max(l, 72f));
            if (t.IsDark)
            {
                // Same perceived depth for every hue: bright hues (greens, cyans) are dimmed to a luminance ceiling.
                c.ToHsl(out h, out s, out l);
                while (SlideTheme.Luminance(c) > 0.16 && l > 20f)
                {
                    l -= 2f;
                    c = SKColor.FromHsl(h, s, l);
                }
            }
            result.Add(c);
        }
        // Five fields from the palette, alternating so neighbours differ, with a deep tone for depth.
        var deep = t.IsDark ? SlideTheme.Mix(result[0], SKColors.Black, 0.55f) : SlideTheme.Mix(result[^1], SKColors.White, 0.3f);
        return [result[0], result[Math.Min(1, result.Count - 1)], result[0], deep, result[^1]];
    }
}
