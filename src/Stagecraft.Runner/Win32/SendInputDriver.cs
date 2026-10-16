using Stagecraft.Runner.Abstractions;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Win32;

/// <summary>Pure math helpers for <c>SendInput</c> coordinate normalization and extended-key flags (spec 02 §5.3).</summary>
public static class SendInputMath
{
    /// <summary>
    /// Normalizes a physical screen coordinate <paramref name="pixel"/> to <c>0..65535</c> over a virtual-desktop
    /// axis <c>[origin, origin + span)</c> using the midpoint of the pixel bucket so Windows' inverse mapping
    /// <c>origin + floor((norm * span) / 65536)</c> always lands on the exact intended physical pixel.
    /// </summary>
    public static int NormalizeVirtualScreen(int pixel, int origin, int span)
    {
        if (span <= 1) return 0;
        var clamped = Math.Clamp(pixel - origin, 0, span - 1);
        var norm = (int)((clamped * 65536L + 32768L) / span);
        return Math.Clamp(norm, 0, 65535);
    }

    /// <summary>Returns true if the virtual key requires <see cref="KeyEventFlags.ExtendedKey"/> in <c>SendInput</c>.</summary>
    public static bool IsExtendedKey(ushort vk) => vk switch
    {
        0x21 or 0x22 or 0x23 or 0x24 => true, // PageUp, PageDown, End, Home
        0x25 or 0x26 or 0x27 or 0x28 => true, // Left, Up, Right, Down
        0x2C or 0x2D or 0x2E => true,         // PrintScreen, Insert, Delete
        0x5B or 0x5C or 0x5D => true,         // LWin, RWin, Apps/Menu
        0xA3 or 0xA5 => true,                 // RControl, RMenu (Right Alt)
        0x6F => true,                         // Numpad Divide
        _ => false,
    };
}

/// <summary>Win32 <c>SendInput</c> implementation of <see cref="IInputDriver"/> (spec 02 §5.3).</summary>
public sealed class SendInputDriver(ISendInputInterop? interop = null) : IInputDriver
{
    readonly ISendInputInterop api = interop ?? new Win32SendInputInterop();

    public double DoubleClickIntervalSeconds => api.GetDoubleClickTimeMs() / 1000.0;

    public PixelPoint GetCursorPosition() => api.GetCursorPos();

    public void MoveCursor(PixelPoint screenPx)
    {
        var (nx, ny) = NormalizePoint(screenPx);
        SendSingle(new NativeInput
        {
            Type = NativeInputType.Mouse,
            Union = new NativeInputUnion
            {
                Mouse = new NativeMouseInput
                {
                    Dx = nx,
                    Dy = ny,
                    Flags = MouseEventFlags.Move | MouseEventFlags.Absolute | MouseEventFlags.VirtualDesk,
                },
            },
        });
    }

    public void MouseButton(MouseButton button, bool down, PixelPoint screenPx)
    {
        var (nx, ny) = NormalizePoint(screenPx);
        var btnFlag = (button, down) switch
        {
            (Abstractions.MouseButton.Left, true) => MouseEventFlags.LeftDown,
            (Abstractions.MouseButton.Left, false) => MouseEventFlags.LeftUp,
            (Abstractions.MouseButton.Right, true) => MouseEventFlags.RightDown,
            (Abstractions.MouseButton.Right, false) => MouseEventFlags.RightUp,
            (Abstractions.MouseButton.Middle, true) => MouseEventFlags.MiddleDown,
            (Abstractions.MouseButton.Middle, false) => MouseEventFlags.MiddleUp,
            _ => MouseEventFlags.LeftDown,
        };

        SendSingle(new NativeInput
        {
            Type = NativeInputType.Mouse,
            Union = new NativeInputUnion
            {
                Mouse = new NativeMouseInput
                {
                    Dx = nx,
                    Dy = ny,
                    Flags = btnFlag | MouseEventFlags.Absolute | MouseEventFlags.VirtualDesk,
                },
            },
        });
    }

    public void MouseWheel(int dx, int dy, PixelPoint screenPx)
    {
        var (nx, ny) = NormalizePoint(screenPx);
        if (dy != 0)
        {
            SendSingle(new NativeInput
            {
                Type = NativeInputType.Mouse,
                Union = new NativeInputUnion
                {
                    Mouse = new NativeMouseInput
                    {
                        Dx = nx,
                        Dy = ny,
                        MouseData = unchecked((uint)dy),
                        Flags = MouseEventFlags.Wheel | MouseEventFlags.Absolute | MouseEventFlags.VirtualDesk,
                    },
                },
            });
        }

        if (dx != 0)
        {
            SendSingle(new NativeInput
            {
                Type = NativeInputType.Mouse,
                Union = new NativeInputUnion
                {
                    Mouse = new NativeMouseInput
                    {
                        Dx = nx,
                        Dy = ny,
                        MouseData = unchecked((uint)dx),
                        Flags = MouseEventFlags.HWheel | MouseEventFlags.Absolute | MouseEventFlags.VirtualDesk,
                    },
                },
            });
        }
    }

    public void Key(string canonicalKey, ushort vk, bool down)
    {
        if (vk == 0) vk = VirtualKeyMap.ToVk(canonicalKey);
        var flags = down ? KeyEventFlags.None : KeyEventFlags.KeyUp;
        if (SendInputMath.IsExtendedKey(vk))
        {
            flags |= KeyEventFlags.ExtendedKey;
        }

        SendSingle(new NativeInput
        {
            Type = NativeInputType.Keyboard,
            Union = new NativeInputUnion
            {
                Keyboard = new NativeKeyboardInput
                {
                    Vk = vk,
                    Scan = api.MapVirtualKeyToScanCode(vk),
                    Flags = flags,
                },
            },
        });
    }

    public void UnicodeChar(char ch, bool down)
    {
        var flags = KeyEventFlags.Unicode | (down ? KeyEventFlags.None : KeyEventFlags.KeyUp);
        SendSingle(new NativeInput
        {
            Type = NativeInputType.Keyboard,
            Union = new NativeInputUnion
            {
                Keyboard = new NativeKeyboardInput
                {
                    Vk = 0,
                    Scan = ch,
                    Flags = flags,
                },
            },
        });
    }

    (int Nx, int Ny) NormalizePoint(PixelPoint pt)
    {
        var vs = api.GetVirtualScreenBounds();
        return (
            SendInputMath.NormalizeVirtualScreen(pt.X, vs.X, vs.Width),
            SendInputMath.NormalizeVirtualScreen(pt.Y, vs.Y, vs.Height));
    }

    void SendSingle(NativeInput input)
    {
        ReadOnlySpan<NativeInput> span = [input];
        _ = api.SendInputs(span);
    }
}
