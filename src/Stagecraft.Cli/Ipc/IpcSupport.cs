using Stagecraft.Cli.Output;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Text;
using Stagecraft.Runner.Execution;
using Stagecraft.Timeline;

namespace Stagecraft.Cli.Ipc;

/// <summary>What <c>dry-run</c>, <c>rehearse</c> and <c>run</c> share for <c>--ipc</c> (and for their console form).</summary>
static class IpcSupport
{
    /// <summary>Opens the channel when <c>--ipc</c> is given: says hello and starts reading stdin.</summary>
    public static IpcChannel? Open(CommandArgs args, string command, TextWriter stdout, TextWriter stderr, IRunnerCliServices services)
    {
        if (!args.Has("--ipc")) return null;
        var ipc = new IpcChannel(stdout, services.Stdin, stderr);
        ipc.Hello(command, Path.GetFullPath(args.Script));
        ipc.StartReading();
        return ipc;
    }

    /// <summary>Prints the diagnostics (stderr under IPC) and ends with a failed <c>done</c>; returns exit 1.</summary>
    public static int ScriptErrors(IpcChannel? ipc, CheckResult check, TextWriter human)
    {
        DiagnosticPrinter.Print(check.Diagnostics, check.Parsed.Script.Source, human);
        var first = check.Diagnostics.First(d => d.Severity == Severity.Error);
        return Finish(ipc, ExitCodes.ScriptError, "failed", null, first.Code, first.Format());
    }

    /// <summary>An error found before anything ran (bad option, unknown checkpoint, no FFmpeg).</summary>
    public static int Refuse(IpcChannel? ipc, TextWriter stderr, int exitCode, string? code, string message)
    {
        stderr.WriteLine(message);
        return Finish(ipc, exitCode, "failed", null, code, message);
    }

    public static int Finish(IpcChannel? ipc, int exitCode, string status, string? take, string? code, string? message)
    {
        ipc?.Done(status, exitCode, take, code, message);
        return exitCode;
    }

    /// <summary>
    /// Arms safety for the run. Under IPC the panic key, hooks and Ctrl+C stay armed exactly as on the console, but
    /// interference pauses become <c>paused</c> messages and every event/phase is streamed.
    /// </summary>
    public static RunOptions Wire(RunOptions options, IpcChannel? ipc, IRunnerCliServices services, TextWriter human)
    {
        if (ipc is null) return options with { AttachSafety = monitor => services.AttachSafety(monitor, human) };
        return options with
        {
            AttachSafety = monitor =>
            {
                var handle = services.AttachSafety(monitor, human);
                ipc.AttachMonitor(monitor);
                return handle;
            },
            OnEvent = ipc.Event,
            OnPhase = ipc.Phase,
        };
    }

    public static string StatusName(TakeStatus status) => status switch
    {
        TakeStatus.Complete => "complete",
        TakeStatus.Aborted => "aborted",
        _ => "failed",
    };

    /// <summary><c>demo.stage:14:5</c>, or the bare path when the error has no location.</summary>
    public static string Location(string script, SourceSpan? span) =>
        span is { } sp ? $"{script}:{sp.Start.Line}:{sp.Start.Column}" : script;

    /// <summary>Exit code of a run result (spec 02 §2): 0 ok, 2 runtime failure, 3 aborted, 4 environment.</summary>
    public static int ExitCodeOf(RunResult result) => result.Status switch
    {
        TakeStatus.Complete => ExitCodes.Ok,
        TakeStatus.Aborted => ExitCodes.Aborted,
        // Capture, FFmpeg and display problems are the environment, not the script.
        _ when result.FailureCode?.StartsWith("STG24", StringComparison.Ordinal) == true => ExitCodes.Environment,
        _ when result.FailureCode == "STG2201" => ExitCodes.ScriptError,
        _ => ExitCodes.RuntimeFailure,
    };

    /// <summary>
    /// The human failure line, <c>demo.stage:14:5  error STG2101  message</c> (spec 02 §7), or the abort line.
    /// </summary>
    public static string FailureLine(string command, string script, RunResult result) => result.Status == TakeStatus.Aborted
        ? $"{command} aborted (exit 3): {result.FailureMessage}"
        : $"{Location(script, result.FailureSpan)}  error {result.FailureCode ?? "STG2200"}  {result.FailureMessage}";
}
