using System.Diagnostics;
using Stagecraft.Runner.Win32;

namespace Stagecraft.Runner.Abstractions;

/// <summary>The take clock (seconds from t0), backed by QPC in production and <c>FakeClock</c> in tests (spec 02 §4).</summary>
public interface ITakeClock
{
    long Frequency { get; }
    long T0Qpc { get; }

    /// <summary>Seconds since t0 (the first captured frame); 0 until <see cref="Start"/> is called.</summary>
    double Now { get; }

    /// <summary>Monotonic seconds since the clock was created. Use it for timeouts: it also runs before t0.</summary>
    double Elapsed { get; }

    void Start(long? t0Qpc = null);

    Task DelayAsync(double seconds, CancellationToken ct = default);

    Task WaitUntilAsync(double targetTimeSeconds, CancellationToken ct = default);

    /// <summary>
    /// Announces that the caller suspends while <paramref name="workers"/> concurrent tasks run (a <c>together</c>
    /// block). Real clocks ignore it; a deterministic test clock uses it to advance time only when every worker waits.
    /// </summary>
    IDisposable EnterConcurrentScope(int workers) => NoConcurrencyScope.Instance;

    /// <summary>Announces additional concurrent workers (an <c>async</c> statement, a tracker loop).</summary>
    void RegisterConcurrentWorkers(int additionalWorkers)
    {
    }

    /// <summary>Announces that one concurrent worker finished.</summary>
    void CompleteConcurrentWorker()
    {
    }
}

/// <summary>The no-op concurrency scope of clocks that run in real time.</summary>
public sealed class NoConcurrencyScope : IDisposable
{
    public static readonly NoConcurrencyScope Instance = new();

    NoConcurrencyScope()
    {
    }

    public void Dispose()
    {
    }
}

/// <summary>High-resolution QPC clock (<see cref="Stopwatch.GetTimestamp"/>) with <see cref="HighResTimer"/> delays.</summary>
public sealed class QpcTakeClock : ITakeClock
{
    readonly long createdQpc = Stopwatch.GetTimestamp();
    long t0Qpc;
    bool started;

    public double Elapsed => (double)(Stopwatch.GetTimestamp() - createdQpc) / Stopwatch.Frequency;

    public long Frequency => Stopwatch.Frequency;

    public long T0Qpc => t0Qpc;

    public double Now => started ? (double)(Stopwatch.GetTimestamp() - t0Qpc) / Stopwatch.Frequency : 0.0;

    public void Start(long? t0Qpc = null)
    {
        this.t0Qpc = t0Qpc ?? Stopwatch.GetTimestamp();
        started = true;
    }

    public Task DelayAsync(double seconds, CancellationToken ct = default) =>
        HighResTimer.DelayAsync(seconds, ct);

    public async Task WaitUntilAsync(double targetTimeSeconds, CancellationToken ct = default)
    {
        var remaining = targetTimeSeconds - Now;
        if (remaining > 0) await DelayAsync(remaining, ct).ConfigureAwait(false);
    }
}
