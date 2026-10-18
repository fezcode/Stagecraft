using System.Diagnostics;
using System.Runtime.InteropServices;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Win32;

public readonly record struct PixelMargins(int Left, int Top, int Right, int Bottom);

public enum WindowShowCommand
{
    Minimize = 6,
    Maximize = 3,
    Restore = 9,
}

public sealed record TopLevelWindowRecord(
    nint Hwnd,
    string Title,
    string ClassName,
    string ProcessName,
    string? ExePath,
    string? FileVersion,
    int Pid,
    PixelRect ExtendedBounds,
    int Dpi,
    bool Minimized = false,
    bool Maximized = false);

public sealed record MonitorDescriptor(
    int Index,
    string Device,
    bool IsPrimary,
    PixelRect Bounds,
    PixelRect WorkArea,
    int Dpi);

/// <summary>Seam over Win32 window, monitor, DWM, and process APIs (spec 02 §5.1, §5.3).</summary>
public interface IWindowInterop
{
    IReadOnlyList<TopLevelWindowRecord> EnumTopLevelWindows();

    IReadOnlyList<MonitorDescriptor> GetMonitors();

    int StartProcess(string exePath, string? arguments, string? workingDirectory, IReadOnlyDictionary<string, string> env);

    IReadOnlySet<int> GetProcessTreePids(int rootPid);

    bool IsCurrentProcessElevated();

    bool IsProcessElevated(int pid);

    PixelRect GetWindowRect(nint hwnd);

    PixelRect GetExtendedFrameBounds(nint hwnd);

    int GetWindowDpi(nint hwnd);

    bool IsMinimized(nint hwnd);

    bool IsMaximized(nint hwnd);

    void ShowWindow(nint hwnd, WindowShowCommand command);

    void SetWindowPos(nint hwnd, PixelRect outerWindowRect);

    nint GetForegroundWindow();

    bool TryForceForeground(nint hwnd);

    void PostCloseMessage(nint hwnd);

    bool WaitForProcessExit(int pid, int timeoutMs);

    void KillProcessTree(int pid);

    /// <summary>The top-level window a press at the point would reach, and its process (0, 0 when unknown).</summary>
    (nint RootHwnd, int Pid) RootWindowAtPoint(PixelPoint screenPoint) => (0, 0);

    string? ProcessNameOf(int pid) => null;
}

public sealed partial class Win32WindowInterop : IWindowInterop
{
    const int DwmwaExtendedFrameBounds = 9;
    const uint SwpNoZOrder = 0x0004;
    const uint SwpNoActivate = 0x0010;
    const uint WmClose = 0x0010;
    const uint ProcessQueryLimitedInformation = 0x1000;
    const uint TokenQuery = 0x0008;
    const int TokenElevationClass = 20;
    const uint Th32csSnapProcess = 0x00000002;
    const uint AsfwAny = 0xFFFFFFFF;

    readonly ProcessMetadataCache processes = ProcessMetadataCache.CreateSystem();

    delegate bool EnumWindowsProc(nint hwnd, nint lParam);
    delegate bool MonitorEnumProc(nint hMonitor, nint hdcMonitor, ref NativeRect lprcMonitor, nint dwData);

    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly PixelRect ToPixelRect() => new(Left, Top, Math.Max(0, Right - Left), Math.Max(0, Bottom - Top));
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MonitorInfoExW
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ProcessEntry32W
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public nint DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int PriClassBase;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string ExeFile;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsZoomed(nint hWnd);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetWindowText(nint hWnd, [Out] char[] lpString, int nMaxCount);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetClassName(nint hWnd, [Out] char[] lpClassName, int nMaxCount);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint hWnd, out NativeRect lpRect);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(nint hwnd, int dwAttribute, out NativeRect pvAttribute, int cbAttribute);

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint hWnd, int nCmdShow);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BringWindowToTop(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint dwProcessId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool fAttach);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(nint hWnd, uint msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayMonitors(nint hdc, nint lprcClip, MonitorEnumProc lpfnEnum, nint dwData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool GetMonitorInfoW(nint hMonitor, ref MonitorInfoExW lpmi);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(nint processHandle, uint desiredAccess, out nint tokenHandle);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetTokenInformation(nint tokenHandle, int tokenInformationClass, out int tokenInformation, int tokenInformationLength, out int returnLength);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint hObject);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool Process32FirstW(nint hSnapshot, ref ProcessEntry32W lppe);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool Process32NextW(nint hSnapshot, ref ProcessEntry32W lppe);

    public IReadOnlyList<TopLevelWindowRecord> EnumTopLevelWindows()
    {
        var results = new List<TopLevelWindowRecord>();
        var titleBuf = new char[512];
        var classBuf = new char[256];

        _ = EnumWindows((hwnd, lParam) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            var tLen = GetWindowText(hwnd, titleBuf, titleBuf.Length);
            var cLen = GetClassName(hwnd, classBuf, classBuf.Length);
            var title = tLen > 0 ? new string(titleBuf, 0, tLen) : "";
            var cls = cLen > 0 ? new string(classBuf, 0, cLen) : "";
            _ = GetWindowThreadProcessId(hwnd, out var pidU);
            var pid = (int)pidU;
            var meta = processes.Get(pid);

            var ext = GetExtendedFrameBounds(hwnd);
            var dpi = GetWindowDpi(hwnd);
            results.Add(new TopLevelWindowRecord(
                hwnd,
                title,
                cls,
                meta.ProcessName,
                meta.ExePath,
                meta.FileVersion,
                pid,
                ext,
                dpi,
                IsIconic(hwnd),
                IsZoomed(hwnd)));
            return true;
        }, nint.Zero);

        processes.Prune(results.Select(r => r.Pid));
        return results;
    }

    public IReadOnlyList<MonitorDescriptor> GetMonitors()
    {
        var list = new List<MonitorDescriptor>();
        var idx = 0;
        _ = EnumDisplayMonitors(nint.Zero, nint.Zero, (nint hMon, nint hdc, ref NativeRect lprc, nint dwData) =>
        {
            var info = new MonitorInfoExW { Size = Marshal.SizeOf<MonitorInfoExW>(), DeviceName = "" };
            if (GetMonitorInfoW(hMon, ref info))
            {
                idx++;
                list.Add(new MonitorDescriptor(
                    idx,
                    info.DeviceName,
                    (info.Flags & 1) != 0,
                    info.Monitor.ToPixelRect(),
                    info.Work.ToPixelRect(),
                    GetDpiForMonitor(hMon, MdtEffectiveDpi, out var dpiX, out _) == 0 && dpiX > 0 ? (int)dpiX : 96));
            }
            return true;
        }, nint.Zero);
        return list;
    }

    const int MdtEffectiveDpi = 0;

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(nint hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    public int StartProcess(string exePath, string? arguments, string? workingDirectory, IReadOnlyDictionary<string, string> env)
    {
        ArgumentNullException.ThrowIfNull(exePath);
        ArgumentNullException.ThrowIfNull(env);
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = arguments ?? "",
            WorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory) ? Environment.CurrentDirectory : workingDirectory,
            UseShellExecute = false,
        };
        foreach (var (k, v) in env)
        {
            psi.Environment[k] = v;
        }
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start process '{exePath}'.");
        return proc.Id;
    }

    public IReadOnlySet<int> GetProcessTreePids(int rootPid)
    {
        var tree = new HashSet<int> { rootPid };
        var snap = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);
        if (snap == nint.Zero || snap == -1) return tree;
        try
        {
            var parentMap = new List<(int Pid, int ParentPid)>();
            var entry = new ProcessEntry32W { Size = (uint)Marshal.SizeOf<ProcessEntry32W>(), ExeFile = "" };
            if (Process32FirstW(snap, ref entry))
            {
                do
                {
                    parentMap.Add(((int)entry.ProcessId, (int)entry.ParentProcessId));
                } while (Process32NextW(snap, ref entry));
            }

            var added = true;
            while (added)
            {
                added = false;
                foreach (var (pid, parent) in parentMap)
                {
                    if (tree.Contains(parent) && tree.Add(pid))
                    {
                        added = true;
                    }
                }
            }
        }
        finally
        {
            _ = CloseHandle(snap);
        }
        return tree;
    }

    public bool IsCurrentProcessElevated() => Environment.IsPrivilegedProcess;

    public bool IsProcessElevated(int pid)
    {
        var hProc = OpenProcess(ProcessQueryLimitedInformation, false, (uint)pid);
        if (hProc == nint.Zero) return true; // If access is denied even for limited info, assume elevated
        try
        {
            if (!OpenProcessToken(hProc, TokenQuery, out var hToken)) return false;
            try
            {
                return GetTokenInformation(hToken, TokenElevationClass, out var elevated, sizeof(int), out _) && elevated != 0;
            }
            finally
            {
                _ = CloseHandle(hToken);
            }
        }
        finally
        {
            _ = CloseHandle(hProc);
        }
    }

    public PixelRect GetWindowRect(nint hwnd) =>
        GetWindowRect(hwnd, out var r) ? r.ToPixelRect() : new PixelRect(0, 0, 0, 0);

    public PixelRect GetExtendedFrameBounds(nint hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, DwmwaExtendedFrameBounds, out var r, Marshal.SizeOf<NativeRect>()) == 0)
        {
            return r.ToPixelRect();
        }
        return GetWindowRect(hwnd);
    }

    public int GetWindowDpi(nint hwnd)
    {
        var dpi = (int)GetDpiForWindow(hwnd);
        return dpi > 0 ? dpi : 96;
    }

    public bool IsMinimized(nint hwnd) => IsIconic(hwnd);

    public bool IsMaximized(nint hwnd) => IsZoomed(hwnd);

    public void ShowWindow(nint hwnd, WindowShowCommand command) => _ = ShowWindow(hwnd, (int)command);

    public void SetWindowPos(nint hwnd, PixelRect outerWindowRect) =>
        _ = SetWindowPos(hwnd, nint.Zero, outerWindowRect.X, outerWindowRect.Y, outerWindowRect.Width, outerWindowRect.Height, SwpNoZOrder | SwpNoActivate);

    nint IWindowInterop.GetForegroundWindow() => GetForegroundWindow();

    public bool TryForceForeground(nint hwnd)
    {
        _ = AllowSetForegroundWindow(AsfwAny);
        var fg = GetForegroundWindow();
        if (fg == hwnd) return true;

        var fgThread = fg != nint.Zero ? GetWindowThreadProcessId(fg, out _) : 0;
        var curThread = GetCurrentThreadId();
        var attached = fgThread != 0 && fgThread != curThread && AttachThreadInput(curThread, fgThread, true);
        try
        {
            _ = BringWindowToTop(hwnd);
            _ = SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached) _ = AttachThreadInput(curThread, fgThread, false);
        }
        return GetForegroundWindow() == hwnd;
    }

    public void PostCloseMessage(nint hwnd) => _ = PostMessage(hwnd, WmClose, nint.Zero, nint.Zero);

    public bool WaitForProcessExit(int pid, int timeoutMs)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            return proc.WaitForExit(timeoutMs);
        }
#pragma warning disable CA1031
        catch
#pragma warning restore CA1031
        {
            return true;
        }
    }

    public void KillProcessTree(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            proc.Kill(entireProcessTree: true);
        }
#pragma warning disable CA1031
        catch
#pragma warning restore CA1031
        {
            // Already exited
        }
    }
}
