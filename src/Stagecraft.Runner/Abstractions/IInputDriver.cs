using Stagecraft.Timeline;

namespace Stagecraft.Runner.Abstractions;

public enum MouseButton { Left, Right, Middle }

/// <summary>Input injection interface (SendInput in plan 1c, FakeInputDriver in tests — spec 00 §4, spec 02 §5.3).</summary>
public interface IInputDriver
{
    void MoveCursor(PixelPoint screenPx);

    void MouseButton(MouseButton button, bool down, PixelPoint screenPx);

    void MouseWheel(int dx, int dy, PixelPoint screenPx);

    void Key(string canonicalKey, ushort vk, bool down);

    void UnicodeChar(char ch, bool down);

    PixelPoint GetCursorPosition();

    double DoubleClickIntervalSeconds { get; }
}

/// <summary>Maps canonical Stagecraft key names to Windows virtual-key codes (VK_*).</summary>
public static class VirtualKeyMap
{
    static readonly Dictionary<string, ushort> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ctrl"] = 0x11,
        ["shift"] = 0x10,
        ["alt"] = 0x12,
        ["win"] = 0x5B,
        ["enter"] = 0x0D,
        ["tab"] = 0x09,
        ["space"] = 0x20,
        ["backspace"] = 0x08,
        ["delete"] = 0x2E,
        ["escape"] = 0x1B,
        ["insert"] = 0x2D,
        ["home"] = 0x24,
        ["end"] = 0x23,
        ["pageup"] = 0x21,
        ["pagedown"] = 0x22,
        ["up"] = 0x26,
        ["down"] = 0x28,
        ["left"] = 0x25,
        ["right"] = 0x27,
        ["capslock"] = 0x14,
        ["printscreen"] = 0x2C,
        ["pause"] = 0x13,
        ["menu"] = 0x5D,
        ["comma"] = 0xBC,
        ["period"] = 0xBE,
        ["slash"] = 0xBF,
        ["minus"] = 0xBD,
        ["plus"] = 0xBB,
        ["equals"] = 0xBB,
        ["semicolon"] = 0xBA,
        ["quote"] = 0xDE,
        ["backquote"] = 0xC0,
        ["lbracket"] = 0xDB,
        ["rbracket"] = 0xDD,
        ["backslash"] = 0xDC,
        ["volumeup"] = 0xAF,
        ["volumedown"] = 0xAE,
        ["volumemute"] = 0xAD,
        ["medianext"] = 0xB0,
        ["mediaprev"] = 0xB1,
        ["mediastop"] = 0xB2,
        ["mediaplay"] = 0xB3,
    };

    public static ushort ToVk(string canonicalKey)
    {
        ArgumentNullException.ThrowIfNull(canonicalKey);
        if (Map.TryGetValue(canonicalKey, out var vk)) return vk;
        if (canonicalKey.Length == 1)
        {
            var c = char.ToUpperInvariant(canonicalKey[0]);
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9') return c;
        }
        if (canonicalKey.Length is 2 or 3 && (canonicalKey[0] is 'f' or 'F')
            && int.TryParse(canonicalKey.AsSpan(1), out var fn) && fn is >= 1 and <= 24)
        {
            return (ushort)(0x70 + fn - 1);
        }
        return 0;
    }

    public static MouseButton ParseButton(string? name) => name?.ToLowerInvariant() switch
    {
        "right" => MouseButton.Right,
        "middle" => MouseButton.Middle,
        _ => MouseButton.Left,
    };

    public static string ButtonName(MouseButton button) => button switch
    {
        MouseButton.Right => "right",
        MouseButton.Middle => "middle",
        _ => "left",
    };
}
