using Stagecraft.Runner.Abstractions;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Safety;

public enum InterferencePolicy { Pause, Abort }

public enum AbortReason { None, PanicHotkey, Interference, UserCancelled }

public sealed record InterferenceEvent(string Kind, double TimeSeconds, string Description);

public sealed class RunAbortedException(AbortReason reason, string message) : OperationCanceledException(message)
{
    public AbortReason Reason { get; } = reason;
}

/// <summary>
/// Monitors for the panic hotkey (<c>Ctrl+Alt+Pause</c>), human mouse/keyboard interference
/// (ignoring mouse jitter under 3 px within 100 ms), and guarantees held-input release on exit (spec 02 §5.5).
/// </summary>
public sealed class SafetyMonitor(ITakeClock clock, InputStateTracker tracker) : IDisposable
{
    readonly CancellationTokenSource cts = new();
    readonly Lock sync = new();
    PixelPoint? anchorMousePoint;
    double anchorMouseTime;
    TaskCompletionSource<bool>? pauseTcs;
    double totalPaused;
    bool disposed;

    public InterferencePolicy Policy { get; set; } = InterferencePolicy.Pause;

    public AbortReason AbortReason { get; private set; } = AbortReason.None;

    public string? AbortMessage { get; private set; }

    public CancellationToken CancellationToken => cts.Token;

    /// <summary>Prompt callback invoked when <see cref="Policy"/> is <see cref="InterferencePolicy.Pause"/>. Returns true to resume, false to abort.</summary>
    public Func<InterferenceEvent, Task<bool>>? OnPausePrompt { get; set; }

    /// <summary>Seconds spent paused for interference so far (motion that spans a pause shifts by it).</summary>
    public double TotalPausedSeconds
    {
        get { lock (sync) return totalPaused; }
    }

    /// <summary>Called for every button the monitor releases on abort, so the event log records the pointer.up.</summary>
    public Action<MouseButton, PixelPoint>? OnButtonReleased { get; set; }

    /// <summary>Called for every key the monitor releases on abort, so the event log records the key.up.</summary>
    public Action<string, ushort>? OnKeyReleased { get; set; }

    public void TriggerPanic() => Abort(AbortReason.PanicHotkey, $"panic hotkey triggered at {clock.Now:0.00}s");

    /// <summary>Aborts the run now: cancels it, ends any pause, and releases every held button and key.</summary>
    public void Abort(AbortReason reason, string message)
    {
        lock (sync)
        {
            if (disposed || cts.IsCancellationRequested) return;
            AbortReason = reason;
            AbortMessage = message;
            cts.Cancel();
            pauseTcs?.TrySetResult(false);
        }
        ReleaseAllInputs();
    }

    public void ReportPhysicalMouseMove(PixelPoint physicalPoint)
    {
        var now = clock.Now;
        // The jitter window runs on the monotonic clock: take time stands at 0 until t0, and a window measured on it
        // would never expire, adding up tremor across the whole launch.
        var elapsed = clock.Elapsed;
        lock (sync)
        {
            if (cts.IsCancellationRequested) return;
            if (anchorMousePoint is null || (elapsed - anchorMouseTime) > 0.100)
            {
                anchorMousePoint = physicalPoint;
                anchorMouseTime = elapsed;
                return;
            }

            var dx = physicalPoint.X - anchorMousePoint.Value.X;
            var dy = physicalPoint.Y - anchorMousePoint.Value.Y;
            var dist = Math.Sqrt(dx * dx + dy * dy);
            if (dist < 3.0)
            {
                // Desk vibration jitter under 3 px within 100 ms is ignored (spec 02 §5.5)
                return;
            }
        }

        HandleInterference(new InterferenceEvent("mouse", now, $"human mouse movement detected at {now:0.00}s"));
    }

    public void ReportPhysicalKey(string keyName)
    {
        var now = clock.Now;
        HandleInterference(new InterferenceEvent("key", now, $"human key '{keyName}' pressed at {now:0.00}s"));
    }

    void HandleInterference(InterferenceEvent evt)
    {
        var abortNow = false;
        lock (sync)
        {
            if (cts.IsCancellationRequested) return;
            if (Policy == InterferencePolicy.Abort)
            {
                abortNow = true;
            }
            else if (pauseTcs is null)
            {
                pauseTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var tcs = pauseTcs;
                var prompt = OnPausePrompt;
                var pausedAt = clock.Now;
                _ = Task.Run(async () =>
                {
                    var resume = prompt is not null && await prompt(evt).ConfigureAwait(false);
                    lock (sync)
                    {
                        pauseTcs = null;
                        totalPaused += Math.Max(0, clock.Now - pausedAt);
                    }
                    if (!resume) Abort(AbortReason.Interference, evt.Description);
                    tcs.TrySetResult(resume);
                });
            }
        }
        if (abortNow) Abort(AbortReason.Interference, evt.Description);
    }

    public async Task WaitIfPausedAsync(CancellationToken externalCt = default)
    {
        Task<bool>? wait = null;
        lock (sync)
        {
            if (pauseTcs is not null) wait = pauseTcs.Task;
        }
        if (wait is not null)
        {
            var resumed = await wait.WaitAsync(externalCt).ConfigureAwait(false);
            if (!resumed)
            {
                throw new RunAbortedException(AbortReason, AbortMessage ?? "Run aborted due to human interference.");
            }
        }
        if (cts.IsCancellationRequested)
        {
            throw new RunAbortedException(AbortReason, AbortMessage ?? "Run aborted.");
        }
    }

    /// <summary>Releases everything held; the callbacks default to <see cref="OnButtonReleased"/>/<see cref="OnKeyReleased"/>.</summary>
    public void ReleaseAllInputs(Action<MouseButton, PixelPoint>? onButtonReleased = null, Action<string, ushort>? onKeyReleased = null) =>
        tracker.ReleaseAll(onButtonReleased ?? OnButtonReleased, onKeyReleased ?? OnKeyReleased);

    public void Dispose()
    {
        lock (sync)
        {
            if (disposed) return;
            disposed = true;
        }
        cts.Dispose();
    }
}
