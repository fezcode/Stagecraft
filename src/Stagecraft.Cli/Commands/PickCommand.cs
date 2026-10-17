using System.Globalization;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Syntax;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Picker;

namespace Stagecraft.Cli.Commands;

static class PickCommand
{
    public static int Run(CommandArgs args, TextWriter stdout, TextWriter stderr, IScriptFiles files, IRunnerCliServices services)
    {
        args.TryGetOption("--target", out var targetArg);
        args.TryGetOption("--script", out var scriptOpt);
        var scriptPath = !string.IsNullOrWhiteSpace(scriptOpt)
            ? scriptOpt
            : (!string.IsNullOrWhiteSpace(args.Script) ? args.Script : null);

        TargetDecl? targetDecl = null;
        if (!string.IsNullOrWhiteSpace(scriptPath) && files.FileExists(scriptPath))
        {
            var checkedScript = StageChecker.CheckFile(scriptPath, files);
            targetDecl = !string.IsNullOrWhiteSpace(targetArg)
                ? checkedScript.Script.Targets.FirstOrDefault(t => string.Equals(t.Name, targetArg, StringComparison.OrdinalIgnoreCase))
                : checkedScript.Script.Targets.FirstOrDefault();
        }

        if (targetDecl is null)
        {
            var fallbackName = !string.IsNullOrWhiteSpace(targetArg) ? targetArg : "target";
            var synthetic = StageChecker.Check(
                StageParser.Parse($"target \"{fallbackName}\" {{ attach }}\nscene \"_\" {{ wait 1ms }}", "pick.stage"),
                files);
            targetDecl = synthetic.Script.Targets[0];
        }

        WindowStateInfo winState;
        try
        {
            winState = services.WindowController.LaunchOrAttachAsync(targetDecl, s => s, CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (RunnerException ex)
        {
            stderr.WriteLine($"stagecraft pick: error {ex.Code}: {ex.Message}");
            return ExitCodes.RuntimeFailure;
        }

        nint hwnd = 0;
        if (winState.Hwnd is { } hStr && hStr.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            _ = nint.TryParse(hStr.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out hwnd);
        }

        var sidecarPath = !string.IsNullOrWhiteSpace(scriptPath)
            ? MarkersFileEditor.GetSidecarPath(scriptPath)
            : null;

        // The crosshair + hovered-element overlay, when the overlay implementation can draw it (spec 02 §9).
        using var pickOverlay = (services.HighlightOverlay as IPickOverlayFactory)?.CreatePickOverlay();
        var session = new PickSession(
            services.UiaBackend,
            services.HighlightOverlay,
            services.PickInputSource,
            services.Stdin,
            stdout,
            pickOverlay);

        return session.Run(
            targetDecl.Name,
            hwnd,
            winState.Bounds,
            sidecarPath,
            (markerName, exprText) =>
            {
                if (sidecarPath is null) return;
                var existing = files.FileExists(sidecarPath) ? files.ReadAllText(sidecarPath) : "";
                var updated = MarkersFileEditor.UpsertMarkerInContent(existing, markerName, exprText);
                files.WriteAllText(sidecarPath, updated, bom: false);
            });
    }
}
