using Stagecraft.Runner.Abstractions;

namespace Stagecraft.Runner.Fakes;

/// <summary>
/// Deterministic virtual clock for unit tests. Advances immediately in single-worker mode and coordinates
/// parallel sleepers in exact chronological order when inside <see cref="EnterConcurrentScope"/>.
/// Like <see cref="QpcTakeClock"/>, <see cref="Now"/> is 0 until <see cref="Start"/>; <see cref="Elapsed"/> always runs.
/// </summary>
public sealed class FakeClock : ITakeClock
{
    readonly Lock sync = new();
    readonly List<Waiter> waiters = [];
    double elapsed;
    double? startedAt;
    long t0Qpc = 1_000_000_000;
    int activeConcurrentWorkers = 1;

    public long Frequency => 10_000_000;

    public long T0Qpc => t0Qpc;

    public double Now
    {
        get
        {
            lock (sync) return startedAt is { } s ? elapsed - s : 0.0;
        }
    }

    public double Elapsed
    {
        get
        {
            lock (sync) return elapsed;
        }
    }

    public void Start(long? t0Qpc = null)
    {
        lock (sync)
        {
            this.t0Qpc = t0Qpc ?? 1_000_000_000;
            startedAt = elapsed;
        }
    }

    public void Advance(double seconds)
    {
        if (seconds <= 0) return;
        List<Waiter> ready;
        lock (sync)
        {
            elapsed += seconds;
            ready = PopReadyWaitersLocked();
        }
        foreach (var w in ready) w.Completion.TrySetResult();
    }

    public IDisposable EnterConcurrentScope(int workers)
    {
        if (workers <= 1) return NoopDisposable.Instance;
        lock (sync)
        {
            // The parent caller suspends while children run: replace 1 parent with N children (+ (workers - 1))
            activeConcurrentWorkers += workers - 1;
        }
        return new ScopeHandle(this);
    }

    public void RegisterConcurrentWorkers(int additionalWorkers)
    {
        if (additionalWorkers <= 0) return;
        lock (sync)
        {
            activeConcurrentWorkers += additionalWorkers;
        }
    }

    public void CompleteConcurrentWorker()
    {
        List<Waiter> ready;
        lock (sync)
        {
            if (activeConcurrentWorkers > 0) activeConcurrentWorkers--;
            ready = PumpLocked();
        }
        foreach (var w in ready) w.Completion.TrySetResult();
    }

    public Task DelayAsync(double seconds, CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested) return Task.FromCanceled(ct);
        if (seconds <= 0) return Task.CompletedTask;
        double target;
        lock (sync)
        {
            target = elapsed + seconds;
        }
        return WaitUntilElapsedAsync(target, ct);
    }

    public Task WaitUntilAsync(double targetTimeSeconds, CancellationToken ct = default)
    {
        double target;
        lock (sync)
        {
            target = (startedAt ?? 0) + targetTimeSeconds;
        }
        return WaitUntilElapsedAsync(target, ct);
    }

    async Task WaitUntilElapsedAsync(double target, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Task waitTask;
        List<Waiter> toWake;
        lock (sync)
        {
            if (target <= elapsed + 1e-12)
            {
                return;
            }
            if (activeConcurrentWorkers <= 1 && waiters.Count == 0)
            {
                elapsed = target;
                return;
            }

            var waiter = new Waiter(target);
            waiters.Add(waiter);
            waitTask = waiter.Completion.Task;
            toWake = PumpLocked();
        }

        foreach (var w in toWake) w.Completion.TrySetResult();

        using var reg = ct.Register(() =>
        {
            List<Waiter> ready;
            lock (sync)
            {
                for (var i = waiters.Count - 1; i >= 0; i--)
                {
                    if (waiters[i].Completion.Task == waitTask)
                    {
                        var w = waiters[i];
                        waiters.RemoveAt(i);
                        w.Completion.TrySetCanceled(ct);
                    }
                }
                ready = PumpLocked();
            }
            foreach (var w in ready) w.Completion.TrySetResult();
        });

        await waitTask.ConfigureAwait(false);
    }

    List<Waiter> PumpLocked()
    {
        var ready = PopReadyWaitersLocked();
        if (ready.Count > 0) return ready;

        // If all active workers are waiting on the clock (or only 1 worker exists), advance to the earliest target
        if (waiters.Count > 0 && waiters.Count >= Math.Max(1, activeConcurrentWorkers))
        {
            var nextTime = waiters.Min(w => w.TargetTime);
            if (nextTime > elapsed) elapsed = nextTime;
            ready = PopReadyWaitersLocked();
        }
        return ready;
    }

    List<Waiter> PopReadyWaitersLocked()
    {
        var ready = new List<Waiter>();
        for (var i = waiters.Count - 1; i >= 0; i--)
        {
            if (waiters[i].TargetTime <= elapsed + 1e-9)
            {
                ready.Add(waiters[i]);
                waiters.RemoveAt(i);
            }
        }
        return ready;
    }

    sealed class Waiter(double targetTime)
    {
        public double TargetTime { get; } = targetTime;
        public TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    sealed class ScopeHandle(FakeClock clock) : IDisposable
    {
        bool disposed;

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            List<Waiter> ready;
            lock (clock.sync)
            {
                if (clock.activeConcurrentWorkers < 1) clock.activeConcurrentWorkers = 1;
                ready = clock.PumpLocked();
            }
            foreach (var w in ready) w.Completion.TrySetResult();
        }
    }

    sealed class NoopDisposable : IDisposable
    {
        public static readonly NoopDisposable Instance = new();
        public void Dispose() { }
    }
}
