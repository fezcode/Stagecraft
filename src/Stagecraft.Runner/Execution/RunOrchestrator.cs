using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Text;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Safety;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Stagecraft.Timeline.Serialization;

namespace Stagecraft.Runner.Execution;

/// <summary>The stages of a run, reported to <see cref="RunOptions.OnPhase"/> (the IPC <c>phase</c> message).</summary>
public static class RunPhases
{
    public const string Launching = "launching", Ready = "ready", Preflight = "preflight", Recording = "recording",
        Running = "running", Stopping = "stopping";
}

public sealed record RunOptions
{
    public string? OutputRoot { get; init; }
    public string? Label { get; init; }
    public string? FromCheckpoint { get; init; }
    public double? SpeedOverride { get; init; }
    public int? SeedOverride { get; init; }
    public double? FpsOverride { get; init; }
    public double LeadInSeconds { get; init; } = 0.5;
    public string StagecraftVersion { get; init; } = "0.1.0";
    public bool WriteTakeFiles { get; init; } = true;
    public Func<string, WindowStateInfo?, ICaptureSource>? CaptureFactory { get; init; }
    public Func<string, bool>? ConfirmPreflight { get; init; }

    /// <summary>
    /// Connects the run's <see cref="SafetyMonitor"/> to the real world (panic hotkey, low-level input hooks, Ctrl+C,
    /// a pause prompt). Called before targets start; the returned handle is disposed when the run ends.
    /// </summary>
    public Func<SafetyMonitor, IDisposable>? AttachSafety { get; init; }

    /// <summary>Every event as it happens, including those before t0 that never reach events.jsonl.</summary>
    public Action<TakeEvent>? OnEvent { get; init; }

    /// <summary>Called as the run enters each of the <see cref="RunPhases"/>.</summary>
    public Action<string>? OnPhase { get; init; }

    /// <summary>Called once the take folder is known (before anything starts).</summary>
    public Action<string>? OnTakeDirectory { get; init; }
}

public sealed record RunResult(
    TakeStatus Status,
    string TakeDirectory,
    TakeManifest Manifest,
    IReadOnlyList<TakeEvent> Events,
    IReadOnlyList<ResolvedTargetRecord> ResolvedTargets,
    string? FailureMessage = null,
    string? FailureCode = null,
    SourceSpan? FailureSpan = null);

/// <summary>
/// Coordinates a complete script run or rehearsal: target startup/ready-wait, capture &amp; clock t0,
/// scheduler execution, guaranteed safety cleanup, and writing <c>take.json</c>, <c>events.jsonl</c>,
/// <c>resolved.json</c>, <c>script.stage</c> and <c>run.log</c> (spec 02 §3, §4, §6).
/// Events before t0 (launch, placement, ready-wait, preflight) are kept in run.log only; events.jsonl always
/// starts with <c>take.begin</c> at t = 0, even when the run fails before recording starts.
/// </summary>
public sealed class RunOrchestrator(
    ITakeClock clock,
    IInputDriver inputDriver,
    ITargetResolver targetResolver,
    IWindowController windowController,
    IConditionProbe conditionProbe,
    IShellRunner shellRunner,
    ICaptureSource? captureSource = null)
{
    static readonly UTF8Encoding Utf8NoBom = new(false);

    public async Task<RunResult> RunAsync(Plan plan, string rawScriptText, RunOptions? options = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(rawScriptText);
        options ??= new RunOptions();

        var script = plan.Script;
        var nowUtc = DateTime.UtcNow;
        var outRoot = options.OutputRoot
                      ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(script.Path)) ?? ".", "takes");
        var takeDir = Path.GetFullPath(Path.Combine(outRoot, TakeFolderNaming.FormatFolderName(nowUtc, script.Path, options.Label)));
        var runId = Guid.NewGuid().ToString("N")[..8];
        options.OnTakeDirectory?.Invoke(takeDir);

        if (options.WriteTakeFiles)
        {
            Directory.CreateDirectory(takeDir);
            await File.WriteAllTextAsync(Path.Combine(takeDir, "script.stage"), rawScriptText, Utf8NoBom, ct).ConfigureAwait(false);
        }

        var manifestPath = Path.Combine(takeDir, "take.json");
        using var eventWriter = options.WriteTakeFiles ? EventLogWriter.CreateFile(Path.Combine(takeDir, "events.jsonl")) : null;
        using var ctx = new RunnerExecutionContext(
            script,
            clock,
            inputDriver,
            targetResolver,
            windowController,
            conditionProbe,
            shellRunner,
            captureBounds: captureSource?.CaptureBounds ?? new PixelRect(0, 0, 1600, 960),
            onEventEmitted: evt => eventWriter?.Write(evt),
            takeDirectory: takeDir,
            runId: runId)
        {
            DeferEventsUntilTimeline = true,
            OnEventObserved = options.OnEvent,
        };

        using var safetyHandle = options.AttachSafety?.Invoke(ctx.Safety);
        using var captureFaultCts = new CancellationTokenSource();
        using var runCts = CancellationTokenSource.CreateLinkedTokenSource(ct, ctx.Safety.CancellationToken, captureFaultCts.Token);
        var externalCt = ct;
        ct = runCts.Token;

        if (options.SpeedOverride is { } spd && spd > 0) ctx.Speed = spd;
        if (options.SeedOverride is { } sd) ctx.Seed = sd;

        var fps = options.FpsOverride ?? script.Header.Fps;
        var targetMetas = new List<TargetMetadata>();
        var launchedTargets = new List<TargetDecl>();

        var initialManifest = new TakeManifest
        {
            StagecraftVersion = options.StagecraftVersion,
            CreatedUtc = nowUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            Status = TakeStatus.Recording,
            Script = new ScriptRef(Path.GetFileName(script.Path), ComputeSha256Hex(rawScriptText), "script.stage"),
            Clock = new ClockInfo("qpc", clock.Frequency, clock.T0Qpc),
            Seed = ctx.Seed,
        };
        if (options.WriteTakeFiles) TakeIo.WriteManifest(manifestPath, initialManifest);

        var status = TakeStatus.Complete;
        string? failureMessage = null;
        string? failureCode = null;
        SourceSpan? failureSpan = null;
        using var watcherStop = new CancellationTokenSource();
        Task? faultWatcher = null;
        CaptureInfo? captureInfo = null;
        var activeCaptureSource = captureSource;

        void BeginTimeline()
        {
            var canvasW = script.Header.CanvasWidth > 0 ? script.Header.CanvasWidth : ctx.CaptureBounds.Width;
            var canvasH = script.Header.CanvasHeight > 0 ? script.Header.CanvasHeight : ctx.CaptureBounds.Height;
            ctx.BeginTimeline(new TakeBeginEvent { T = 0.0, Canvas = [canvasW, canvasH], Fps = fps });
        }

        void Fail(TakeStatus failStatus, string code, string message, SourceSpan? span = null, bool logged = false)
        {
            status = failStatus;
            failureMessage = message;
            failureCode = code;
            failureSpan = span;
            if (!logged) ctx.LogLine($"error {code}: {message}");
            BeginTimeline();
            ctx.Emit(new ErrorEvent
            {
                T = clock.Now,
                Src = span is { } sp ? $"{sp.Start.Line}:{sp.Start.Column}" : null,
                Code = code,
                Message = message,
            });
        }

        try
        {
            // 1. Launch or attach declared targets, place them, and wait for `ready when`
            options.OnPhase?.Invoke(RunPhases.Launching);
            foreach (var target in script.Targets)
            {
                var winInfo = await windowController.LaunchOrAttachAsync(target, ctx.ResolveRuntimeVariable, ct).ConfigureAwait(false);
                if (target.Launch is not null && !target.Attach) launchedTargets.Add(target);
                if (target.Place is { } place)
                {
                    var placedBounds = await windowController.PlaceAsync(target.Name, place.Monitor, place.At, place.Size, ct).ConfigureAwait(false);
                    winInfo = winInfo with { Bounds = placedBounds };
                }
                if (target.Ready is { } readyCond) await TargetReadiness.WaitAsync(target, readyCond, ctx, ct).ConfigureAwait(false);
                targetMetas.Add(new TargetMetadata(target.Name, winInfo.ExePath, winInfo.FileVersion, winInfo.Pid,
                    winInfo.Title, winInfo.ClassName, winInfo.Bounds.ToArray(), winInfo.Dpi));
            }

            // The recorded window starts in front, before t0: presses need it on top (and are checked again before
            // each one), and raising it later would cost a repaint right where the take begins. Best effort only.
            if (ctx.CaptureTargetName is { } front && windowController.GetWindowState(front) is not null)
            {
                try
                {
                    await windowController.FocusAsync(front, ct).ConfigureAwait(false);
                }
                catch (RunnerException ex) when (ex.Code == "STG2203")
                {
                    ctx.LogLine($"could not bring `{front}` to the front before recording; presses check again ({ex.Message})");
                }
            }
            options.OnPhase?.Invoke(RunPhases.Ready);

            var capWin = ctx.CaptureTargetName is { } capName ? windowController.GetWindowState(capName) : null;
            if (capWin is not null)
            {
                ctx.CaptureBounds = capWin.Bounds;
                // Refined below with what the capture source itself reports (real monitor, DPI, kind).
                captureInfo = new CaptureInfo("window", capWin.Hwnd, capWin.Title, capWin.ProcessName, capWin.Bounds.ToArray(), Monitor: null);
            }

            // 2. Privacy preflight BEFORE recording (the prompt's wait must not end up in the video), then start
            //    capture, wait for the first frame to set t0, then the lead-in (spec 00 §6.1, spec 02 §4).
            activeCaptureSource = captureSource ?? options.CaptureFactory?.Invoke(takeDir, capWin);
            long? firstFrameQpc = null;
            if (activeCaptureSource is not null)
            {
                if (options.ConfirmPreflight is not null)
                {
                    options.OnPhase?.Invoke(RunPhases.Preflight);
                    if (await activeCaptureSource.CapturePreflightAsync(ct).ConfigureAwait(false) is { } preflightPath
                        && !options.ConfirmPreflight(preflightPath))
                    {
                        throw new RunAbortedException(AbortReason.UserCancelled, $"Aborted after preflight snapshot inspection: {preflightPath}");
                    }
                }

                var firstFrame = await activeCaptureSource.StartAndWaitFirstFrameAsync(ct).ConfigureAwait(false);
                firstFrameQpc = firstFrame.QpcTimestamp;
                ctx.CaptureBounds = activeCaptureSource.CaptureBounds;
                ctx.Capture = activeCaptureSource;
                captureInfo = activeCaptureSource.Describe() ?? captureInfo;
                faultWatcher = WatchCaptureAsync(activeCaptureSource, captureFaultCts, watcherStop.Token);
                options.OnPhase?.Invoke(RunPhases.Recording);
            }

            clock.Start(firstFrameQpc);
            BeginTimeline();

            if (options.LeadInSeconds > 0) await clock.DelayAsync(options.LeadInSeconds, ct).ConfigureAwait(false);

            // 3. Run the scheduled plan
            options.OnPhase?.Invoke(RunPhases.Running);
            await new Scheduler(ctx).RunPlanAsync(plan, ct, options.FromCheckpoint).ConfigureAwait(false);
        }
        catch (RunAbortedException ex)
        {
            ctx.LogLine($"aborted ({ex.Reason}): {ex.Message}");
            Fail(TakeStatus.Aborted, "STG2299", ex.Message, logged: true);
        }
        catch (OperationCanceledException) when (captureFaultCts.IsCancellationRequested)
        {
            Fail(TakeStatus.Failed, "STG2402", $"capture failed: {activeCaptureSource?.Fault?.Message}");
        }
        catch (OperationCanceledException)
        {
            var message = ctx.Safety.AbortMessage
                          ?? (externalCt.IsCancellationRequested ? "run cancelled by the caller" : "run cancelled");
            ctx.LogLine($"cancelled: {message}");
            Fail(TakeStatus.Aborted, "STG2299", message, logged: true);
        }
        catch (RunnerException ex)
        {
            Fail(TakeStatus.Failed, ex.Code, ex.Message, ex.Span);
        }
        catch (Exception ex)
        {
            Fail(TakeStatus.Failed, "STG2200", ex.Message);
        }
        finally
        {
            options.OnPhase?.Invoke(RunPhases.Stopping);
            BeginTimeline();
            await CleanupAsync(ctx, activeCaptureSource, faultWatcher, watcherStop, launchedTargets, failed =>
            {
                if (status != TakeStatus.Complete) return;
                status = TakeStatus.Failed;
                failureMessage = failed;
                failureCode = "STG2402";
            }).ConfigureAwait(false);
            ctx.Emit(new TakeEndEvent { T = clock.Now, Status = status });
            eventWriter?.Flush();
        }

        var finalManifest = initialManifest with
        {
            Status = status,
            Clock = new ClockInfo("qpc", clock.Frequency, clock.T0Qpc),
            Video = activeCaptureSource?.CompletedVideo,
            Capture = captureInfo,
            Targets = targetMetas,
            Duration = Math.Round(clock.Now, 4),
            Seed = ctx.Seed,
            Warnings = ctx.Events.OfType<WarningEvent>().Select(w => $"{w.Code}: {w.Message}").ToList(),
        };

        if (options.WriteTakeFiles)
        {
            TakeIo.WriteManifest(manifestPath, finalManifest);
            TakeIo.WriteResolved(Path.Combine(takeDir, "resolved.json"), ctx.ResolvedTargets);
            await File.WriteAllLinesAsync(Path.Combine(takeDir, "run.log"), ctx.RunLog, Utf8NoBom, CancellationToken.None).ConfigureAwait(false);
        }

        return new RunResult(status, takeDir, finalManifest, ctx.Events, ctx.ResolvedTargets, failureMessage, failureCode, failureSpan);
    }

    /// <summary>
    /// Guaranteed cleanup on every exit path (spec 00 §6.2, spec 02 §5.5): release held inputs, stop the capture,
    /// close what this run launched. Each step is isolated so one failure can never skip the ones after it.
    /// </summary>
    async Task CleanupAsync(
        RunnerExecutionContext ctx,
        ICaptureSource? activeCaptureSource,
        Task? faultWatcher,
        CancellationTokenSource watcherStop,
        List<TargetDecl> launchedTargets,
        Action<string> onCaptureFailed)
    {
        try { await ctx.StopTrackersAsync().ConfigureAwait(false); }
        catch (Exception ex) { ctx.LogLine($"warning: stopping trackers failed: {ex.Message}"); }
        ctx.Safety.ReleaseAllInputs();

        await watcherStop.CancelAsync().ConfigureAwait(false);
        if (faultWatcher is not null) await faultWatcher.ConfigureAwait(false);
        if (activeCaptureSource is not null)
        {
            try
            {
                await activeCaptureSource.StopAsync(CancellationToken.None).ConfigureAwait(false);
                if (activeCaptureSource.Fault is { } lateFault) throw lateFault;
            }
            catch (Exception ex)
            {
                // A capture that fails while stopping lost frames: the take must not claim to be complete.
                var message = $"capture failed: {ex.Message}";
                ctx.LogLine("error STG2402: " + message);
                ctx.Emit(new ErrorEvent { T = clock.Now, Code = "STG2402", Message = message });
                onCaptureFailed(message);
            }
            foreach (var (code, message) in activeCaptureSource.CaptureWarnings)
            {
                ctx.Emit(new WarningEvent { T = clock.Now, Code = code, Message = message });
            }
            if (activeCaptureSource.DroppedFrames > 0)
            {
                ctx.Emit(new CaptureDropEvent { T = clock.Now, Count = activeCaptureSource.DroppedFrames });
            }
            if (captureSource is null)
            {
                try { await activeCaptureSource.DisposeAsync().ConfigureAwait(false); }
                catch (Exception ex) { ctx.LogLine($"warning: disposing capture failed: {ex.Message}"); }
            }
        }

        // Close only targets that were launched by this run and have close on finish (spec 02 §5.1)
        foreach (var launched in launchedTargets.Where(t => t.CloseOnFinish))
        {
            try { await windowController.CloseAsync(launched.Name, force: false, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception ex) { ctx.LogLine($"warning: closing `{launched.Name}` failed: {ex.Message}"); }
        }
    }

    /// <summary>Stops the run as soon as the capture reports a fault, instead of driving the app with nothing recording.</summary>
    static async Task WatchCaptureAsync(ICaptureSource source, CancellationTokenSource onFault, CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                if (source.Fault is not null)
                {
                    await onFault.CancelAsync().ConfigureAwait(false);
                    return;
                }
                await Task.Delay(50, stop).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    static string ComputeSha256Hex(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
