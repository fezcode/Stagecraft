using System.Runtime.InteropServices;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Win32;

public sealed partial class Win32WindowInterop
{
    const uint GaRoot = 2;

    [StructLayout(LayoutKind.Sequential)]
    struct HitPoint
    {
        public int X;
        public int Y;
    }

    [LibraryImport("user32.dll")]
    private static partial nint WindowFromPoint(HitPoint point);

    [LibraryImport("user32.dll")]
    private static partial nint GetAncestor(nint hwnd, uint flags);

    /// <summary>The top-level window that would receive a press at <paramref name="screenPoint"/>, and its process.</summary>
    public (nint RootHwnd, int Pid) RootWindowAtPoint(PixelPoint screenPoint)
    {
        var child = WindowFromPoint(new HitPoint { X = screenPoint.X, Y = screenPoint.Y });
        if (child == 0) return (0, 0);
        var root = GetAncestor(child, GaRoot);
        if (root == 0) root = child;
        _ = GetWindowThreadProcessId(root, out var pid);
        return (root, (int)pid);
    }

    /// <summary>A process name for messages (never a window title: titles can hold private text).</summary>
    public string? ProcessNameOf(int pid)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }
}
