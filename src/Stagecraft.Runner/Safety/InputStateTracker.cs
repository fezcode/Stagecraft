using Stagecraft.Runner.Abstractions;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Safety;

/// <summary>
/// Wraps <see cref="IInputDriver"/> to track every currently held mouse button and keyboard key,
/// guaranteeing they are released in reverse order on any exit path (spec 00 §6.2, spec 02 §5.5).
/// </summary>
public sealed class InputStateTracker(IInputDriver inner) : IInputDriver
{
    readonly Lock sync = new();
    readonly List<MouseButton> heldButtons = [];
    readonly List<(string Key, ushort Vk)> heldKeys = [];

    public IInputDriver Inner => inner;

    public IReadOnlyList<MouseButton> HeldButtons
    {
        get { lock (sync) return [.. heldButtons]; }
    }

    public IReadOnlyList<(string Key, ushort Vk)> HeldKeys
    {
        get { lock (sync) return [.. heldKeys]; }
    }

    public double DoubleClickIntervalSeconds => inner.DoubleClickIntervalSeconds;

    public PixelPoint GetCursorPosition() => inner.GetCursorPosition();

    public void MoveCursor(PixelPoint screenPx) => inner.MoveCursor(screenPx);

    public void MouseButton(MouseButton button, bool down, PixelPoint screenPx)
    {
        lock (sync)
        {
            if (down)
            {
                if (!heldButtons.Contains(button)) heldButtons.Add(button);
            }
            else
            {
                heldButtons.Remove(button);
            }
        }
        inner.MouseButton(button, down, screenPx);
    }

    public void MouseWheel(int dx, int dy, PixelPoint screenPx) => inner.MouseWheel(dx, dy, screenPx);

    public void Key(string canonicalKey, ushort vk, bool down)
    {
        lock (sync)
        {
            if (down)
            {
                if (!heldKeys.Any(k => k.Key == canonicalKey)) heldKeys.Add((canonicalKey, vk));
            }
            else
            {
                heldKeys.RemoveAll(k => k.Key == canonicalKey);
            }
        }
        inner.Key(canonicalKey, vk, down);
    }

    public void UnicodeChar(char ch, bool down) => inner.UnicodeChar(ch, down);

    /// <summary>Releases all currently held keys and mouse buttons in reverse order.</summary>
    public void ReleaseAll(Action<MouseButton, PixelPoint>? onButtonReleased = null, Action<string, ushort>? onKeyReleased = null)
    {
        List<MouseButton> buttonsToRelease;
        List<(string Key, ushort Vk)> keysToRelease;
        lock (sync)
        {
            buttonsToRelease = [.. heldButtons];
            buttonsToRelease.Reverse();
            heldButtons.Clear();

            keysToRelease = [.. heldKeys];
            keysToRelease.Reverse();
            heldKeys.Clear();
        }

        var pos = inner.GetCursorPosition();
        foreach (var (key, vk) in keysToRelease)
        {
            inner.Key(key, vk, down: false);
            onKeyReleased?.Invoke(key, vk);
        }
        foreach (var btn in buttonsToRelease)
        {
            inner.MouseButton(btn, down: false, pos);
            onButtonReleased?.Invoke(btn, pos);
        }
    }
}
