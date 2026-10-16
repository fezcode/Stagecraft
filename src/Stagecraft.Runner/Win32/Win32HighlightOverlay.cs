using System.Runtime.InteropServices;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Win32;

/// <summary>
/// Topmost, click-through Win32 border overlay window for <c>stagecraft dry-run --highlight</c> (spec 02 §2).
/// Never captured because no capture runs during <c>dry-run</c>.
/// </summary>
public sealed partial class Win32HighlightOverlay(ITakeClock? clock = null) : IHighlightOverlay
{
    const uint WsPopup = 0x80000000;
    const uint WsVisible = 0x10000000;
    const uint WsExLayered = 0x00080000;
    const uint WsExTransparent = 0x00000020;
    const uint WsExTopmost = 0x00000008;
    const uint WsExToolWindow = 0x00000080;
    const uint WsExNoActivate = 0x08000000;
    const uint LwaColorKey = 0x00000001;
    const uint LwaAlpha = 0x00000002;
    const int RgnDiff = 4;

    readonly ITakeClock timer = clock ?? new QpcTakeClock();

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowEx(
        uint dwExStyle,
        string lpClassName,
        string lpWindowName,
        uint dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        nint hWndParent,
        nint hMenu,
        nint hInstance,
        nint lpParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetLayeredWindowAttributes(nint hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [LibraryImport("user32.dll")]
    private static partial int SetWindowRgn(nint hWnd, nint hRgn, [MarshalAs(UnmanagedType.Bool)] bool bRedraw);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateRectRgn(int x1, int y1, int x2, int y2);

    [LibraryImport("gdi32.dll")]
    private static partial int CombineRgn(nint hrgnDst, nint hrgnSrc1, nint hrgnSrc2, int iMode);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint ho);

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint hWnd, nint hDC);

    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [LibraryImport("user32.dll")]
    private static partial int FillRect(nint hDC, ref NativeRect lprc, nint hbr);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateSolidBrush(uint color);

    public async Task HighlightAsync(PixelRect screenRect, string label, double durationSeconds = 0.25, CancellationToken ct = default)
    {
        const int BorderPx = 3;
        var w = Math.Max(8, screenRect.Width + BorderPx * 2);
        var h = Math.Max(8, screenRect.Height + BorderPx * 2);
        var x = screenRect.X - BorderPx;
        var y = screenRect.Y - BorderPx;

        // Use the built-in Win32 "STATIC" class with a hollow frame region so only the 3px border is visible
        var hwnd = CreateWindowEx(
            WsExTopmost | WsExLayered | WsExTransparent | WsExToolWindow | WsExNoActivate,
            "STATIC",
            label,
            WsPopup | WsVisible,
            x,
            y,
            w,
            h,
            nint.Zero,
            nint.Zero,
            nint.Zero,
            nint.Zero);

        if (hwnd == nint.Zero)
        {
            await timer.DelayAsync(durationSeconds, ct).ConfigureAwait(false);
            return;
        }

        try
        {
            _ = SetLayeredWindowAttributes(hwnd, 0, 235, LwaAlpha | LwaColorKey);
            var outerRgn = CreateRectRgn(0, 0, w, h);
            var innerRgn = CreateRectRgn(BorderPx, BorderPx, w - BorderPx, h - BorderPx);
            _ = CombineRgn(outerRgn, outerRgn, innerRgn, RgnDiff);
            _ = DeleteObject(innerRgn);
            if (SetWindowRgn(hwnd, outerRgn, true) == 0)
            {
                _ = DeleteObject(outerRgn);
            }

            var dc = GetDC(hwnd);
            if (dc != nint.Zero)
            {
                // Electric violet/cyan highlight (#7C5CFF -> COLORREF 0x00FF5C7C)
                var brush = CreateSolidBrush(0x00FF5C7C);
                try
                {
                    var r = new NativeRect { Left = 0, Top = 0, Right = w, Bottom = h };
                    _ = FillRect(dc, ref r, brush);
                }
                finally
                {
                    _ = DeleteObject(brush);
                    _ = ReleaseDC(hwnd, dc);
                }
            }

            await timer.DelayAsync(durationSeconds, ct).ConfigureAwait(false);
        }
        finally
        {
            _ = DestroyWindow(hwnd);
        }
    }
}
