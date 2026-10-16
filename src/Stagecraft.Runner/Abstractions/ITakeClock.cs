using System.Diagnostics;

namespace Stagecraft.Runner.Abstractions;

/// <summary>The take clock (seconds from t0), backed by QPC in production and <c>FakeClock</c> in tests (spec 02 §4).</summary>
public interface ITakeClock
{
    long Frequency { get; }
    long T0Qpc { get; }
    double Now { get; }

    void Start(long? t0Qpc = null);

    Task DelayAsync(double seconds, CancellationToken ct = default);

    Task WaitUntilAsync(double targetTimeSeconds, CancellationToken ct = default);
}

/// <summary>High-resolution QPC clock (<see cref="Stopwatch.GetTimestamp"/>).</summary>
public sealed class QpcTakeClock : ITakeClock
{
    long t0Qpc;
    bool started;

    public long Frequency => Stopwatch.Frequency;

    public long T0Qpc => t0Qpc;

    public double Now => started ? (double)(Stopwatch.GetTimestamp() - t0Qpc) / Stopwatch.Frequency : 0.0;

    public void Start(long? t0Qpc = null)
    {
        this.t0Qpc = t0Qpc ?? Stopwatch.GetTimestamp();
        started = true;
    }

    public async Task DelayAsync(double seconds, CancellationToken ct = default)
    {
        if (seconds <= 0) return;
        await Task.Delay(TimeSpan.FromSeconds(seconds), ct).ConfigureAwait(false);
    }

    public async Task WaitUntilAsync(double targetTimeSeconds, CancellationToken ct = default)
    {
        var remaining = targetTimeSeconds - Now;
        if (remaining > 0) await DelayAsync(remaining, ct).ConfigureAwait(false);
    }
}
