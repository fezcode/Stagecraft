using SkiaSharp;

namespace Stagecraft.Render.Transitions;

/// <summary>
/// Scene transitions (spec 03 §8): composites the outgoing frame A and incoming frame B at progress p ∈ [0, 1].
/// Every name of the language's transition set is implemented: cut, fade, dip-to-black, dip-to-color, slide-*, push-*,
/// zoom-in, zoom-out, zoom-blur, whip-pan, iris, wipe-*, morph.
/// </summary>
public static class TransitionCompositor
{
    public static IReadOnlyList<string> Names { get; } =
    [
        "cut", "fade", "dip-to-black", "dip-to-color", "slide-left", "slide-right", "slide-up", "slide-down",
        "push-left", "push-right", "push-up", "push-down", "zoom-in", "zoom-out", "zoom-blur", "whip-pan", "iris",
        "wipe-left", "wipe-right", "wipe-up", "wipe-down", "morph",
    ];

    static float InOut(double p) => (float)(p < 0.5 ? 4 * p * p * p : 1 - Math.Pow(-2 * p + 2, 3) / 2);

    public static void Composite(SKCanvas canvas, SKImage a, SKImage b, string kind, double progress, SKColor color, int w, int h)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        ArgumentNullException.ThrowIfNull(kind);
        var p = Math.Clamp(progress, 0, 1);
        var e = InOut(p);
        var full = SKRect.Create(w, h);
        using var paint = new SKPaint { IsAntialias = true };
        var sampling = new SKSamplingOptions(SKFilterMode.Linear);

        void Draw(SKImage img, float alpha = 1, float dx = 0, float dy = 0, float scale = 1)
        {
            paint.Color = SKColors.White.WithAlpha((byte)Math.Clamp(alpha * 255, 0, 255));
            var rw = w * scale;
            var rh = h * scale;
            canvas.DrawImage(img, SKRect.Create((w - rw) / 2 + dx, (h - rh) / 2 + dy, rw, rh), sampling, paint);
        }

        (float X, float Y) Dir(string name) => name.EndsWith("left", StringComparison.Ordinal) ? (-1, 0)
            : name.EndsWith("right", StringComparison.Ordinal) ? (1, 0)
            : name.EndsWith("up", StringComparison.Ordinal) ? (0, -1)
            : (0, 1);

        switch (kind)
        {
            case "cut":
                Draw(p < 0.5 ? a : b);
                return;
            case "dip-to-black":
            case "dip-to-color":
            {
                var dip = kind == "dip-to-black" ? SKColors.Black : color;
                canvas.Clear(dip);
                if (p < 0.5) Draw(a, 1 - InOut(p * 2));
                else Draw(b, InOut((p - 0.5) * 2));
                return;
            }
            case "slide-left" or "slide-right" or "slide-up" or "slide-down":
            {
                var (dx, dy) = Dir(kind);
                Draw(a, 1, 0, 0, 1 - 0.04f * e);
                using (var shadow = new SKPaint { Color = new SKColor(0, 0, 0, (byte)(90 * e)) })
                {
                    canvas.DrawRect(full, shadow);
                }
                Draw(b, 1, -dx * w * (1 - e), -dy * h * (1 - e));
                return;
            }
            case "push-left" or "push-right" or "push-up" or "push-down":
            {
                var (dx, dy) = Dir(kind);
                Draw(a, 1, dx * w * e, dy * h * e);
                Draw(b, 1, -dx * w * (1 - e), -dy * h * (1 - e));
                return;
            }
            case "zoom-in":
                Draw(b, e, 0, 0, 0.92f + 0.08f * e);
                Draw(a, 1 - e, 0, 0, 1 + 0.25f * e);
                return;
            case "zoom-out":
                Draw(b, 1, 0, 0, 1.12f - 0.12f * e);
                Draw(a, 1 - e, 0, 0, 1 - 0.2f * e);
                return;
            case "zoom-blur":
            {
                // Radial streaks: the frame drawn several times at growing scales, strongest mid-way.
                var img = p < 0.5 ? a : b;
                var strength = (float)Math.Sin(p * Math.PI);
                Draw(img, 1, 0, 0, p < 0.5 ? 1 + 0.3f * InOut(p * 2) : 1.3f - 0.3f * InOut((p - 0.5) * 2));
                for (var i = 1; i <= 6; i++)
                {
                    Draw(img, 0.16f * strength, 0, 0, 1 + 0.06f * i * strength + (p < 0.5 ? 0.3f * InOut(p * 2) : 0));
                }
                return;
            }
            case "whip-pan":
            {
                // A fast push with horizontal motion blur that peaks mid-way.
                var blur = (float)(Math.Sin(p * Math.PI) * w * 0.035);
                using var filter = blur > 0.5f ? SKImageFilter.CreateBlur(blur, 0.01f, SKShaderTileMode.Clamp) : null;
                using var layer = new SKPaint { ImageFilter = filter };
                canvas.SaveLayer(layer);
                Draw(a, 1, -w * e, 0);
                Draw(b, 1, w * (1 - e), 0);
                canvas.Restore();
                return;
            }
            case "iris":
            {
                Draw(a);
                var r = e * MathF.Sqrt(w * w + h * h) / 2;
                canvas.Save();
                using var hole = new SKPath();
                hole.AddCircle(w / 2f, h / 2f, Math.Max(0.5f, r));
                canvas.ClipPath(hole, antialias: true);
                Draw(b);
                canvas.Restore();
                return;
            }
            case "wipe-left" or "wipe-right" or "wipe-up" or "wipe-down":
            {
                var (dx, dy) = Dir(kind);
                Draw(a);
                var feather = Math.Max(w, h) * 0.06f;
                var horizontal = dx != 0;
                var length = horizontal ? w : h;
                var edge = -feather + (length + 2 * feather) * e;
                var from = dx > 0 || dy > 0 ? edge + feather : length - edge - feather;
                var to = dx > 0 || dy > 0 ? edge - feather : length - edge + feather;
                using var mask = new SKPaint();
                canvas.SaveLayer(full, null);
                Draw(b);
                mask.BlendMode = SKBlendMode.DstIn;
                mask.Shader = SKShader.CreateLinearGradient(
                    horizontal ? new SKPoint(to, 0) : new SKPoint(0, to), horizontal ? new SKPoint(from, 0) : new SKPoint(0, from),
                    [SKColors.Black, SKColors.Transparent], SKShaderTileMode.Clamp);
                canvas.DrawRect(full, mask);
                canvas.Restore();
                return;
            }
            default: // fade, morph
                Draw(a);
                Draw(b, kind == "morph" ? (float)p : e);
                return;
        }
    }
}
