using Stagecraft.Cli.Ipc;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Planning;
using Stagecraft.Runner.Execution;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Cli.Commands;

static class DryRunCommand
{
    public static int Run(CommandArgs args, TextWriter stdout, TextWriter stderr, IScriptFiles files, IRunnerCliServices services)
    {
        using var ipc = IpcSupport.Open(args, "dry-run", stdout, stderr, services);
        var human = ipc is null ? stdout : stderr;

        var check = StageChecker.CheckFile(args.Script, files);
        if (check.HasErrors) return IpcSupport.ScriptErrors(ipc, check, human);

        var plan = Planner.Build(check);
        var highlight = args.Has("--highlight");
        ipc?.Plan(plan);

        if (highlight && ipc is null)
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
            services.HighlightOverlay)
        {
            // No capture runs: points and rects are screen pixels.
            OnEntry = ipc is null ? null : entry => ipc.Event(new TargetResolvedEvent
            {
                T = services.Clock.Now,
                Step = entry.StepId,
                Src = entry.Src,
                Selector = entry.Selector,
                Point = [entry.ScreenPoint.X, entry.ScreenPoint.Y],
                Rect = entry.ScreenRect.ToArray(),
                Element = entry.Element,
            }),
        };

        DryRunResult result;
        ipc?.Phase(RunPhases.Launching);
        try
        {
            ipc?.Phase(RunPhases.Running);
            result = inspector.RunAsync(plan, highlight, ipc?.AbortToken ?? CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            var message = ipc?.AbortMessage ?? "dry-run cancelled";
            stderr.WriteLine($"dry-run aborted (exit 3): {message}");
            return IpcSupport.Finish(ipc, ExitCodes.Aborted, "aborted", null, "STG2299", message);
        }
        finally
        {
            ipc?.Phase(RunPhases.Stopping);
        }

        foreach (var entry in result.Entries)
        {
            var elemDesc = entry.Element is { } el ? $" -> {el.Type} \"{el.Name ?? el.Id ?? ""}\"" : "";
            human.WriteLine($"{entry.StepId,-4} {entry.Src,-7} {entry.Verb,-12} {entry.Selector} ({entry.ScreenPoint.X}, {entry.ScreenPoint.Y}) [{entry.ScreenRect.X}, {entry.ScreenRect.Y}, {entry.ScreenRect.Width}x{entry.ScreenRect.Height}]{elemDesc}");
        }

        if (!result.Success)
        {
            var line = $"{IpcSupport.Location(args.Script, result.FailureSpan)}  error {result.FailureCode ?? "STG2101"}  {result.FailureMessage}";
            stderr.WriteLine(line);
            var exit = result.FailureCode?.StartsWith("STG24", StringComparison.Ordinal) == true ? ExitCodes.Environment : ExitCodes.RuntimeFailure;
            return IpcSupport.Finish(ipc, exit, "failed", null, result.FailureCode ?? "STG2101", line);
        }

        human.WriteLine($"ok — {result.Entries.Count} target(s) resolved.");
        return IpcSupport.Finish(ipc, ExitCodes.Ok, "complete", null, null, null);
    }
}
