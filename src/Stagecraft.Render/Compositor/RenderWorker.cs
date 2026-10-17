using SkiaSharp;

namespace Stagecraft.Render.Compositor;

/// <summary>
/// Per-thread scratch surfaces, allocated once and reused for every frame the worker renders: the two halves of a
/// transition and the footage-sized surface where redactions are applied.
/// </summary>
public sealed class RenderWorker(int canvasWidth, int canvasHeight, int footageWidth, int footageHeight) : IDisposable
{
    SKSurface? a;
    SKSurface? b;
    SKSurface? footage;

    public SKImageInfo CanvasInfo { get; } = new(canvasWidth, canvasHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
    public SKImageInfo FootageInfo { get; } = new(footageWidth, footageHeight, SKColorType.Bgra8888, SKAlphaType.Premul);

    public SKSurface TransitionA => a ??= Create(CanvasInfo);
    public SKSurface TransitionB => b ??= Create(CanvasInfo);
    public SKSurface Footage => footage ??= Create(FootageInfo);

    static SKSurface Create(SKImageInfo info) =>
        SKSurface.Create(info) ?? throw new RenderException(RenderErrorKind.Settings, $"Could not allocate a {info.Width}x{info.Height} surface");

    public void Dispose()
    {
        a?.Dispose();
        b?.Dispose();
        footage?.Dispose();
    }
}
