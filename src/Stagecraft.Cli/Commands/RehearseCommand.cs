using System.Globalization;
using Stagecraft.Cli.Ipc;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Planning;
using Stagecraft.Runner.Execution;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Cli.Commands;

static class RehearseCommand
{
    public static int Run(CommandArgs args, TextWriter stdout, TextWriter stderr, IScriptFiles files, IRunnerCliServices services)
    {
        using var ipc = IpcSupport.Open(args, "rehearse", stdout, stderr, services);
        var human = ipc is null ? stdout : stderr;

        var check = StageChecker.CheckFile(args.Script, files);
        if (check.HasErrors) return IpcSupport.ScriptErrors(ipc, check, human);

        double? speedOverride = null;
        if (args.TryGetOption("--speed", out var speedStr))
        {
            if (!double.TryParse(speedStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedSpeed) || parsedSpeed <= 0)
            {
                return IpcSupport.Refuse(ipc, stderr, ExitCodes.ScriptError, null,
                    $"stagecraft rehearse: invalid --speed '{speedStr}' (expected a positive number).");
            }
            speedOverride = parsedSpeed;
        }

        args.TryGetOption("--from", out var fromCheckpoint);
        var plan = Planner.Build(check);
        if (CheckpointGuard.Unknown(plan, fromCheckpoint) is { } unknown)
        {
            return IpcSupport.Refuse(ipc, stderr, ExitCodes.ScriptError, "STG2201", $"stagecraft rehearse: {unknown}");
        }
        ipc?.Plan(plan);

        if (ipc is null && !PreRunPrompt.ConfirmOrAbort(
            plan,
            actionName: "rehearse",
            movesMouseAndKeyboard: true,
            autoConfirm: args.Has("--yes"),
            speedOverride: speedOverride,
            services.Stdin,
            stdout))
        {
            stderr.WriteLine("rehearse aborted by user.");
            return ExitCodes.Aborted;
        }

        var orchestrator = new RunOrchestrator(
            services.Clock,
            services.InputDriver,
            services.TargetResolver,
            services.WindowController,
            services.ConditionProbe,
            services.ShellRunner,
            captureSource: null);

        var options = IpcSupport.Wire(new RunOptions
        {
            SpeedOverride = speedOverride,
            FromCheckpoint = string.IsNullOrEmpty(fromCheckpoint) ? null : fromCheckpoint,
            LeadInSeconds = 0.0,
            WriteTakeFiles = false,
            StagecraftVersion = AppVersion.Text,
        }, ipc, services, human);

        var runResult = orchestrator.RunAsync(plan, files.ReadAllText(args.Script), options, CancellationToken.None).GetAwaiter().GetResult();

        PrintTimings(runResult, human);

        if (runResult.Status == TakeStatus.Complete)
        {
            human.WriteLine($"rehearsal complete in {runResult.Manifest.Duration.ToString("0.00", CultureInfo.InvariantCulture)}s.");
            return IpcSupport.Finish(ipc, ExitCodes.Ok, "complete", null, null, null);
        }

        var failure = IpcSupport.FailureLine("rehearse", args.Script, runResult);
        stderr.WriteLine(failure);
        return IpcSupport.Finish(ipc, IpcSupport.ExitCodeOf(runResult), IpcSupport.StatusName(runResult.Status), null, runResult.FailureCode, failure);
    }

    static void PrintTimings(RunResult runResult, TextWriter output)
    {
        var stepBegins = new Dictionary<string, StepBeginEvent>(StringComparer.Ordinal);
        foreach (var evt in runResult.Events)
        {
            if (evt is StepBeginEvent begin && begin.Step is not null)
            {
                stepBegins[begin.Step] = begin;
            }
            else if (evt is StepEndEvent end && end.Step is not null)
            {
                var startT = stepBegins.TryGetValue(end.Step, out var b) ? b.T : end.T;
                var verb = stepBegins.TryGetValue(end.Step, out var b2) ? b2.Verb : "";
                output.WriteLine($"{startT.ToString("0.00", CultureInfo.InvariantCulture)}–{end.T.ToString("0.00", CultureInfo.InvariantCulture)}s  {end.Step,-4} {verb,-12} [{end.Status}]");
            }
        }
    }
}
