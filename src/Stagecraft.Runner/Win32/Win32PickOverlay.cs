using Stagecraft.Runner.Picker;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Win32;

/// <summary>
/// The picker's crosshair (two cyan arms through the cursor) and a violet frame around the hovered element
/// (spec 02 §9). Transparent and click-through, so picking still hits the app below. Every call is posted to the
/// shared <see cref="OverlayThread"/>.
/// </summary>
sealed class Win32PickOverlay(OverlayThread thread) : IPickOverlay
{
    const int Arm = 20;
    const int Thickness = 2;
    const int FrameBorder = 2;

    nint horizontal;
    nint vertical;
    nint frame;
    bool disposed;

    public void Show(PixelPoint cursor, PixelRect? element) => thread.Post(() =>
    {
        if (disposed) return;
        var cross = OverlayWindows.SolidClass(OverlayWindows.Cyan);
        var h = new PixelRect(cursor.X - Arm, cursor.Y - Thickness / 2, Arm * 2 + 1, Thickness);
        var v = new PixelRect(cursor.X - Thickness / 2, cursor.Y - Arm, Thickness, Arm * 2 + 1);
        if (horizontal == 0) horizontal = OverlayWindows.CreateBar(cross, h); else OverlayWindows.Place(horizontal, h);
        if (vertical == 0) vertical = OverlayWindows.CreateBar(cross, v); else OverlayWindows.Place(vertical, v);

        if (element is { } r)
        {
            if (frame == 0) frame = OverlayWindows.CreateFrame(OverlayWindows.SolidClass(OverlayWindows.Violet), r, FrameBorder);
            else OverlayWindows.MoveFrame(frame, r, FrameBorder);
        }
        else if (frame != 0)
        {
            OverlayWindows.Hide(frame);
        }
    });

    public void Hide() => thread.Post(() =>
    {
        foreach (var hwnd in new[] { horizontal, vertical, frame })
        {
            if (hwnd != 0) OverlayWindows.Hide(hwnd);
        }
    });

    public void Dispose() => thread.Post(() =>
    {
        disposed = true;
        OverlayWindows.Destroy(horizontal);
        OverlayWindows.Destroy(vertical);
        OverlayWindows.Destroy(frame);
        horizontal = vertical = frame = 0;
    });
}
