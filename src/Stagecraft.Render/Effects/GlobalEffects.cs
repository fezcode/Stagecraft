using SkiaSharp;
using Stagecraft.Render.Cursor;
using Stagecraft.Render.Directives;
using Stagecraft.Render.Themes;

namespace Stagecraft.Render.Effects;

/// <summary>
/// Whole-frame effects (spec 03 §3 layer 8, §10): colour grade, vignette, film grain, letterbox bars, the progress bar
/// with chapter ticks, a corner watermark — plus the confetti burst (deterministic, physics evaluated in closed form).
/// </summary>
public static class GlobalEffects
{
    /// <summary>A colour matrix for a grade name, or null.</summary>
    public static SKColorFilter? Grade(string? name) => name switch
    {
        "warm" => SKColorFilter.CreateColorMatrix([1.08f, 0.02f, 0, 0, 0.01f, 0, 1.0f, 0, 0, 0, 0, -0.02f, 0.9f, 0, 0, 0, 0, 0, 1, 0]),
        "cool" => SKColorFilter.CreateColorMatrix([0.92f, 0, 0.02f, 0, 0, 0, 1.0f, 0.02f, 0, 0, 0.02f, 0.02f, 1.08f, 0, 0.01f, 0, 0, 0, 1, 0]),
        "teal-orange" => SKColorFilter.CreateColorMatrix([1.1f, 0.03f, -0.06f, 0, 0.01f, -0.03f, 1.02f, 0.02f, 0, 0, -0.08f, 0.06f, 1.06f, 0, 0.015f, 0, 0, 0, 1, 0]),
        "mono" => SKColorFilter.CreateColorMatrix([0.3f, 0.59f, 0.11f, 0, 0, 0.3f, 0.59f, 0.11f, 0, 0, 0.3f, 0.59f, 0.11f, 0, 0, 0, 0, 0, 1, 0]),
        "vivid" => SKColorFilter.CreateColorMatrix([1.18f, -0.12f, -0.06f, 0, 0, -0.06f, 1.14f, -0.08f, 0, 0, -0.06f, -0.1f, 1.16f, 0, 0, 0, 0, 0, 1, 0]),
        _ => null,
    };

    public static void Vignette(SKCanvas canvas, int w, int h, double amount)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        if (amount <= 0) return;
        using var paint = new SKPaint();
        paint.Shader = SKShader.CreateRadialGradient(new SKPoint(w / 2f, h / 2f), MathF.Sqrt(w * w + h * h) / 2,
            [new SKColor(0, 0, 0, 0), new SKColor(0, 0, 0, 0), new SKColor(0, 0, 0, (byte)Math.Clamp(amount * 255, 0, 255))], [0, 0.55f, 1], SKShaderTileMode.Clamp);
        canvas.DrawRect(0, 0, w, h, paint);
    }

    public static void Grain(SKCanvas canvas, int w, int h, double amount, int frameIndex)
    {
        if (amount <= 0) return;
        Noise.Apply(canvas, w, h, amount, frameIndex);
    }

    /// <summary>Bar height for a target aspect ratio (2.39 → cinema bars), or 0.</summary>
    public static float LetterboxBar(int w, int h, double ratio) => ratio <= 0 || w / (double)h >= ratio ? 0 : (float)((h - w / ratio) / 2);

    public static void Letterbox(SKCanvas canvas, int w, int h, float bar)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        if (bar <= 0) return;
        using var paint = new SKPaint { Color = SKColors.Black };
        canvas.DrawRect(0, 0, w, bar, paint);
        canvas.DrawRect(0, h - bar, w, bar, paint);
    }

    public static void ProgressBar(SKCanvas canvas, int w, int h, float bottom, double progress, IReadOnlyList<double> ticks, RenderTheme theme)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(ticks);
        ArgumentNullException.ThrowIfNull(theme);
        var u = h / 1080f;
        var height = 5 * u;
        var y = h - bottom - height;
        using var track = new SKPaint { Color = new SKColor(255, 255, 255, 40) };
        canvas.DrawRect(0, y, w, height, track);
        using var fill = new SKPaint { Color = theme.ResolveColor("accent") };
        canvas.DrawRect(0, y, (float)(w * Math.Clamp(progress, 0, 1)), height, fill);
        using var tick = new SKPaint { Color = new SKColor(0, 0, 0, 120) };
        foreach (var p in ticks)
        {
            if (p > 0.001 && p < 0.999) canvas.DrawRect((float)(w * p) - u, y, 2 * u, height, tick);
        }
    }

    public static void Watermark(SKCanvas canvas, int w, int h, float bottom, string file, IReadOnlyList<string> dirs, RenderTheme theme)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(dirs);
        var path = Path.IsPathRooted(file) ? file : dirs.Select(d => Path.Combine(d, file)).FirstOrDefault(File.Exists);
        if (path is null || !File.Exists(path)) return;
        var art = CursorLibrary.Custom(path, null, null);
        var u = h / 1080f;
        var size = 56 * u;
        var scale = size / Math.Max(art.Bounds.Width, art.Bounds.Height);
        canvas.Save();
        canvas.Translate(w - size - 28 * u, h - bottom - size - 28 * u);
        canvas.Scale(scale);
        canvas.Translate(-art.Bounds.Left, -art.Bounds.Top);
        using var paint = new SKPaint { Color = SKColors.White.WithAlpha(205) };
        canvas.DrawPicture(art.Picture(SKColors.White, theme, false), paint);
        canvas.Restore();
    }

    /// <summary>A deterministic confetti burst from <paramref name="origin"/> (canvas px).</summary>
    public static void Confetti(SKCanvas canvas, SKPoint origin, double age, double duration, float u, RenderTheme theme, int seed)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(theme);
        if (age < 0 || age > duration) return;
        SKColor[] palette =
        [
            theme.ResolveColor("accent"), theme.ResolveColor("accent2"), theme.ResolveColor("success"), theme.ResolveColor("danger"),
            new SKColor(250, 204, 21), SKColors.White,
        ];
        var rng = new Random(seed);
        using var paint = new SKPaint { IsAntialias = true };
        var fade = (float)Math.Clamp((duration - age) / (duration * 0.35), 0, 1);
        const double drag = 1.6;
        for (var i = 0; i < 140; i++)
        {
            var angle = (-90 + (rng.NextDouble() - 0.5) * 120) * Math.PI / 180;
            var speed = (650 + rng.NextDouble() * 900) * u;
            var vx = Math.Cos(angle) * speed;
            var vy = Math.Sin(angle) * speed;
            var gravity = 1500 * u;
            var size = (float)((7 + rng.NextDouble() * 8) * u);
            var spin = (rng.NextDouble() - 0.5) * 900;
            var flutter = rng.NextDouble() * Math.PI * 2;
            var color = palette[rng.Next(palette.Length)];
            // Linear drag: x = v/k (1 - e^-kt); y adds gravity's terminal-velocity term.
            var e = Math.Exp(-drag * age);
            var x = origin.X + vx / drag * (1 - e);
            var y = origin.Y + vy / drag * (1 - e) + gravity / drag * (age - (1 - e) / drag);
            canvas.Save();
            canvas.Translate((float)x, (float)y);
            canvas.RotateDegrees((float)(spin * age));
            canvas.Scale(1, (float)Math.Abs(Math.Cos(age * 9 + flutter)) * 0.8f + 0.2f);
            paint.Color = color.WithAlpha((byte)(255 * fade));
            canvas.DrawRect(-size / 2, -size / 4, size, size / 2, paint);
            canvas.Restore();
        }
    }

    /// <summary>The confetti bursts active at <paramref name="t"/>.</summary>
    public static IEnumerable<ConfettiDirective> Active(IReadOnlyList<ConfettiDirective> bursts, double t) =>
        bursts.Where(b => t >= b.T && t <= b.T + b.Duration);
}
