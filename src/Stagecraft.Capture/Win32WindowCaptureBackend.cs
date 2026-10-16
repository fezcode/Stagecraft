using System.Diagnostics;
using System.Runtime.InteropServices;
using Stagecraft.Timeline;

namespace Stagecraft.Capture;

/// <summary>
/// Captures strictly the declared window (via <c>PrintWindow(..., PW_RENDERFULLCONTENT)</c> with DWM extended-frame
/// bounds) or declared monitor/region with the OS cursor excluded (spec 00 §6.1, spec 02 §5.6).
/// </summary>
public sealed partial class Win32WindowCaptureBackend : IFrameCaptureBackend
{
    const uint PW_RENDERFULLCONTENT = 0x00000002;
    const uint SRCCOPY = 0x00CC0020;
    const uint BI_RGB = 0;
    const uint DIB_RGB_COLORS = 0;
    const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

    readonly nint targetHwnd;
    readonly PixelRect? fixedMonitorBounds;
    readonly PixelRect? regionCrop;

    public Win32WindowCaptureBackend(nint hwnd)
    {
        targetHwnd = hwnd;
        CaptureBounds = QueryWindowBounds(hwnd);
    }

    public Win32WindowCaptureBackend(PixelRect monitorBounds, PixelRect? cropRect = null)
    {
        fixedMonitorBounds = monitorBounds;
        regionCrop = cropRect;
        CaptureBounds = cropRect is { } crop
            ? new PixelRect(monitorBounds.X + crop.X, monitorBounds.Y + crop.Y, crop.Width, crop.Height)
            : monitorBounds;
    }

    public PixelRect CaptureBounds { get; private set; }

    public RawBgraFrame? TryCaptureFrame()
    {
        if (targetHwnd != 0)
        {
            return CaptureWindow(targetHwnd);
        }

        if (fixedMonitorBounds is { } mon)
        {
            return CaptureMonitorRect(mon, regionCrop);
        }

        return null;
    }

    RawBgraFrame? CaptureWindow(nint hwnd)
    {
        if (!IsWindow(hwnd))
        {
            return null;
        }

        var bounds = QueryWindowBounds(hwnd);
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return null;
        }
        CaptureBounds = bounds;

        GetWindowRect(hwnd, out var outerRect);
        var fullW = Math.Max(bounds.Width, outerRect.Right - outerRect.Left);
        var fullH = Math.Max(bounds.Height, outerRect.Bottom - outerRect.Top);

        var hdcScreen = GetDC(0);
        if (hdcScreen == 0)
        {
            return null;
        }

        try
        {
            var hdcMem = CreateCompatibleDC(hdcScreen);
            if (hdcMem == 0) return null;
            try
            {
                var hBitmap = CreateCompatibleBitmap(hdcScreen, fullW, fullH);
                if (hBitmap == 0) return null;
                try
                {
                    var hOld = SelectObject(hdcMem, hBitmap);
                    try
                    {
                        var ok = PrintWindow(hwnd, hdcMem, PW_RENDERFULLCONTENT);
                        if (!ok)
                        {
                            var hdcWin = GetWindowDC(hwnd);
                            if (hdcWin != 0)
                            {
                                try
                                {
                                    BitBlt(hdcMem, 0, 0, fullW, fullH, hdcWin, 0, 0, SRCCOPY);
                                }
                                finally
                                {
                                    _ = ReleaseDC(hwnd, hdcWin);
                                }
                            }
                        }
                    }
                    finally
                    {
                        SelectObject(hdcMem, hOld);
                    }

                    var qpc = Stopwatch.GetTimestamp();
                    var raw = ExtractDIBits(hdcMem, hBitmap, fullW, fullH, qpc);
                    if (raw is null) return null;

                    // Crop out DWM invisible shadow borders so the frame matches DWM extended frame bounds
                    var marginLeft = Math.Max(0, bounds.X - outerRect.Left);
                    var marginTop = Math.Max(0, bounds.Y - outerRect.Top);
                    if (marginLeft > 0 || marginTop > 0 || raw.Width != bounds.Width || raw.Height != bounds.Height)
                    {
                        return raw.Crop(new PixelRect(marginLeft, marginTop, bounds.Width, bounds.Height));
                    }
                    return raw;
                }
                finally
                {
                    DeleteObject(hBitmap);
                }
            }
            finally
            {
                DeleteDC(hdcMem);
            }
        }
        finally
        {
            _ = ReleaseDC(0, hdcScreen);
        }
    }

    RawBgraFrame? CaptureMonitorRect(PixelRect monitorBounds, PixelRect? crop)
    {
        var srcX = monitorBounds.X + (crop?.X ?? 0);
        var srcY = monitorBounds.Y + (crop?.Y ?? 0);
        var w = crop?.Width ?? monitorBounds.Width;
        var h = crop?.Height ?? monitorBounds.Height;
        if (w <= 0 || h <= 0) return null;

        var hdcScreen = GetDC(0);
        if (hdcScreen == 0) return null;
        try
        {
            var hdcMem = CreateCompatibleDC(hdcScreen);
            if (hdcMem == 0) return null;
            try
            {
                var hBitmap = CreateCompatibleBitmap(hdcScreen, w, h);
                if (hBitmap == 0) return null;
                try
                {
                    var hOld = SelectObject(hdcMem, hBitmap);
                    try
                    {
                        // SRCCOPY without CAPTUREBLT captures desktop pixels without the hardware cursor
                        BitBlt(hdcMem, 0, 0, w, h, hdcScreen, srcX, srcY, SRCCOPY);
                    }
                    finally
                    {
                        SelectObject(hdcMem, hOld);
                    }

                    var qpc = Stopwatch.GetTimestamp();
                    return ExtractDIBits(hdcMem, hBitmap, w, h, qpc);
                }
                finally
                {
                    DeleteObject(hBitmap);
                }
            }
            finally
            {
                DeleteDC(hdcMem);
            }
        }
        finally
        {
            _ = ReleaseDC(0, hdcScreen);
        }
    }

    static RawBgraFrame? ExtractDIBits(nint hdc, nint hBitmap, int width, int height, long qpc)
    {
        var bmi = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = width,
            biHeight = -height, // top-down DIB
            biPlanes = 1,
            biBitCount = 32,
            biCompression = BI_RGB,
        };

        var pixels = new byte[width * height * 4];
        var lines = GetDIBits(hdc, hBitmap, 0, (uint)height, pixels, ref bmi, DIB_RGB_COLORS);
        if (lines == 0) return null;

        // Ensure opaque alpha channel on GDI bitmaps
        for (var i = 3; i < pixels.Length; i += 4)
        {
            pixels[i] = 255;
        }
        return new RawBgraFrame(qpc, width, height, pixels);
    }

    static PixelRect QueryWindowBounds(nint hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out var ext, Marshal.SizeOf<RECT>()) == 0)
        {
            return new PixelRect(ext.Left, ext.Top, Math.Max(1, ext.Right - ext.Left), Math.Max(1, ext.Bottom - ext.Top));
        }
        if (GetWindowRect(hwnd, out var wr))
        {
            return new PixelRect(wr.Left, wr.Top, Math.Max(1, wr.Right - wr.Left), Math.Max(1, wr.Bottom - wr.Top));
        }
        return new PixelRect(0, 0, 1600, 960);
    }

    public void Dispose()
    {
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint hWnd, out RECT lpRect);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(nint hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindowDC(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint hWnd, nint hDC);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PrintWindow(nint hwnd, nint hdcBlt, uint nFlags);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleBitmap(nint hdc, int cx, int cy);

    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint hdc, nint h);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint ho);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BitBlt(nint hdc, int x, int y, int cx, int cy, nint hdcSrc, int x1, int y1, uint rop);

    [LibraryImport("gdi32.dll")]
    private static partial int GetDIBits(nint hdc, nint hbm, uint start, uint cLines, [Out] byte[] lpvBits, ref BITMAPINFOHEADER lpbmi, uint usage);
}
