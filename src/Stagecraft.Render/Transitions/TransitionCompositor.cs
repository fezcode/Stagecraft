using System.Runtime.InteropServices;
using SkiaSharp;

namespace Stagecraft.Render.Transitions;

/// <summary>
/// Composites two rendered frames according to a named transition (<c>cut</c>, <c>fade</c>, <c>dip-to-black</c>,
/// <c>dip-to-color</c>, <c>slide-*</c>, <c>push-*</c>, <c>zoom-in</c>, <c>zoom-out</c>, <c>zoom-blur</c>,
/// <c>whip-pan</c>, <c>iris</c>, <c>wipe-*</c>, <c>morph</c>) at progress <c>p ∈ [0, 1]</c> (spec 03 §8).
/// </summary>
public static class TransitionCompositor
{
    public static RawCanvasFrame Composite(
        RawCanvasFrame frameA,
        RawCanvasFrame frameB,
        string transitionName,
        double progress,
        SKColor? dipColor = null)
    {
        ArgumentNullException.ThrowIfNull(frameA);
        ArgumentNullException.ThrowIfNull(frameB);

        var p = (float)Math.Clamp(progress, 0.0, 1.0);
        // Smoothstep easing for transitions
        var eased = p * p * (3f - 2f * p);
        var kind = (transitionName ?? "fade").Trim().ToLowerInvariant();

        if (kind == "cut" || p >= 0.999f) return frameB;
        if (p <= 0.001f) return frameA;

        var w = frameB.Width;
        var h = frameB.Height;
        var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;

        using var bmpA = ToBitmap(frameA);
        using var bmpB = ToBitmap(frameB);

        if (kind is "dip-to-black" or "dip-to-color")
        {
            var color = dipColor ?? SKColors.Black;
            if (eased < 0.5f)
            {
                canvas.DrawBitmap(bmpA, 0, 0);
                using var dipPaint = new SKPaint { Color = color.WithAlpha((byte)(eased * 2f * 255f)) };
                canvas.DrawRect(0, 0, w, h, dipPaint);
            }
            else
            {
                canvas.DrawBitmap(bmpB, 0, 0);
                using var dipPaint = new SKPaint { Color = color.WithAlpha((byte)((1f - eased) * 2f * 255f)) };
                canvas.DrawRect(0, 0, w, h, dipPaint);
            }
        }
        else if (kind.StartsWith("slide-", StringComparison.Ordinal) || kind.StartsWith("push-", StringComparison.Ordinal))
        {
            var isPush = kind.StartsWith("push-", StringComparison.Ordinal);
            var dir = kind[(kind.IndexOf('-') + 1)..];
            var (dx, dy) = dir switch
            {
                "right" => (-1f, 0f),
                "up" => (0f, 1f),
                "down" => (0f, -1f),
                _ => (1f, 0f), // slide-left default
            };

            if (isPush)
            {
                canvas.DrawBitmap(bmpA, -dx * eased * w, -dy * eased * h);
            }
            else
            {
                canvas.DrawBitmap(bmpA, 0, 0);
            }
            canvas.DrawBitmap(bmpB, dx * (1f - eased) * w, dy * (1f - eased) * h);
        }
        else if (kind.StartsWith("wipe-", StringComparison.Ordinal))
        {
            canvas.DrawBitmap(bmpA, 0, 0);
            canvas.Save();
            var dir = kind["wipe-".Length..];
            var clip = dir switch
            {
                "right" => new SKRect(0, 0, w * eased, h),
                "down" => new SKRect(0, 0, w, h * eased),
                "up" => new SKRect(0, h * (1f - eased), w, h),
                _ => new SKRect(w * (1f - eased), 0, w, h),
            };
            canvas.ClipRect(clip);
            canvas.DrawBitmap(bmpB, 0, 0);
            canvas.Restore();
        }
        else if (kind == "iris")
        {
            canvas.DrawBitmap(bmpA, 0, 0);
            canvas.Save();
            var maxR = (float)Math.Sqrt(w * w + h * h) * 0.55f;
            using var path = new SKPath();
            path.AddCircle(w * 0.5f, h * 0.5f, maxR * eased);
            canvas.ClipPath(path, SKClipOperation.Intersect, antialias: true);
            canvas.DrawBitmap(bmpB, 0, 0);
            canvas.Restore();
        }
        else if (kind is "zoom-in" or "zoom-out" or "zoom-blur" or "whip-pan")
        {
            canvas.DrawBitmap(bmpA, 0, 0);
            canvas.Save();
            var cx = w * 0.5f;
            var cy = h * 0.5f;
            var scale = kind == "zoom-out" ? (1.25f - 0.25f * eased) : (0.82f + 0.18f * eased);
            canvas.Translate(cx, cy);
            canvas.Scale(scale, scale);
            canvas.Translate(-cx, -cy);
            using var paintB = new SKPaint { Color = SKColors.White.WithAlpha((byte)(eased * 255f)), IsAntialias = true };
            if (kind is "zoom-blur" or "whip-pan")
            {
                var blurSigma = (1f - Math.Abs(2f * eased - 1f)) * 12f;
                paintB.ImageFilter = SKImageFilter.CreateBlur(blurSigma, kind == "whip-pan" ? 1f : blurSigma);
            }
            canvas.DrawBitmap(bmpB, 0, 0, paintB);
            canvas.Restore();
        }
        else
        {
            // Default fade / morph crossfade
            canvas.DrawBitmap(bmpA, 0, 0);
            using var alphaPaint = new SKPaint { Color = SKColors.White.WithAlpha((byte)(eased * 255f)), IsAntialias = true };
            canvas.DrawBitmap(bmpB, 0, 0, alphaPaint);
        }

        using var snapshot = surface.Snapshot();
        var outBytes = new byte[w * h * 4];
        var gc = GCHandle.Alloc(outBytes, GCHandleType.Pinned);
        try
        {
            snapshot.ReadPixels(info, gc.AddrOfPinnedObject(), w * 4, 0, 0);
        }
        finally
        {
            gc.Free();
        }

        return new RawCanvasFrame(w, h, outBytes);
    }

    static SKBitmap ToBitmap(RawCanvasFrame frame)
    {
        var info = new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var bmp = new SKBitmap(info);
        Marshal.Copy(frame.BgraPixels, 0, bmp.GetPixels(), frame.BgraPixels.Length);
        return bmp;
    }
}
