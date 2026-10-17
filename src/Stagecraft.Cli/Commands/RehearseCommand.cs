using System.Globalization;
using Stagecraft.Cli.Output;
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
        var check = StageChecker.CheckFile(args.Script, files);
        if (check.HasErrors)
        {
            DiagnosticPrinter.Print(check.Diagnostics, check.Parsed.Script.Source, stdout);
            return ExitCodes.ScriptError;
        }

        double? speedOverride = null;
        if (args.TryGetOption("--speed", out var speedStr))
        {
            if (!double.TryParse(speedStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedSpeed) || parsedSpeed <= 0)
            {
                stderr.WriteLine($"stagecraft rehearse: invalid --speed '{speedStr}' (expected a positive number).");
                return ExitCodes.ScriptError;
            }
            speedOverride = parsedSpeed;
        }

        args.TryGetOption("--from", out var fromCheckpoint);

        var plan = Planner.Build(check);
        var confirmed = PreRunPrompt.ConfirmOrAbort(
            plan,
            actionName: "rehearse",
            movesMouseAndKeyboard: true,
            autoConfirm: args.Has("--yes"),
            speedOverride: speedOverride,
            services.Stdin,
            stdout);

        if (!confirmed)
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

        var rawText = files.ReadAllText(args.Script);
        var runResult = orchestrator.RunAsync(
            plan,
            rawText,
            new RunOptions
            {
                SpeedOverride = speedOverride,
                FromCheckpoint = fromCheckpoint,
                LeadInSeconds = 0.0,
                WriteTakeFiles = false,
                StagecraftVersion = AppVersion.Text,
                AttachSafety = monitor => services.AttachSafety(monitor, stdout),
            },
            CancellationToken.None).GetAwaiter().GetResult();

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
                stdout.WriteLine($"{startT.ToString("0.00", CultureInfo.InvariantCulture)}–{end.T.ToString("0.00", CultureInfo.InvariantCulture)}s  {end.Step,-4} {verb,-12} [{end.Status}]");
            }
        }

        if (runResult.Status == TakeStatus.Complete)
        {
            stdout.WriteLine($"rehearsal complete in {runResult.Manifest.Duration.ToString("0.00", CultureInfo.InvariantCulture)}s.");
            return ExitCodes.Ok;
        }
        if (runResult.Status == TakeStatus.Aborted)
        {
            stderr.WriteLine($"rehearse aborted: {runResult.FailureMessage}");
            return ExitCodes.Aborted;
        }

        stderr.WriteLine($"rehearse failed: {runResult.FailureMessage}");
        return ExitCodes.RuntimeFailure;
    }
}
