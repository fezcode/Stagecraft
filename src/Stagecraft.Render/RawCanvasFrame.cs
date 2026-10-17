namespace Stagecraft.Render;

/// <summary>A tightly-packed BGRA8 frame of dimensions <see cref="Width"/> × <see cref="Height"/>.</summary>
public sealed record RawCanvasFrame(int Width, int Height, byte[] BgraPixels)
{
    public RawCanvasFrame CopyPixels()
    {
        var copy = new byte[BgraPixels.Length];
        Buffer.BlockCopy(BgraPixels, 0, copy, 0, BgraPixels.Length);
        return new RawCanvasFrame(Width, Height, copy);
    }

    public static RawCanvasFrame CreateSolid(int width, int height, byte b, byte g, byte r, byte a = 255)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        var bytes = new byte[width * height * 4];
        for (var i = 0; i < bytes.Length; i += 4)
        {
            bytes[i] = b;
            bytes[i + 1] = g;
            bytes[i + 2] = r;
            bytes[i + 3] = a;
        }
        return new RawCanvasFrame(width, height, bytes);
    }

    public (byte B, byte G, byte R, byte A) GetPixel(int x, int y)
    {
        var idx = (y * Width + x) * 4;
        return (BgraPixels[idx], BgraPixels[idx + 1], BgraPixels[idx + 2], BgraPixels[idx + 3]);
    }
}
