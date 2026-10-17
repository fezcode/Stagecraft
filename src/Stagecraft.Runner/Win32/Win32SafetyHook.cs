using System.Runtime.InteropServices;
using Stagecraft.Runner.Safety;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Win32;

[StructLayout(LayoutKind.Sequential)]
public struct MouseLowLevelHookStruct : IEquatable<MouseLowLevelHookStruct>
{
    public int PtX;
    public int PtY;
    public uint MouseData;
    public uint Flags;
    public uint Time;
    public nint ExtraInfo;

    public readonly bool Equals(MouseLowLevelHookStruct other) =>
        PtX == other.PtX && PtY == other.PtY && MouseData == other.MouseData && Flags == other.Flags && Time == other.Time && ExtraInfo == other.ExtraInfo;

    public override readonly bool Equals(object? obj) => obj is MouseLowLevelHookStruct o && Equals(o);
    public override readonly int GetHashCode() => HashCode.Combine(PtX, PtY, Flags);
    public static bool operator ==(MouseLowLevelHookStruct left, MouseLowLevelHookStruct right) => left.Equals(right);
    public static bool operator !=(MouseLowLevelHookStruct left, MouseLowLevelHookStruct right) => !left.Equals(right);
}

[StructLayout(LayoutKind.Sequential)]
public struct KeyboardLowLevelHookStruct : IEquatable<KeyboardLowLevelHookStruct>
{
    public uint VkCode;
    public uint ScanCode;
    public uint Flags;
    public uint Time;
    public nint ExtraInfo;

    public readonly bool Equals(KeyboardLowLevelHookStruct other) =>
        VkCode == other.VkCode && ScanCode == other.ScanCode && Flags == other.Flags && Time == other.Time && ExtraInfo == other.ExtraInfo;

    public override readonly bool Equals(object? obj) => obj is KeyboardLowLevelHookStruct o && Equals(o);
    public override readonly int GetHashCode() => HashCode.Combine(VkCode, ScanCode, Flags);
    public static bool operator ==(KeyboardLowLevelHookStruct left, KeyboardLowLevelHookStruct right) => left.Equals(right);
    public static bool operator !=(KeyboardLowLevelHookStruct left, KeyboardLowLevelHookStruct right) => !left.Equals(right);
}

/// <summary>
/// Dedicated Win32 message-pump thread that registers the panic hotkey (<c>Ctrl+Alt+Pause</c>) and installs
/// <c>WH_MOUSE_LL</c> / <c>WH_KEYBOARD_LL</c> low-level hooks to detect physical human interference (spec 02 §5.5).
/// </summary>
public sealed partial class Win32SafetyHook(SafetyMonitor monitor) : IDisposable
{
    public const int WhKeyboardLl = 13;
    public const int WhMouseLl = 14;
    public const int WmKeyDown = 0x0100;
    public const int WmSysKeyDown = 0x0104;
    public const int WmMouseMove = 0x0200;
    public const int WmLButtonDown = 0x0201;
    public const int WmRButtonDown = 0x0204;
    public const int WmMButtonDown = 0x0207;
    public const int WmHotKey = 0x0312;
    public const uint WmQuit = 0x0012;

    public const uint LlmhfInjected = 0x00000001;
    public const uint LlmhfLowerIlInjected = 0x00000002;
    public const uint LlkhfLowerIlInjected = 0x00000002;
    public const uint LlkhfInjected = 0x00000010;

    public const int PanicHotKeyId = 0x5354;
    const uint ModAlt = 0x0001;
    const uint ModControl = 0x0002;
    const uint ModNoRepeat = 0x4000;
    const uint VkPause = 0x13;
    const uint VkCancel = 0x03;
    const int VkControl = 0x11;
    const int VkMenu = 0x12;
    public const int PanicHotKeyCancelId = 0x5355;

    delegate nint LowLevelHookProc(int nCode, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    struct NativeMsg
    {
        public nint Hwnd;
        public uint Message;
        public nint WParam;
        public nint LParam;
        public uint Time;
        public int PtX;
        public int PtY;
    }

    [LibraryImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    private static partial nint SetWindowsHookEx(int idHook, LowLevelHookProc lpfn, nint hMod, uint dwThreadId);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnhookWindowsHookEx(nint hhk);

    [LibraryImport("user32.dll")]
    private static partial nint CallNextHookEx(nint hhk, int nCode, nint wParam, nint lParam);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(nint hWnd, int id);

    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")]
    private static partial int GetMessage(out NativeMsg lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [LibraryImport("user32.dll", EntryPoint = "PostThreadMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostThreadMessage(uint idThread, uint msg, nint wParam, nint lParam);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();

    /// <summary>Both low-level hooks are installed (human interference is detected).</summary>
    public bool HooksInstalled { get; private set; }

    /// <summary>The panic hotkey is registered (another app may already own Ctrl+Alt+Pause).</summary>
    public bool HotkeyRegistered { get; private set; }

    Thread? pumpThread;
    uint pumpThreadId;
    LowLevelHookProc? mouseProc;
    LowLevelHookProc? keyProc;

    public static void ProcessMouseHookEvent(int message, MouseLowLevelHookStruct data, SafetyMonitor safety)
    {
        ArgumentNullException.ThrowIfNull(safety);
        if ((data.Flags & (LlmhfInjected | LlmhfLowerIlInjected)) != 0)
        {
            return;
        }

        if (message == WmMouseMove)
        {
            safety.ReportPhysicalMouseMove(new PixelPoint(data.PtX, data.PtY));
        }
        else if (message is WmLButtonDown or WmRButtonDown or WmMButtonDown)
        {
            safety.ReportPhysicalKey("mouse-button");
        }
    }

    public static void ProcessKeyboardHookEvent(int message, KeyboardLowLevelHookStruct data, SafetyMonitor safety)
    {
        ArgumentNullException.ThrowIfNull(safety);
        if ((data.Flags & (LlkhfInjected | LlkhfLowerIlInjected)) != 0)
        {
            return;
        }

        if (message is not (WmKeyDown or WmSysKeyDown)) return;

        // Ctrl+Alt+Pause: with Ctrl held, Pause arrives as VK_CANCEL. Seen here even if RegisterHotKey failed.
        if (data.VkCode is VkPause or VkCancel && IsDown(VkControl) && IsDown(VkMenu))
        {
            safety.TriggerPanic();
            return;
        }

        // Modifiers alone change nothing on screen, and pressing them is how a human reaches the panic chord.
        if (IsModifier(data.VkCode)) return;

        safety.ReportPhysicalKey($"vk:0x{data.VkCode:X2}");
    }

    static bool IsModifier(uint vk) => vk is 0x10 or 0x11 or 0x12 or (>= 0xA0 and <= 0xA5) or 0x5B or 0x5C;

    static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int vKey);

    public static void ProcessWindowMessage(int message, int wParamId, SafetyMonitor safety)
    {
        ArgumentNullException.ThrowIfNull(safety);
        if (message == WmHotKey && wParamId is PanicHotKeyId or PanicHotKeyCancelId)
        {
            safety.TriggerPanic();
        }
    }

    public void Start()
    {
        if (pumpThread is not null) return;
        using var ready = new ManualResetEventSlim(false);
        pumpThread = new Thread(() => RunMessageLoop(ready))
        {
            IsBackground = true,
            Name = "Stagecraft.Win32SafetyHook",
        };
        pumpThread.Start();
        ready.Wait(TimeSpan.FromSeconds(2));
    }

    void RunMessageLoop(ManualResetEventSlim ready)
    {
        pumpThreadId = GetCurrentThreadId();
        mouseProc = (nCode, wParam, lParam) =>
        {
            if (nCode >= 0 && lParam != nint.Zero)
            {
                var data = Marshal.PtrToStructure<MouseLowLevelHookStruct>(lParam);
                ProcessMouseHookEvent((int)wParam, data, monitor);
            }
            return CallNextHookEx(nint.Zero, nCode, wParam, lParam);
        };

        keyProc = (nCode, wParam, lParam) =>
        {
            if (nCode >= 0 && lParam != nint.Zero)
            {
                var data = Marshal.PtrToStructure<KeyboardLowLevelHookStruct>(lParam);
                ProcessKeyboardHookEvent((int)wParam, data, monitor);
            }
            return CallNextHookEx(nint.Zero, nCode, wParam, lParam);
        };

        var hMouse = SetWindowsHookEx(WhMouseLl, mouseProc, nint.Zero, 0);
        var hKey = SetWindowsHookEx(WhKeyboardLl, keyProc, nint.Zero, 0);
        var hotkey = RegisterHotKey(nint.Zero, PanicHotKeyId, ModControl | ModAlt | ModNoRepeat, VkPause);
        var hotkeyCancel = RegisterHotKey(nint.Zero, PanicHotKeyCancelId, ModControl | ModAlt | ModNoRepeat, VkCancel);
        HooksInstalled = hMouse != nint.Zero && hKey != nint.Zero;
        HotkeyRegistered = hotkey || hotkeyCancel;
        ready.Set();

        try
        {
            while (GetMessage(out var msg, nint.Zero, 0, 0) > 0)
            {
                ProcessWindowMessage((int)msg.Message, (int)msg.WParam, monitor);
            }
        }
        finally
        {
            _ = UnregisterHotKey(nint.Zero, PanicHotKeyId);
            _ = UnregisterHotKey(nint.Zero, PanicHotKeyCancelId);
            if (hMouse != nint.Zero) _ = UnhookWindowsHookEx(hMouse);
            if (hKey != nint.Zero) _ = UnhookWindowsHookEx(hKey);
        }
    }

    public void Dispose()
    {
        var tid = pumpThreadId;
        if (tid != 0)
        {
            _ = PostThreadMessage(tid, WmQuit, nint.Zero, nint.Zero);
            pumpThread?.Join(TimeSpan.FromMilliseconds(500));
            pumpThread = null;
            pumpThreadId = 0;
        }
        GC.KeepAlive(mouseProc);
        GC.KeepAlive(keyProc);
    }
}
