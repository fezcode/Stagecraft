using Stagecraft.Timeline;

namespace Stagecraft.Capture;

/// <summary>Tightly-packed 32-bit BGRA8 frame stamped with a QPC timestamp.</summary>
public sealed record RawBgraFrame(long QpcTimestamp, int Width, int Height, byte[] Pixels)
{
    /// <summary>
    /// Scales and centers this frame into <paramref name="targetWidth"/> x <paramref name="targetHeight"/>
    /// when a window resizes mid-take (spec 02 §5.6). Returns <c>this</c> if dimensions already match.
    /// </summary>
    public RawBgraFrame LetterboxTo(int targetWidth, int targetHeight)
    {
        ArgumentNullException.ThrowIfNull(Pixels);
        if (Width == targetWidth && Height == targetHeight)
        {
            return this;
        }

        var dst = new byte[targetWidth * targetHeight * 4];
        for (var i = 3; i < dst.Length; i += 4)
        {
            dst[i] = 255; // opaque black bars
        }

        if (Width <= 0 || Height <= 0 || targetWidth <= 0 || targetHeight <= 0)
        {
            return new RawBgraFrame(QpcTimestamp, targetWidth, targetHeight, dst);
        }

        var scale = Math.Min((double)targetWidth / Width, (double)targetHeight / Height);
        var scaledW = Math.Max(1, (int)Math.Round(Width * scale));
        var scaledH = Math.Max(1, (int)Math.Round(Height * scale));
        var offsetX = (targetWidth - scaledW) / 2;
        var offsetY = (targetHeight - scaledH) / 2;

        for (var dy = 0; dy < scaledH; dy++)
        {
            var sy = Math.Clamp((int)(dy / scale), 0, Height - 1);
            var dstRow = (offsetY + dy) * targetWidth;
            var srcRow = sy * Width;
            for (var dx = 0; dx < scaledW; dx++)
            {
                var sx = Math.Clamp((int)(dx / scale), 0, Width - 1);
                var srcIdx = (srcRow + sx) * 4;
                var dstIdx = (dstRow + offsetX + dx) * 4;
                if (srcIdx + 3 < Pixels.Length && dstIdx + 3 < dst.Length)
                {
                    dst[dstIdx] = Pixels[srcIdx];
                    dst[dstIdx + 1] = Pixels[srcIdx + 1];
                    dst[dstIdx + 2] = Pixels[srcIdx + 2];
                    dst[dstIdx + 3] = Pixels[srcIdx + 3];
                }
            }
        }

        return new RawBgraFrame(QpcTimestamp, targetWidth, targetHeight, dst);
    }

    /// <summary>Extracts a sub-rectangle for <c>capture region</c>.</summary>
    public RawBgraFrame Crop(PixelRect rect) => Crop(rect, length => new byte[length]);

    /// <summary>Extracts a sub-rectangle into a buffer from <paramref name="allocate"/> (e.g. a frame pool).</summary>
    public RawBgraFrame Crop(PixelRect rect, Func<int, byte[]> allocate)
    {
        ArgumentNullException.ThrowIfNull(allocate);
        ArgumentNullException.ThrowIfNull(Pixels);
        var x0 = Math.Clamp(rect.X, 0, Width);
        var y0 = Math.Clamp(rect.Y, 0, Height);
        var w = Math.Clamp(rect.Width, 1, Math.Max(1, Width - x0));
        var h = Math.Clamp(rect.Height, 1, Math.Max(1, Height - y0));

        if (x0 == 0 && y0 == 0 && w == Width && h == Height)
        {
            return this;
        }

        var dst = allocate(w * h * 4);
        var rowBytes = w * 4;
        for (var row = 0; row < h; row++)
        {
            var srcOffset = ((y0 + row) * Width + x0) * 4;
            var dstOffset = row * rowBytes;
            if (srcOffset + rowBytes <= Pixels.Length)
            {
                Buffer.BlockCopy(Pixels, srcOffset, dst, dstOffset, rowBytes);
            }
        }

        return new RawBgraFrame(QpcTimestamp, w, h, dst);
    }
}
