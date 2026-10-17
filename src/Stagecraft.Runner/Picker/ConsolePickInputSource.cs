using Stagecraft.Runner.Win32;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Picker;

/// <summary>
/// The picker's production hotkeys: global F8/F9/Esc through <see cref="Win32PickHotkeys"/>, so they work while
/// the target app has the focus. When Windows refuses the registration (another app owns a key), it warns and
/// falls back to reading keys from the console, which then must have the focus.
/// </summary>
public sealed class ConsolePickInputSource(ISendInputInterop? interop = null, TextWriter? warnings = null)
    : IPickInputSource, ICursorProbe, IDisposable
{
    readonly ISendInputInterop input = interop ?? new Win32SendInputInterop();
    Win32PickHotkeys? hotkeys;
    bool consoleFallback;

    public PixelPoint GetCursor() => input.GetCursorPos();

    public PickInputEvent? NextEvent()
    {
        if (hotkeys is null && !consoleFallback)
        {
            hotkeys = new Win32PickHotkeys();
            if (!hotkeys.Registered)
            {
                hotkeys.Dispose();
                hotkeys = null;
                consoleFallback = true;
                (warnings ?? Console.Error).WriteLine(
                    "warning: F8/F9/Esc could not be registered as global hotkeys (another app owns one); keep this console focused and press them here.");
            }
        }

        while (true)
        {
            ushort? vk;
            if (hotkeys is not null)
            {
                vk = hotkeys.WaitForKey();
                if (vk is null) return null;
            }
            else
            {
                var key = Console.ReadKey(intercept: true).Key;
                vk = key switch
                {
                    ConsoleKey.F8 => Win32PickHotkeys.VkF8,
                    ConsoleKey.F9 => Win32PickHotkeys.VkF9,
                    ConsoleKey.Escape => Win32PickHotkeys.VkEscape,
                    _ => null,
                };
                if (vk is null) continue;
            }

            var pos = input.GetCursorPos();
            return vk switch
            {
                Win32PickHotkeys.VkF8 => new PickInputEvent(PickHotkey.CapturePointF8, pos),
                Win32PickHotkeys.VkF9 => new PickInputEvent(PickHotkey.CaptureElementF9, pos),
                _ => new PickInputEvent(PickHotkey.FinishEsc, pos),
            };
        }
    }

    public void Dispose()
    {
        hotkeys?.Dispose();
        hotkeys = null;
    }
}
