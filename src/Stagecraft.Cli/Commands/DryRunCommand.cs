using Stagecraft.Cli.Output;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Planning;
using Stagecraft.Runner.Execution;

namespace Stagecraft.Cli.Commands;

static class DryRunCommand
{
    public static int Run(CommandArgs args, TextWriter stdout, TextWriter stderr, IScriptFiles files, IRunnerCliServices services)
    {
        var check = StageChecker.CheckFile(args.Script, files);
        if (check.HasErrors)
        {
            DiagnosticPrinter.Print(check.Diagnostics, check.Parsed.Script.Source, stdout);
            return ExitCodes.ScriptError;
        }

        var plan = Planner.Build(check);
        var highlight = args.Has("--highlight");

        if (highlight)
        {
            var confirmed = PreRunPrompt.ConfirmOrAbort(
                plan,
                actionName: "dry-run --highlight",
                movesMouseAndKeyboard: false,
                autoConfirm: args.Has("--yes"),
                speedOverride: null,
                services.Stdin,
                stdout);
            if (!confirmed)
            {
                stderr.WriteLine("dry-run aborted by user.");
                return ExitCodes.Aborted;
            }
        }

        var inspector = new DryRunInspector(
            services.Clock,
            services.TargetResolver,
            services.WindowController,
            services.ConditionProbe,
            services.HighlightOverlay);

        var result = inspector.RunAsync(plan, highlight, CancellationToken.None).GetAwaiter().GetResult();

        foreach (var entry in result.Entries)
        {
            var elemDesc = entry.Element is { } el ? $" -> {el.Type} \"{el.Name ?? el.Id ?? ""}\"" : "";
            stdout.WriteLine($"{entry.StepId,-4} {entry.Src,-7} {entry.Verb,-12} {entry.Selector} ({entry.ScreenPoint.X}, {entry.ScreenPoint.Y}) [{entry.ScreenRect.X}, {entry.ScreenRect.Y}, {entry.ScreenRect.Width}x{entry.ScreenRect.Height}]{elemDesc}");
        }

        if (!result.Success)
        {
            var loc = result.FailureSpan is { } sp ? $"{args.Script}:{sp.Start.Line}:{sp.Start.Column}" : args.Script;
            stderr.WriteLine($"{loc}  error {result.FailureCode ?? "STG2101"}  {result.FailureMessage}");
            return ExitCodes.RuntimeFailure;
        }

        stdout.WriteLine($"ok — {result.Entries.Count} target(s) resolved.");
        return ExitCodes.Ok;
    }
}
