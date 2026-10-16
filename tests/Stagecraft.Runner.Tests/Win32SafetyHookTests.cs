using Stagecraft.Runner.Fakes;
using Stagecraft.Runner.Safety;
using Stagecraft.Runner.Win32;
using Stagecraft.Timeline;
using Xunit;

namespace Stagecraft.Runner.Tests;

public class Win32SafetyHookTests
{
    [Fact]
    public void ProcessMouseHookEvent_ignores_injected_packets_and_reports_physical_mouse_movement()
    {
        var clock = new FakeClock();
        clock.Start();
        var tracker = new InputStateTracker(new FakeInputDriver(clock));
        using var safety = new SafetyMonitor(clock, tracker) { Policy = InterferencePolicy.Abort };

        // Baseline physical position
        Win32SafetyHook.ProcessMouseHookEvent(
            Win32SafetyHook.WmMouseMove,
            new MouseLowLevelHookStruct { PtX = 100, PtY = 100, Flags = 0 },
            safety);
        Assert.False(safety.CancellationToken.IsCancellationRequested);

        // Injected move of 500 px (e.g., from SendInput) must be ignored
        Win32SafetyHook.ProcessMouseHookEvent(
            Win32SafetyHook.WmMouseMove,
            new MouseLowLevelHookStruct { PtX = 600, PtY = 600, Flags = Win32SafetyHook.LlmhfInjected },
            safety);
        Assert.False(safety.CancellationToken.IsCancellationRequested);

        // Physical move of 50 px must trigger interference
        Win32SafetyHook.ProcessMouseHookEvent(
            Win32SafetyHook.WmMouseMove,
            new MouseLowLevelHookStruct { PtX = 150, PtY = 100, Flags = 0 },
            safety);
        Assert.True(safety.CancellationToken.IsCancellationRequested);
        Assert.Equal(AbortReason.Interference, safety.AbortReason);
    }

    [Fact]
    public void ProcessKeyboardHookEvent_ignores_injected_keys_and_reports_physical_keys()
    {
        var clock = new FakeClock();
        clock.Start();
        var tracker = new InputStateTracker(new FakeInputDriver(clock));
        using var safety = new SafetyMonitor(clock, tracker) { Policy = InterferencePolicy.Abort };

        // Injected keydown must be ignored
        Win32SafetyHook.ProcessKeyboardHookEvent(
            Win32SafetyHook.WmKeyDown,
            new KeyboardLowLevelHookStruct { VkCode = 0x41, Flags = Win32SafetyHook.LlkhfInjected },
            safety);
        Assert.False(safety.CancellationToken.IsCancellationRequested);

        // Physical keydown must trigger interference
        Win32SafetyHook.ProcessKeyboardHookEvent(
            Win32SafetyHook.WmKeyDown,
            new KeyboardLowLevelHookStruct { VkCode = 0x41, Flags = 0 },
            safety);
        Assert.True(safety.CancellationToken.IsCancellationRequested);
        Assert.Equal(AbortReason.Interference, safety.AbortReason);
    }

    [Fact]
    public void ProcessWindowMessage_triggers_panic_hotkey_on_WM_HOTKEY()
    {
        var clock = new FakeClock();
        clock.Start();
        var tracker = new InputStateTracker(new FakeInputDriver(clock));
        using var safety = new SafetyMonitor(clock, tracker);

        Win32SafetyHook.ProcessWindowMessage(Win32SafetyHook.WmHotKey, Win32SafetyHook.PanicHotKeyId, safety);

        Assert.True(safety.CancellationToken.IsCancellationRequested);
        Assert.Equal(AbortReason.PanicHotkey, safety.AbortReason);
    }
}
