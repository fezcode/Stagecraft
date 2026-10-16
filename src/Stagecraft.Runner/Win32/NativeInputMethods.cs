using System.Runtime.InteropServices;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Win32;

public readonly record struct VirtualScreenBounds(int X, int Y, int Width, int Height);

public enum NativeInputType : uint
{
    Mouse = 0,
    Keyboard = 1,
}

[Flags]
#pragma warning disable CA1028 // Win32 DWORD flags
#pragma warning disable CA1711 // Flags suffix is clear here
public enum MouseEventFlags : uint
{
    None = 0x0000,
    Move = 0x0001,
    LeftDown = 0x0002,
    LeftUp = 0x0004,
    RightDown = 0x0008,
    RightUp = 0x0010,
    MiddleDown = 0x0020,
    MiddleUp = 0x0040,
    Wheel = 0x0800,
    HWheel = 0x1000,
    VirtualDesk = 0x4000,
    Absolute = 0x8000,
}

[Flags]
public enum KeyEventFlags : uint
{
    None = 0x0000,
    ExtendedKey = 0x0001,
    KeyUp = 0x0002,
    Unicode = 0x0004,
    ScanCode = 0x0008,
}
#pragma warning restore CA1711
#pragma warning restore CA1028

[StructLayout(LayoutKind.Sequential)]
public struct NativeMouseInput : IEquatable<NativeMouseInput>
{
    public int Dx;
    public int Dy;
    public uint MouseData;
    public MouseEventFlags Flags;
    public uint Time;
    public nint ExtraInfo;

    public readonly bool Equals(NativeMouseInput other) =>
        Dx == other.Dx && Dy == other.Dy && MouseData == other.MouseData && Flags == other.Flags && Time == other.Time && ExtraInfo == other.ExtraInfo;

    public override readonly bool Equals(object? obj) => obj is NativeMouseInput o && Equals(o);
    public override readonly int GetHashCode() => HashCode.Combine(Dx, Dy, MouseData, Flags);
    public static bool operator ==(NativeMouseInput left, NativeMouseInput right) => left.Equals(right);
    public static bool operator !=(NativeMouseInput left, NativeMouseInput right) => !left.Equals(right);
}

[StructLayout(LayoutKind.Sequential)]
public struct NativeKeyboardInput : IEquatable<NativeKeyboardInput>
{
    public ushort Vk;
    public ushort Scan;
    public KeyEventFlags Flags;
    public uint Time;
    public nint ExtraInfo;

    public readonly bool Equals(NativeKeyboardInput other) =>
        Vk == other.Vk && Scan == other.Scan && Flags == other.Flags && Time == other.Time && ExtraInfo == other.ExtraInfo;

    public override readonly bool Equals(object? obj) => obj is NativeKeyboardInput o && Equals(o);
    public override readonly int GetHashCode() => HashCode.Combine(Vk, Scan, Flags);
    public static bool operator ==(NativeKeyboardInput left, NativeKeyboardInput right) => left.Equals(right);
    public static bool operator !=(NativeKeyboardInput left, NativeKeyboardInput right) => !left.Equals(right);
}

[StructLayout(LayoutKind.Explicit)]
public struct NativeInputUnion : IEquatable<NativeInputUnion>
{
    [FieldOffset(0)]
    public NativeMouseInput Mouse;

    [FieldOffset(0)]
    public NativeKeyboardInput Keyboard;

    public readonly bool Equals(NativeInputUnion other) => Mouse.Equals(other.Mouse);
    public override readonly bool Equals(object? obj) => obj is NativeInputUnion o && Equals(o);
    public override readonly int GetHashCode() => Mouse.GetHashCode();
    public static bool operator ==(NativeInputUnion left, NativeInputUnion right) => left.Equals(right);
    public static bool operator !=(NativeInputUnion left, NativeInputUnion right) => !left.Equals(right);
}

[StructLayout(LayoutKind.Sequential)]
public struct NativeInput : IEquatable<NativeInput>
{
    public NativeInputType Type;
    public NativeInputUnion Union;

    public readonly bool Equals(NativeInput other) => Type == other.Type && Union.Equals(other.Union);
    public override readonly bool Equals(object? obj) => obj is NativeInput o && Equals(o);
    public override readonly int GetHashCode() => HashCode.Combine(Type, Union);
    public static bool operator ==(NativeInput left, NativeInput right) => left.Equals(right);
    public static bool operator !=(NativeInput left, NativeInput right) => !left.Equals(right);
}

/// <summary>Seam over Win32 user32 input P/Invokes so <see cref="SendInputDriver"/> can be tested without moving the real cursor.</summary>
public interface ISendInputInterop
{
    VirtualScreenBounds GetVirtualScreenBounds();

    PixelPoint GetCursorPos();

    uint GetDoubleClickTimeMs();

    ushort MapVirtualKeyToScanCode(ushort vk);

    uint SendInputs(ReadOnlySpan<NativeInput> inputs);
}

public sealed partial class Win32SendInputInterop : ISendInputInterop
{
    const int SmXVirtualScreen = 76;
    const int SmYVirtualScreen = 77;
    const int SmCxVirtualScreen = 78;
    const int SmCyVirtualScreen = 79;
    const uint MapvkVkToVsc = 0;

    [StructLayout(LayoutKind.Sequential)]
    struct NativePoint
    {
        public int X;
        public int Y;
    }

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int nIndex);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out NativePoint lpPoint);

    [LibraryImport("user32.dll")]
    private static partial uint GetDoubleClickTime();

    [LibraryImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static partial uint MapVirtualKey(uint uCode, uint uMapType);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint SendInput(uint cInputs, ReadOnlySpan<NativeInput> pInputs, int cbSize);

    public VirtualScreenBounds GetVirtualScreenBounds()
    {
        var w = GetSystemMetrics(SmCxVirtualScreen);
        var h = GetSystemMetrics(SmCyVirtualScreen);
        return new VirtualScreenBounds(
            GetSystemMetrics(SmXVirtualScreen),
            GetSystemMetrics(SmYVirtualScreen),
            w > 0 ? w : 1920,
            h > 0 ? h : 1080);
    }

    public PixelPoint GetCursorPos() =>
        GetCursorPos(out var pt) ? new PixelPoint(pt.X, pt.Y) : new PixelPoint(0, 0);

    public uint GetDoubleClickTimeMs()
    {
        var ms = GetDoubleClickTime();
        return ms > 0 ? ms : 500;
    }

    public ushort MapVirtualKeyToScanCode(ushort vk) => (ushort)MapVirtualKey(vk, MapvkVkToVsc);

    public uint SendInputs(ReadOnlySpan<NativeInput> inputs)
    {
        if (inputs.IsEmpty) return 0;
        return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeInput>());
    }
}
