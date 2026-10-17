using SkiaSharp;

namespace Stagecraft.Render.Effects;

/// <summary>Deterministic monochrome noise tiles for the studio background and film grain.</summary>
public static class Noise
{
    const int Tile = 256;
    static readonly Lazy<SKImage[]> Tiles = new(() => Enumerable.Range(0, 8).Select(Make).ToArray());

    static SKImage Make(int seed)
    {
        var info = new SKImageInfo(Tile, Tile, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var bmp = new SKBitmap(info);
        var rng = new Random(1234 + seed * 7919);
        var span = bmp.GetPixelSpan();
        var px = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(span);
        for (var i = 0; i < px.Length; i++)
        {
            var v = (uint)rng.Next(256);
            px[i] = 0xFF000000u | (v << 16) | (v << 8) | v;
        }
        return SKImage.FromBitmap(bmp);
    }

    /// <summary>Overlays noise at <paramref name="amount"/> (0–1) using soft-light blending; <paramref name="seed"/> picks the tile.</summary>
    public static void Apply(SKCanvas canvas, int width, int height, double amount, int seed)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        var tile = Tiles.Value[Math.Abs(seed) % Tiles.Value.Length];
        using var shader = tile.ToShader(SKShaderTileMode.Repeat, SKShaderTileMode.Repeat,
            SKMatrix.CreateTranslation(seed * 37 % Tile, seed * 91 % Tile));
        using var paint = new SKPaint { Shader = shader, BlendMode = SKBlendMode.Overlay, Color = SKColors.White.WithAlpha((byte)Math.Clamp(amount * 255 * 2.2, 0, 255)) };
        canvas.DrawRect(0, 0, width, height, paint);
    }
}
