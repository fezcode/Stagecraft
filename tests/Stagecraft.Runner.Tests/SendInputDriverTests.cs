using System.Diagnostics;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Win32;
using Stagecraft.Timeline;
using Xunit;

namespace Stagecraft.Runner.Tests;

public class SendInputDriverTests
{
    sealed class FakeSendInputInterop : ISendInputInterop
    {
        public VirtualScreenBounds VirtualScreen { get; set; } = new(0, 0, 1920, 1080);
        public PixelPoint CursorPos { get; set; } = new(100, 100);
        public uint DoubleClickMs { get; set; } = 500;
        public List<NativeInput> Sent { get; } = [];

        public VirtualScreenBounds GetVirtualScreenBounds() => VirtualScreen;
        public PixelPoint GetCursorPos() => CursorPos;
        public uint GetDoubleClickTimeMs() => DoubleClickMs;
        public ushort MapVirtualKeyToScanCode(ushort vk) => (ushort)(vk + 0x80);

        public uint SendInputs(ReadOnlySpan<NativeInput> inputs)
        {
            foreach (var input in inputs)
            {
                Sent.Add(input);
            }
            return (uint)inputs.Length;
        }
    }

    [Theory]
    [InlineData(0, 1920)]
    [InlineData(0, 2560)]
    [InlineData(-1920, 4480)]
    [InlineData(-2560, 6400)]
    public void NormalizeVirtualScreen_maps_every_pixel_back_to_exact_physical_pixel(int origin, int span)
    {
        for (var px = origin; px < origin + span; px++)
        {
            var norm = SendInputMath.NormalizeVirtualScreen(px, origin, span);
            Assert.InRange(norm, 0, 65535);
            // Windows inverse mapping: origin + floor((norm * span) / 65536)
            var inverse = origin + (int)(((long)norm * span) / 65536L);
            Assert.Equal(px, inverse);
        }
    }

    [Fact]
    public void MoveCursor_and_MouseButton_emit_absolute_virtual_desktop_flags_and_coordinates()
    {
        var interop = new FakeSendInputInterop
        {
            VirtualScreen = new VirtualScreenBounds(-1920, 0, 4480, 1440),
        };
        var driver = new SendInputDriver(interop);

        driver.MoveCursor(new PixelPoint(400, 300));
        driver.MouseButton(MouseButton.Left, down: true, new PixelPoint(400, 300));
        driver.MouseButton(MouseButton.Left, down: false, new PixelPoint(400, 300));
        driver.MouseButton(MouseButton.Right, down: true, new PixelPoint(400, 300));
        driver.MouseButton(MouseButton.Middle, down: false, new PixelPoint(400, 300));

        Assert.Equal(5, interop.Sent.Count);

        var move = interop.Sent[0];
        Assert.Equal(NativeInputType.Mouse, move.Type);
        Assert.Equal(
            MouseEventFlags.Move | MouseEventFlags.Absolute | MouseEventFlags.VirtualDesk,
            move.Union.Mouse.Flags);
        Assert.Equal(SendInputMath.NormalizeVirtualScreen(400, -1920, 4480), move.Union.Mouse.Dx);
        Assert.Equal(SendInputMath.NormalizeVirtualScreen(300, 0, 1440), move.Union.Mouse.Dy);

        Assert.True(interop.Sent[1].Union.Mouse.Flags.HasFlag(MouseEventFlags.LeftDown));
        Assert.True(interop.Sent[2].Union.Mouse.Flags.HasFlag(MouseEventFlags.LeftUp));
        Assert.True(interop.Sent[3].Union.Mouse.Flags.HasFlag(MouseEventFlags.RightDown));
        Assert.True(interop.Sent[4].Union.Mouse.Flags.HasFlag(MouseEventFlags.MiddleUp));
    }

    [Fact]
    public void MouseWheel_emits_vertical_and_horizontal_wheel_packets()
    {
        var interop = new FakeSendInputInterop();
        var driver = new SendInputDriver(interop);

        driver.MouseWheel(dx: 120, dy: -240, new PixelPoint(500, 500));

        Assert.Equal(2, interop.Sent.Count);
        var vert = interop.Sent[0].Union.Mouse;
        var horiz = interop.Sent[1].Union.Mouse;
        Assert.True(vert.Flags.HasFlag(MouseEventFlags.Wheel));
        Assert.Equal(unchecked((uint)-240), vert.MouseData);
        Assert.True(horiz.Flags.HasFlag(MouseEventFlags.HWheel));
        Assert.Equal(120u, horiz.MouseData);
    }

    [Fact]
    public void Key_sets_scan_code_and_extended_key_flag_for_navigation_keys()
    {
        var interop = new FakeSendInputInterop();
        var driver = new SendInputDriver(interop);

        driver.Key("a", VirtualKeyMap.ToVk("a"), down: true);
        driver.Key("left", VirtualKeyMap.ToVk("left"), down: true);
        driver.Key("left", VirtualKeyMap.ToVk("left"), down: false);

        Assert.Equal(3, interop.Sent.Count);

        var aDown = interop.Sent[0].Union.Keyboard;
        Assert.Equal((ushort)'A', aDown.Vk);
        Assert.Equal((ushort)('A' + 0x80), aDown.Scan);
        Assert.Equal(KeyEventFlags.None, aDown.Flags);

        var leftDown = interop.Sent[1].Union.Keyboard;
        Assert.Equal(KeyEventFlags.ExtendedKey, leftDown.Flags);

        var leftUp = interop.Sent[2].Union.Keyboard;
        Assert.Equal(KeyEventFlags.ExtendedKey | KeyEventFlags.KeyUp, leftUp.Flags);
    }

    [Fact]
    public void UnicodeChar_sends_KEYEVENTF_UNICODE_with_zero_vk()
    {
        var interop = new FakeSendInputInterop();
        var driver = new SendInputDriver(interop);

        driver.UnicodeChar('é', down: true);
        driver.UnicodeChar('é', down: false);

        Assert.Equal(2, interop.Sent.Count);
        Assert.Equal(0, interop.Sent[0].Union.Keyboard.Vk);
        Assert.Equal((ushort)'é', interop.Sent[0].Union.Keyboard.Scan);
        Assert.Equal(KeyEventFlags.Unicode, interop.Sent[0].Union.Keyboard.Flags);
        Assert.Equal(KeyEventFlags.Unicode | KeyEventFlags.KeyUp, interop.Sent[1].Union.Keyboard.Flags);
    }

    [Fact]
    public async Task HighResTimer_waits_with_millisecond_precision()
    {
        var startQpc = Stopwatch.GetTimestamp();
        var targetQpc = startQpc + (long)(0.004 * Stopwatch.Frequency);
        HighResTimer.WaitUntilQpc(targetQpc, CancellationToken.None);
        var elapsedMs = (double)(Stopwatch.GetTimestamp() - startQpc) * 1000.0 / Stopwatch.Frequency;
        Assert.InRange(elapsedMs, 3.5, 25.0);

        await HighResTimer.DelayAsync(0.002, CancellationToken.None);
    }
}
