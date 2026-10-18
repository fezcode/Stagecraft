using System.Globalization;
using Stagecraft.Capture.Ffmpeg;
using Stagecraft.Cli.Ipc;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Planning;
using Stagecraft.Runner.Execution;
using Stagecraft.Timeline;

namespace Stagecraft.Cli.Commands;

static class RunCommand
{
    public static int Run(CommandArgs args, TextWriter stdout, TextWriter stderr, IScriptFiles files, IRunnerCliServices services)
    {
        using var ipc = IpcSupport.Open(args, "run", stdout, stderr, services);
        // Under --ipc, stdout carries only protocol messages; everything for humans goes to stderr.
        var human = ipc is null ? stdout : stderr;

        var checkedScript = StageChecker.CheckFile(args.Script, files);
        if (checkedScript.HasErrors) return IpcSupport.ScriptErrors(ipc, checkedScript, human);

        double? fpsOverride = null;
        if (args.TryGetOption("--fps", out var fpsText))
        {
            if (!double.TryParse(fpsText, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedFps) || parsedFps <= 0)
            {
                return IpcSupport.Refuse(ipc, stderr, ExitCodes.ScriptError, null, $"stagecraft run: invalid --fps value '{fpsText}'.");
            }
            fpsOverride = parsedFps;
        }

        int? seedOverride = null;
        if (args.TryGetOption("--seed", out var seedText))
        {
            if (!int.TryParse(seedText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSeed))
            {
                return IpcSupport.Refuse(ipc, stderr, ExitCodes.ScriptError, null, $"stagecraft run: invalid --seed value '{seedText}'.");
            }
            seedOverride = parsedSeed;
        }

        var encoderMode = args.TryGetOption("--encoder", out var encVal) ? encVal : "auto";
        if (!FfmpegEncoderSelector.IsKnownMode(encoderMode))
        {
            return IpcSupport.Refuse(ipc, stderr, ExitCodes.ScriptError, "STG2406",
                $"stagecraft run: invalid --encoder '{encoderMode}' (expected one of: {string.Join(", ", FfmpegEncoderSelector.KnownModes)}).");
        }
        var explicitFfmpeg = args.TryGetOption("--ffmpeg", out var ffVal) ? ffVal : null;
        var outRoot = args.TryGetOption("--out", out var outVal) ? outVal : null;
        var fromCheckpoint = args.TryGetOption("--from", out var fromVal) ? fromVal : null;
        var label = args.TryGetOption("--label", out var lblVal) ? lblVal : null;
        var skipConfirm = args.Has("--yes");
        var writeFrameIndex = args.Has("--frame-index");

        var plan = Planner.Build(checkedScript);
        if (CheckpointGuard.Unknown(plan, fromCheckpoint) is { } unknown)
        {
            return IpcSupport.Refuse(ipc, stderr, ExitCodes.ScriptError, "STG2201", $"stagecraft run: {unknown}");
        }

        FfmpegInfo ffmpegInfo;
        try
        {
            ffmpegInfo = services.LocateFfmpeg(explicitFfmpeg);
        }
        catch (RunnerException ex) when (ex.Code.StartsWith("STG24", StringComparison.Ordinal))
        {
            return IpcSupport.Refuse(ipc, stderr, ExitCodes.Environment, ex.Code, $"stagecraft run: error {ex.Code}: {ex.Message}");
        }

        var fps = fpsOverride ?? checkedScript.Script.Header.Fps;
        ipc?.Plan(plan);

        // Under --ipc the Studio has already asked the user (spec 05 §5).
        if (ipc is null && !PreRunPrompt.ConfirmOrAbort(
            plan,
            actionName: "run",
            movesMouseAndKeyboard: true,
            autoConfirm: skipConfirm,
            speedOverride: null,
            services.Stdin,
            stdout))
        {
            stderr.WriteLine("run aborted (exit 3): cancelled at pre-run prompt.");
            return ExitCodes.Aborted;
        }

        var isMonitorOrRegion = checkedScript.Script.Capture?.Kind is CaptureKind.Monitor or CaptureKind.Region;
        var savePreflight = isMonitorOrRegion || args.Has("--preflight");

        var orchestrator = new RunOrchestrator(
            services.Clock,
            services.InputDriver,
            services.TargetResolver,
            services.WindowController,
            services.ConditionProbe,
            services.ShellRunner);

        var options = IpcSupport.Wire(new RunOptions
        {
            OutputRoot = outRoot,
            Label = label,
            FromCheckpoint = fromCheckpoint,
            SeedOverride = seedOverride,
            FpsOverride = fps,
            StagecraftVersion = AppVersion.Text,
            WriteTakeFiles = true,
            CaptureFactory = (takeDir, capWin) => services.CreateCaptureSession(new CaptureSessionRequest(
                takeDir,
                checkedScript.Script.Capture,
                capWin,
                ffmpegInfo,
                fps,
                encoderMode,
                writeFrameIndex,
                savePreflight)),
            ConfirmPreflight = !savePreflight || skipConfirm
                ? null
                : ipc is not null
                    ? ipc.ConfirmPreflight
                    : preflightPath =>
                    {
                        stdout.WriteLine($"Preflight snapshot saved: {preflightPath}");
                        stdout.Write("Inspect preflight.png for privacy. Press Enter to start recording (or type 'n' to abort): ");
                        stdout.Flush();
                        var line = services.Stdin.ReadLine();
                        return line is not null && !line.Trim().StartsWith("n", StringComparison.OrdinalIgnoreCase);
                    },
        }, ipc, services, human);

        var result = orchestrator.RunAsync(plan, files.ReadAllText(args.Script), options).GetAwaiter().GetResult();

        human.WriteLine($"Take directory: {result.TakeDirectory}");
        human.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"run {result.Status.ToString().ToLowerInvariant()} in {result.Manifest.Duration:0.00}s ({result.Manifest.Video?.Frames ?? 0} frames)"));

        string? failure = null;
        if (result.Status != TakeStatus.Complete)
        {
            failure = IpcSupport.FailureLine("run", args.Script, result);
            stderr.WriteLine(failure);
        }
        return IpcSupport.Finish(ipc, IpcSupport.ExitCodeOf(result), IpcSupport.StatusName(result.Status), result.TakeDirectory,
            result.FailureCode, failure);
    }
}
