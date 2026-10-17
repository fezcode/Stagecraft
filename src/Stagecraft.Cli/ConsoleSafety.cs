using Stagecraft.Runner.Safety;
using Stagecraft.Runner.Win32;

namespace Stagecraft.Cli;

/// <summary>
/// Arms a run's <see cref="SafetyMonitor"/> for a console session: the Ctrl+Alt+Pause panic key and the low-level
/// hooks that notice a human touching the mouse or keyboard (spec 02 §5.5), Ctrl+C as a second panic key that
/// releases held inputs before exiting, and a console prompt when interference pauses the run.
/// </summary>
sealed class ConsoleSafety : IDisposable
{
    readonly Win32SafetyHook hook;
    readonly SafetyMonitor monitor;
    readonly ConsoleCancelEventHandler onCancel;

    public ConsoleSafety(SafetyMonitor monitor, TextReader input, TextWriter output)
    {
        this.monitor = monitor;
        monitor.OnPausePrompt = evt => Task.Run(() =>
        {
            output.WriteLine();
            output.WriteLine($"Paused: {evt.Description}.");
            output.Write("Take your hands off the mouse and keyboard, then press Enter to resume, or type 'a' and Enter to abort: ");
            output.Flush();
            var answer = input.ReadLine();
            return answer is not null && !answer.Trim().StartsWith('a');
        });

        onCancel = (_, e) =>
        {
            // Never let Ctrl+C kill the process with a button or key still held down.
            e.Cancel = true;
            monitor.TriggerPanic();
        };
        Console.CancelKeyPress += onCancel;

        hook = new Win32SafetyHook(monitor);
        hook.Start();
        if (!hook.HotkeyRegistered)
        {
            output.WriteLine("warning: Ctrl+Alt+Pause could not be registered (another app owns it); the hook still watches for it, and Ctrl+C also aborts.");
        }
        if (!hook.HooksInstalled)
        {
            output.WriteLine("warning: input hooks could not be installed; touching the mouse or keyboard will not pause the run.");
        }
    }

    public void Dispose()
    {
        Console.CancelKeyPress -= onCancel;
        monitor.OnPausePrompt = null;
        hook.Dispose();
    }
}
