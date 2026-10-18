using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Fakes;
using Stagecraft.Runner.Safety;
using Stagecraft.Timeline;
using Xunit;

namespace Stagecraft.Runner.Tests;

public class SafetyAndQueueTests
{
    [Fact]
    public async Task FakeClock_coordinates_concurrent_delays_in_exact_time_order()
    {
        var clock = new FakeClock();
        clock.Start();
        var log = new List<(string tag, double t)>();

        using (clock.EnterConcurrentScope(2))
        {
            var t1 = Task.Run(async () =>
            {
                try
                {
                    await clock.DelayAsync(0.3);
                    log.Add(("a1", clock.Now));
                    await clock.DelayAsync(0.4);
                    log.Add(("a2", clock.Now));
                }
                finally
                {
                    clock.CompleteConcurrentWorker();
                }
            });
            var t2 = Task.Run(async () =>
            {
                try
                {
                    await clock.DelayAsync(0.5);
                    log.Add(("b1", clock.Now));
                }
                finally
                {
                    clock.CompleteConcurrentWorker();
                }
            });

            await Task.WhenAll(t1, t2);
        }

        Assert.Equal(0.7, clock.Now, 6);
        Assert.Equal(["a1", "b1", "a2"], log.Select(x => x.tag));
        Assert.Equal(0.3, log[0].t, 6);
        Assert.Equal(0.5, log[1].t, 6);
        Assert.Equal(0.7, log[2].t, 6);
    }

    [Fact]
    public void InputStateTracker_releases_held_buttons_and_keys_on_cleanup()
    {
        var clock = new FakeClock();
        clock.Start();
        var raw = new FakeInputDriver(clock);
        var tracker = new InputStateTracker(raw);

        tracker.MoveCursor(new PixelPoint(50, 60));
        tracker.MouseButton(MouseButton.Left, down: true, new PixelPoint(50, 60));
        tracker.Key("ctrl", 0x11, down: true);
        tracker.Key("shift", 0x10, down: true);

        Assert.Single(tracker.HeldButtons);
        Assert.Equal(2, tracker.HeldKeys.Count);

        tracker.ReleaseAll();

        Assert.Empty(tracker.HeldButtons);
        Assert.Empty(tracker.HeldKeys);
        Assert.Contains(raw.Events, e => e.Kind == InjectedInputKind.MouseUp && e.Button == MouseButton.Left);
        Assert.Contains(raw.Events, e => e.Kind == InjectedInputKind.KeyUp && e.Key == "shift");
        Assert.Contains(raw.Events, e => e.Kind == InjectedInputKind.KeyUp && e.Key == "ctrl");
    }

    [Fact]
    public async Task SafetyMonitor_ignores_jitter_under_3px_within_100ms_and_aborts_on_real_move()
    {
        var clock = new FakeClock();
        clock.Start();
        var raw = new FakeInputDriver(clock);
        var tracker = new InputStateTracker(raw);
        using var safety = new SafetyMonitor(clock, tracker) { Policy = InterferencePolicy.Abort };

        safety.ReportPhysicalMouseMove(new PixelPoint(100, 100)); // baseline
        await clock.DelayAsync(0.04);
        safety.ReportPhysicalMouseMove(new PixelPoint(101, 101)); // < 3px within 100ms -> ignored
        Assert.False(safety.CancellationToken.IsCancellationRequested);

        await clock.DelayAsync(0.02);
        safety.ReportPhysicalMouseMove(new PixelPoint(115, 100)); // 15px -> interference!
        Assert.True(safety.CancellationToken.IsCancellationRequested);
        Assert.Equal(AbortReason.Interference, safety.AbortReason);
    }

    [Fact]
    public void SafetyMonitor_does_not_add_up_tremor_before_t0()
    {
        // Before recording starts the take clock reads 0, but the jitter window must still expire.
        var clock = new FakeClock();
        var raw = new FakeInputDriver(clock);
        var tracker = new InputStateTracker(raw);
        using var safety = new SafetyMonitor(clock, tracker) { Policy = InterferencePolicy.Abort };

        for (var i = 0; i < 10; i++)
        {
            safety.ReportPhysicalMouseMove(new PixelPoint(100 + i, 100)); // 1 px every 200 ms
            clock.Advance(0.2);
        }
        Assert.False(safety.CancellationToken.IsCancellationRequested);

        safety.ReportPhysicalMouseMove(new PixelPoint(100, 100));
        clock.Advance(0.02);
        safety.ReportPhysicalMouseMove(new PixelPoint(140, 100)); // a real move before t0 still counts
        Assert.True(safety.CancellationToken.IsCancellationRequested);
    }

    [Fact]
    public async Task SafetyMonitor_pause_policy_waits_for_resume_callback()
    {
        var clock = new FakeClock();
        clock.Start();
        var tracker = new InputStateTracker(new FakeInputDriver(clock));
        var prompted = false;
        using var safety = new SafetyMonitor(clock, tracker)
        {
            Policy = InterferencePolicy.Pause,
            OnPausePrompt = _ =>
            {
                prompted = true;
                return Task.FromResult(true); // resume
            },
        };

        safety.ReportPhysicalKey("escape");
        await safety.WaitIfPausedAsync(CancellationToken.None);
        Assert.True(prompted);
        Assert.False(safety.CancellationToken.IsCancellationRequested);
    }
}
