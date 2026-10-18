using System.Runtime.InteropServices;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Win32;

/// <summary>
/// Thin Win32 helpers for overlay windows: topmost, layered, click-through, never activated, absent from the
/// taskbar. Each window class paints itself with a solid background brush (<c>DefWindowProc</c> erases with it),
/// and frames are a window region with the inside cut out. Call these only on the <see cref="OverlayThread"/>.
/// </summary>
static partial class OverlayWindows
{
    const uint WsPopup = 0x80000000;
    const uint WsExLayered = 0x00080000;
    const uint WsExTransparent = 0x00000020;
    const uint WsExTopmost = 0x00000008;
    const uint WsExToolWindow = 0x00000080;
    const uint WsExNoActivate = 0x08000000;
    const uint LwaAlpha = 0x00000002;
    const int RgnDiff = 4;
    const int SwHide = 0;
    const int SwShowNoActivate = 4;
    const uint SwpNoActivate = 0x0010;
    const uint SwpShowWindow = 0x0040;
    static readonly nint HwndTopmost = -1;

    public const uint Violet = 0x00FF5C7C; // #7C5CFF as COLORREF
    public const uint Cyan = 0x00E5D400;   // #00D4E5

    static readonly Dictionary<uint, string> Classes = [];

    /// <summary>Registers (once) a window class whose background is <paramref name="colorRef"/>.</summary>
    public static string SolidClass(uint colorRef)
    {
        lock (Classes) return SolidClassLocked(colorRef);
    }

    static string SolidClassLocked(uint colorRef)
    {
        if (Classes.TryGetValue(colorRef, out var existing)) return existing;
        var name = $"StagecraftOverlay{colorRef:X6}";
        var wc = new WndClassEx
        {
            Size = (uint)Marshal.SizeOf<WndClassEx>(),
            WndProc = NativeLibrary.GetExport(NativeLibrary.Load("user32.dll"), "DefWindowProcW"),
            Instance = GetModuleHandle(null),
            Background = CreateSolidBrush(colorRef),
            ClassName = Marshal.StringToHGlobalUni(name), // lives as long as the class (the process)
        };
        _ = RegisterClassEx(in wc);
        Classes[colorRef] = name;
        return name;
    }

    /// <summary>A hollow rectangle of <paramref name="border"/> px drawn around <paramref name="inner"/>.</summary>
    public static nint CreateFrame(string className, PixelRect inner, int border)
    {
        var hwnd = Create(className);
        if (hwnd != 0) MoveFrame(hwnd, inner, border);
        return hwnd;
    }

    public static void MoveFrame(nint hwnd, PixelRect inner, int border)
    {
        var w = Math.Max(2 * border + 2, inner.Width + border * 2);
        var h = Math.Max(2 * border + 2, inner.Height + border * 2);
        var outer = CreateRectRgn(0, 0, w, h);
        var hole = CreateRectRgn(border, border, w - border, h - border);
        _ = CombineRgn(outer, outer, hole, RgnDiff);
        _ = DeleteObject(hole);
        if (SetWindowRgn(hwnd, outer, true) == 0) _ = DeleteObject(outer); // on success the window owns the region
        Place(hwnd, new PixelRect(inner.X - border, inner.Y - border, w, h));
    }

    /// <summary>A solid bar (crosshair arm).</summary>
    public static nint CreateBar(string className, PixelRect rect)
    {
        var hwnd = Create(className);
        if (hwnd != 0) Place(hwnd, rect);
        return hwnd;
    }

    public static void Place(nint hwnd, PixelRect rect) =>
        _ = SetWindowPos(hwnd, HwndTopmost, rect.X, rect.Y, Math.Max(1, rect.Width), Math.Max(1, rect.Height), SwpNoActivate | SwpShowWindow);

    public static void Hide(nint hwnd) => _ = ShowWindow(hwnd, SwHide);

    public static void Show(nint hwnd) => _ = ShowWindow(hwnd, SwShowNoActivate);

    public static void Destroy(nint hwnd)
    {
        if (hwnd != 0) _ = DestroyWindow(hwnd);
    }

    static nint Create(string className)
    {
        var hwnd = CreateWindowEx(
            WsExTopmost | WsExLayered | WsExTransparent | WsExToolWindow | WsExNoActivate,
            className, "", WsPopup, 0, 0, 1, 1, 0, 0, GetModuleHandle(null), 0);
        if (hwnd != 0) _ = SetLayeredWindowAttributes(hwnd, 0, 235, LwaAlpha);
        return hwnd;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WndClassEx
    {
        public uint Size;
        public uint Style;
        public nint WndProc;
        public int ClsExtra;
        public int WndExtra;
        public nint Instance;
        public nint Icon;
        public nint Cursor;
        public nint Background;
        public nint MenuName;
        public nint ClassName;
        public nint IconSmall;
    }

    [LibraryImport("user32.dll", EntryPoint = "RegisterClassExW")]
    private static partial ushort RegisterClassEx(in WndClassEx wc);

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandle(string? name);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowEx(uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint hwnd, int cmd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetLayeredWindowAttributes(nint hwnd, uint key, byte alpha, uint flags);

    [LibraryImport("user32.dll")]
    private static partial int SetWindowRgn(nint hwnd, nint rgn, [MarshalAs(UnmanagedType.Bool)] bool redraw);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateRectRgn(int x1, int y1, int x2, int y2);

    [LibraryImport("gdi32.dll")]
    private static partial int CombineRgn(nint dst, nint src1, nint src2, int mode);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint obj);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateSolidBrush(uint color);
}
