using Stagecraft.Runner.Abstractions;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Fakes;

public enum InjectedInputKind
{
    Move,
    MouseDown,
    MouseUp,
    Wheel,
    KeyDown,
    KeyUp,
    CharDown,
    CharUp,
}

public sealed record InjectedInput(
    InjectedInputKind Kind,
    double Time,
    PixelPoint Point = default,
    MouseButton? Button = null,
    int WheelDx = 0,
    int WheelDy = 0,
    string? Key = null,
    ushort Vk = 0,
    char? Char = null);

/// <summary>Records every input operation injected by the runner for exact test assertions (spec 02 §3, §8).</summary>
public sealed class FakeInputDriver(ITakeClock clock) : IInputDriver
{
    readonly Lock sync = new();
    readonly List<InjectedInput> events = [];
    PixelPoint cursor;

    public IReadOnlyList<InjectedInput> Events
    {
        get
        {
            lock (sync) return [.. events];
        }
    }

    public double DoubleClickIntervalSeconds { get; set; } = 0.20;

    /// <summary>Called after every injected input (outside the lock), so tests can react mid-action.</summary>
    public Action<InjectedInput>? OnInjected { get; set; }

    void Record(InjectedInput input)
    {
        lock (sync)
        {
            if (input.Kind is InjectedInputKind.Move or InjectedInputKind.MouseDown or InjectedInputKind.MouseUp or InjectedInputKind.Wheel)
            {
                cursor = input.Point;
            }
            events.Add(input);
        }
        OnInjected?.Invoke(input);
    }

    public PixelPoint GetCursorPosition()
    {
        lock (sync) return cursor;
    }

    public void MoveCursor(PixelPoint screenPx) =>
        Record(new InjectedInput(InjectedInputKind.Move, clock.Now, Point: screenPx));

    public void MouseButton(MouseButton button, bool down, PixelPoint screenPx) =>
        Record(new InjectedInput(
            down ? InjectedInputKind.MouseDown : InjectedInputKind.MouseUp,
            clock.Now,
            Point: screenPx,
            Button: button));

    public void MouseWheel(int dx, int dy, PixelPoint screenPx) =>
        Record(new InjectedInput(InjectedInputKind.Wheel, clock.Now, Point: screenPx, WheelDx: dx, WheelDy: dy));

    public void Key(string canonicalKey, ushort vk, bool down) =>
        Record(new InjectedInput(
            down ? InjectedInputKind.KeyDown : InjectedInputKind.KeyUp,
            clock.Now,
            Key: canonicalKey,
            Vk: vk));

    public void UnicodeChar(char ch, bool down) =>
        Record(new InjectedInput(
            down ? InjectedInputKind.CharDown : InjectedInputKind.CharUp,
            clock.Now,
            Char: ch));
}
