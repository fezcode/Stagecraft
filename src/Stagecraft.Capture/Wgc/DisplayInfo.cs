using System.Runtime.InteropServices;
using Stagecraft.Timeline;

namespace Stagecraft.Capture.Wgc;

/// <summary>A connected monitor in physical pixels. <see cref="Index"/> is 1-based in Windows "Display" order.</summary>
public sealed record DisplayMonitor(int Index, nint Handle, string Device, PixelRect Bounds, PixelRect WorkArea, int Dpi, bool Primary);

/// <summary>Monitor and window facts for capture (the process is per-monitor-v2 DPI aware, so these are physical px).</summary>
public static partial class DisplayInfo
{
    public static IReadOnlyList<DisplayMonitor> Monitors()
    {
        var found = new List<(nint Handle, string Device, PixelRect Bounds, PixelRect Work, int Dpi, bool Primary)>();
        MonitorEnumProc callback = (hMonitor, _, _, _) =>
        {
            var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
            if (GetMonitorInfo(hMonitor, ref info))
            {
                _ = GetDpiForMonitor(hMonitor, 0, out var dpiX, out _);
                found.Add((hMonitor, info.Device, info.Monitor.ToPixelRect(), info.Work.ToPixelRect(), (int)(dpiX == 0 ? 96 : dpiX), (info.Flags & 1) != 0));
            }
            return true;
        };
        EnumDisplayMonitors(0, 0, callback, 0);
        GC.KeepAlive(callback);

        // "Display" order: \\.\DISPLAY1, \\.\DISPLAY2, … (the number Windows shows in Settings > Display).
        return [.. found
            .OrderBy(m => DisplayNumber(m.Device))
            .Select((m, i) => new DisplayMonitor(i + 1, m.Handle, m.Device, m.Bounds, m.Work, m.Dpi, m.Primary))];
    }

    static int DisplayNumber(string device)
    {
        var digits = new string(device.Reverse().TakeWhile(char.IsAsciiDigit).Reverse().ToArray());
        return int.TryParse(digits, out var n) ? n : int.MaxValue;
    }

    public static DisplayMonitor ForWindow(nint hwnd)
    {
        var handle = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
        var monitors = Monitors();
        return monitors.FirstOrDefault(m => m.Handle == handle) ?? monitors.First(m => m.Primary);
    }

    /// <summary>The window's visible bounds (DWM extended frame, without the drop shadow): what window capture contains.</summary>
    public static PixelRect WindowBounds(nint hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out var rect, Marshal.SizeOf<NativeRect>()) == 0)
        {
            return rect.ToPixelRect();
        }
        return GetWindowRect(hwnd, out rect) ? rect.ToPixelRect() : default;
    }

    public static string WindowTitle(nint hwnd)
    {
        var buffer = new char[512];
        var length = GetWindowTextW(hwnd, buffer, buffer.Length);
        return new string(buffer, 0, Math.Max(0, length));
    }

    public static bool IsWindow(nint hwnd) => IsWindowNative(hwnd);

    public static bool IsMinimized(nint hwnd) => IsIconic(hwnd);

    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect
    {
        public int Left, Top, Right, Bottom;
        public readonly PixelRect ToPixelRect() => new(Left, Top, Right - Left, Bottom - Top);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MonitorInfoEx
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
    }

    delegate bool MonitorEnumProc(nint hMonitor, nint hdc, nint rect, nint data);

    [DllImport("user32.dll")]
    static extern bool EnumDisplayMonitors(nint hdc, nint clip, MonitorEnumProc callback, nint data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")]
    static extern bool GetMonitorInfo(nint hMonitor, ref MonitorInfoEx info);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(nint hMonitor, int type, out uint dpiX, out uint dpiY);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint hwnd, uint flags);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(nint hwnd, int attribute, out NativeRect value, int size);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint hwnd, out NativeRect rect);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetWindowTextW(nint hwnd, [Out] char[] text, int max);

    [LibraryImport("user32.dll", EntryPoint = "IsWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowNative(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint hwnd);
}
