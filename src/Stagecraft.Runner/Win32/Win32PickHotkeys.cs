using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Stagecraft.Runner.Win32;

/// <summary>
/// Global F8 / F9 / Esc hotkeys for <c>stagecraft pick</c> (<c>RegisterHotKey</c> on a dedicated message-loop
/// thread), so they work while the target app, not the console, has the focus. While picking, these keys do not
/// reach other apps; they are released when the session ends.
/// </summary>
public sealed partial class Win32PickHotkeys : IDisposable
{
    public const ushort VkF8 = 0x77;
    public const ushort VkF9 = 0x78;
    public const ushort VkEscape = 0x1B;

    const uint WmHotkey = 0x0312;
    const uint WmQuit = 0x0012;
    const uint ModNoRepeat = 0x4000;
    static readonly ushort[] Keys = [VkF8, VkF9, VkEscape];

    readonly BlockingCollection<ushort> pressed = [];
    readonly Thread thread;
    readonly ManualResetEventSlim ready = new();
    uint threadId;
    bool disposed;

    public Win32PickHotkeys()
    {
        thread = new Thread(Loop) { IsBackground = true, Name = "Stagecraft pick hotkeys" };
        thread.Start();
        ready.Wait();
    }

    /// <summary>False when another app already owns one of the keys; then the caller falls back to the console.</summary>
    public bool Registered { get; private set; }

    /// <summary>Blocks until a hotkey is pressed; returns its virtual key, or null once disposed.</summary>
    public ushort? WaitForKey()
    {
        try
        {
            return pressed.Take();
        }
        catch (InvalidOperationException)
        {
            return null; // completed
        }
    }

    void Loop()
    {
        threadId = GetCurrentThreadId();
        var ok = true;
        for (var i = 0; i < Keys.Length; i++) ok &= RegisterHotKey(0, i + 1, ModNoRepeat, Keys[i]);
        Registered = ok;
        ready.Set();
        if (ok)
        {
            while (GetMessage(out var msg, 0, 0, 0) > 0)
            {
                if (msg.Message == WmHotkey && (int)msg.WParam is >= 1 and <= 3) pressed.Add(Keys[(int)msg.WParam - 1]);
            }
        }
        for (var i = 0; i < Keys.Length; i++) _ = UnregisterHotKey(0, i + 1);
        pressed.CompleteAdding();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        _ = PostThreadMessage(threadId, WmQuit, 0, 0);
        thread.Join(TimeSpan.FromSeconds(2));
        ready.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Msg
    {
        public nint Hwnd;
        public uint Message;
        public nint WParam;
        public nint LParam;
        public uint Time;
        public int PtX;
        public int PtY;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint vk);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(nint hwnd, int id);

    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")]
    private static partial int GetMessage(out Msg msg, nint hwnd, uint min, uint max);

    [LibraryImport("user32.dll", EntryPoint = "PostThreadMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostThreadMessage(uint threadId, uint msg, nint wParam, nint lParam);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();
}
