using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Stagecraft.Runner.Win32;

/// <summary>
/// High-resolution waitable timer using <c>CreateWaitableTimerExW</c> with
/// <c>CREATE_WAITABLE_TIMER_HIGH_RESOLUTION</c> (spec 02 §5.3) for 240 Hz pointer sampling.
/// </summary>
public static partial class HighResTimer
{
    const uint CreateWaitableTimerHighResolution = 0x00000002;
    const uint TimerAllAccess = 0x001F0003;

    [LibraryImport("kernel32.dll", EntryPoint = "CreateWaitableTimerExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWaitableTimerEx(nint lpTimerAttributes, string? lpTimerName, uint dwFlags, uint dwDesiredAccess);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWaitableTimer(nint hTimer, ref long pDueTime, int lPeriod, nint pfnCompletionRoutine, nint lpArgToCompletionRoutine, [MarshalAs(UnmanagedType.Bool)] bool fResume);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint WaitForSingleObject(nint hHandle, uint dwMilliseconds);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint hObject);

    public static Task DelayAsync(double seconds, CancellationToken ct = default)
    {
        if (seconds <= 0) return Task.CompletedTask;
        if (ct.IsCancellationRequested) return Task.FromCanceled(ct);

        // For longer delays (> 50 ms), yield asynchronously until the final 10 ms, then finish on the high-res timer.
        return DelayCoreAsync(seconds, ct);
    }

    static async Task DelayCoreAsync(double seconds, CancellationToken ct)
    {
        var targetTicks = Stopwatch.GetTimestamp() + (long)(seconds * Stopwatch.Frequency);
        if (seconds > 0.050)
        {
            var coarseSeconds = seconds - 0.012;
            await Task.Delay(TimeSpan.FromSeconds(coarseSeconds), ct).ConfigureAwait(false);
        }

        await Task.Run(() => WaitUntilQpc(targetTicks, ct), ct).ConfigureAwait(false);
    }

    public static void WaitUntilQpc(long targetQpc, CancellationToken ct = default)
    {
        var remainingTicks = targetQpc - Stopwatch.GetTimestamp();
        if (remainingTicks <= 0) return;

        var remainingSeconds = (double)remainingTicks / Stopwatch.Frequency;
        // Wait with high-res waitable timer down to ~0.35 ms before the target, then spin the final fraction
        var sleepSeconds = remainingSeconds - 0.00035;
        if (sleepSeconds > 0.0002)
        {
            var timer = CreateWaitableTimerEx(nint.Zero, null, CreateWaitableTimerHighResolution, TimerAllAccess);
            if (timer != nint.Zero)
            {
                try
                {
                    // Negative 100-ns intervals = relative due time
                    var due100Ns = -(long)(sleepSeconds * 10_000_000.0);
                    if (SetWaitableTimer(timer, ref due100Ns, 0, nint.Zero, nint.Zero, false))
                    {
                        var maxWaitMs = (uint)Math.Max(1, (int)Math.Ceiling(sleepSeconds * 1000.0) + 10);
                        _ = WaitForSingleObject(timer, maxWaitMs);
                    }
                }
                finally
                {
                    _ = CloseHandle(timer);
                }
            }
        }

        var spinner = new SpinWait();
        while (Stopwatch.GetTimestamp() < targetQpc)
        {
            ct.ThrowIfCancellationRequested();
            spinner.SpinOnce(-1);
        }
    }
}
