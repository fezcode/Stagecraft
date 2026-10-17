using System.Globalization;
using Stagecraft.Capture.Ffmpeg;
using Stagecraft.Cli.Output;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Planning;
using Stagecraft.Runner.Execution;
using Stagecraft.Timeline;

namespace Stagecraft.Cli.Commands;

static class RunCommand
{
    public static int Run(CommandArgs args, TextWriter stdout, TextWriter stderr, IScriptFiles files, IRunnerCliServices services)
    {
        var checkedScript = StageChecker.CheckFile(args.Script, files);
        if (checkedScript.HasErrors)
        {
            DiagnosticPrinter.Print(checkedScript.Diagnostics, checkedScript.Parsed.Script.Source, stdout);
            return ExitCodes.ScriptError;
        }

        double? fpsOverride = null;
        if (args.TryGetOption("--fps", out var fpsText))
        {
            if (!double.TryParse(fpsText, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedFps) || parsedFps <= 0)
            {
                stderr.WriteLine($"stagecraft run: invalid --fps value '{fpsText}'.");
                return ExitCodes.ScriptError;
            }
            fpsOverride = parsedFps;
        }

        int? seedOverride = null;
        if (args.TryGetOption("--seed", out var seedText))
        {
            if (!int.TryParse(seedText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSeed))
            {
                stderr.WriteLine($"stagecraft run: invalid --seed value '{seedText}'.");
                return ExitCodes.ScriptError;
            }
            seedOverride = parsedSeed;
        }

        var encoderMode = args.TryGetOption("--encoder", out var encVal) ? encVal : "auto";
        var explicitFfmpeg = args.TryGetOption("--ffmpeg", out var ffVal) ? ffVal : null;
        var outRoot = args.TryGetOption("--out", out var outVal) ? outVal : null;
        var fromCheckpoint = args.TryGetOption("--from", out var fromVal) ? fromVal : null;
        var label = args.TryGetOption("--label", out var lblVal) ? lblVal : null;
        var skipConfirm = args.Has("--yes");
        var writeFrameIndex = args.Has("--frame-index");

        FfmpegInfo ffmpegInfo;
        try
        {
            ffmpegInfo = services.LocateFfmpeg(explicitFfmpeg);
        }
        catch (RunnerException ex) when (ex.Code.StartsWith("STG24", StringComparison.Ordinal))
        {
            stderr.WriteLine($"stagecraft run: error {ex.Code}: {ex.Message}");
            return ExitCodes.Environment;
        }

        var plan = Planner.Build(checkedScript);
        var fps = fpsOverride ?? checkedScript.Script.Header.Fps;

        if (!PreRunPrompt.ConfirmOrAbort(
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

        var rawText = files.ReadAllText(args.Script);
        var result = orchestrator.RunAsync(
            plan,
            rawText,
            new RunOptions
            {
                OutputRoot = outRoot,
                Label = label,
                FromCheckpoint = fromCheckpoint,
                SeedOverride = seedOverride,
                FpsOverride = fps,
                StagecraftVersion = AppVersion.Text,
                WriteTakeFiles = true,
                AttachSafety = monitor => services.AttachSafety(monitor, stdout),
                CaptureFactory = (takeDir, capWin) => services.CreateCaptureSession(new CaptureSessionRequest(
                    takeDir,
                    checkedScript.Script.Capture,
                    capWin,
                    ffmpegInfo,
                    fps,
                    encoderMode,
                    writeFrameIndex,
                    savePreflight)),
                ConfirmPreflight = savePreflight && !skipConfirm
                    ? preflightPath =>
                    {
                        stdout.WriteLine($"Preflight snapshot saved: {preflightPath}");
                        stdout.Write("Inspect preflight.png for privacy. Press Enter to start recording (or type 'n' to abort): ");
                        stdout.Flush();
                        var line = services.Stdin.ReadLine();
                        return line is not null && !line.Trim().StartsWith("n", StringComparison.OrdinalIgnoreCase);
                    }
                    : null,
            }).GetAwaiter().GetResult();

        stdout.WriteLine($"Take directory: {result.TakeDirectory}");
        stdout.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"run {result.Status.ToString().ToLowerInvariant()} in {result.Manifest.Duration:0.00}s ({result.Manifest.Video?.Frames ?? 0} frames)"));

        if (result.Status != TakeStatus.Complete && result.FailureMessage is { } why)
        {
            stderr.WriteLine($"run {result.Status.ToString().ToLowerInvariant()}: {(result.FailureCode is { } code ? code + ": " : "")}{why}");
        }
        return result.Status switch
        {
            TakeStatus.Complete => ExitCodes.Ok,
            TakeStatus.Aborted => ExitCodes.Aborted,
            // Capture, FFmpeg and display problems are the environment, not the script (spec 02 §2).
            _ when result.FailureCode?.StartsWith("STG24", StringComparison.Ordinal) == true => ExitCodes.Environment,
            _ => ExitCodes.RuntimeFailure,
        };
    }
}
