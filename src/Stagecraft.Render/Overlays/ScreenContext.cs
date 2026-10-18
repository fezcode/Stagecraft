using SkiaSharp;
using Stagecraft.Render.Themes;

namespace Stagecraft.Render.Overlays;

/// <summary>
/// Everything screen-space overlays share for one frame, including the layout lanes: each bottom (or top) overlay
/// takes its height from the lane, so keycast, captions and the progress bar stack instead of colliding (spec 03 §3 layer 6).
/// </summary>
public sealed class ScreenContext
{
    public required SKCanvas Canvas { get; init; }

    /// <summary>The surface behind <see cref="Canvas"/>, read by frosted-glass panels.</summary>
    public SKSurface? Surface { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required RenderTheme Theme { get; init; }
    public required RenderPreset Preset { get; init; }

    /// <summary>Footage px → canvas px with the current camera.</summary>
    public required Func<double, double, SKPoint> FootageToCanvas { get; init; }

    /// <summary>The cursor hotspot on the canvas, when visible.</summary>
    public SKPoint? Cursor { get; init; }

    /// <summary>The window frame on the canvas.</summary>
    public SKRect Frame { get; init; }

    /// <summary>Scale of overlay sizes: 1 at 1080 p.</summary>
    public float Unit => Math.Min(Width / 1920f, Height / 1080f);

    /// <summary>Space used from the bottom edge (margins, letterbox, earlier overlays).</summary>
    public float BottomInset { get; set; }

    /// <summary>Space used from the top edge.</summary>
    public float TopInset { get; set; }

    /// <summary>Rects already occupied this frame (callouts avoid them).</summary>
    public List<SKRect> Occupied { get; } = [];
}
