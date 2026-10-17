using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Semantics;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Safety;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Stagecraft.Timeline.Serialization;

namespace Stagecraft.Runner.Execution;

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
}

public sealed record RunResult(
    TakeStatus Status,
    string TakeDirectory,
    TakeManifest Manifest,
    IReadOnlyList<TakeEvent> Events,
    IReadOnlyList<ResolvedTargetRecord> ResolvedTargets,
    string? FailureMessage = null,
    string? FailureCode = null);

/// <summary>
/// Coordinates a complete script run or rehearsal: target startup/ready-wait, capture &amp; clock t0,
/// scheduler execution, guaranteed safety cleanup, and writing <c>take.json</c>, <c>events.jsonl</c>,
/// <c>resolved.json</c>, <c>script.stage</c> and <c>run.log</c> (spec 02 §3, §4, §6).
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
        var folderName = TakeFolderNaming.FormatFolderName(nowUtc, script.Path, options.Label);
        var takeDir = Path.GetFullPath(Path.Combine(outRoot, folderName));
        var runId = Guid.NewGuid().ToString("N")[..8];

        if (options.WriteTakeFiles)
        {
            Directory.CreateDirectory(takeDir);
            await File.WriteAllTextAsync(Path.Combine(takeDir, "script.stage"), rawScriptText, Utf8NoBom, ct).ConfigureAwait(false);
        }

        var eventLogPath = Path.Combine(takeDir, "events.jsonl");
        var manifestPath = Path.Combine(takeDir, "take.json");
        var resolvedPath = Path.Combine(takeDir, "resolved.json");
        var runLogPath = Path.Combine(takeDir, "run.log");

        using var eventWriter = options.WriteTakeFiles ? EventLogWriter.CreateFile(eventLogPath) : null;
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
            runId: runId);

        using var safetyHandle = options.AttachSafety?.Invoke(ctx.Safety);
        using var captureFaultCts = new CancellationTokenSource();
        using var runCts = CancellationTokenSource.CreateLinkedTokenSource(ct, ctx.Safety.CancellationToken, captureFaultCts.Token);
        ct = runCts.Token;

        if (options.SpeedOverride is { } spd && spd > 0) ctx.Speed = spd;
        if (options.SeedOverride is { } sd) ctx.Seed = sd;

        var fps = options.FpsOverride ?? script.Header.Fps;
        var sha256 = ComputeSha256Hex(rawScriptText);
        var scriptFileName = Path.GetFileName(script.Path);
        var targetMetas = new List<TargetMetadata>();
        var launchedTargets = new List<TargetDecl>();

        var initialManifest = new TakeManifest
        {
            StagecraftVersion = options.StagecraftVersion,
            CreatedUtc = nowUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            Status = TakeStatus.Recording,
            Script = new ScriptRef(scriptFileName, sha256, "script.stage"),
            Clock = new ClockInfo("qpc", clock.Frequency, clock.T0Qpc),
            Seed = ctx.Seed,
        };

        if (options.WriteTakeFiles)
        {
            TakeIo.WriteManifest(manifestPath, initialManifest);
        }

        var status = TakeStatus.Complete;
        string? failureMessage = null;
        string? failureCode = null;
        using var watcherStop = new CancellationTokenSource();
        Task? faultWatcher = null;
        CaptureInfo? captureInfo = null;
        ICaptureSource? activeCaptureSource = captureSource;

        try
        {
            // 1. Launch or attach declared targets, place them, and wait for `ready when`
            foreach (var target in script.Targets)
            {
                var winInfo = await windowController.LaunchOrAttachAsync(target, ctx.ResolveRuntimeVariable, ct).ConfigureAwait(false);
                if (target.Launch is not null && !target.Attach)
                {
                    launchedTargets.Add(target);
                }
                if (target.Place is { } place)
                {
                    var placedBounds = await windowController.PlaceAsync(target.Name, place.Monitor, place.At, place.Size, ct).ConfigureAwait(false);
                    winInfo = winInfo with { Bounds = placedBounds };
                }
                if (target.Ready is { } readyCond)
                {
                    await WaitForTargetReadyAsync(target, readyCond, ctx, ct).ConfigureAwait(false);
                }
                targetMetas.Add(new TargetMetadata(target.Name, winInfo.ExePath, winInfo.FileVersion, winInfo.Pid));
            }

            // Determine capture bounds from declared capture target
            var capTargetName = script.Capture?.TargetName ?? script.Targets.FirstOrDefault()?.Name;
            var capWin = capTargetName is not null ? windowController.GetWindowState(capTargetName) : null;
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
                if (options.ConfirmPreflight is not null
                    && await activeCaptureSource.CapturePreflightAsync(ct).ConfigureAwait(false) is { } preflightPath
                    && !options.ConfirmPreflight(preflightPath))
                {
                    throw new RunAbortedException(AbortReason.UserCancelled, $"Aborted after preflight snapshot inspection: {preflightPath}");
                }

                var firstFrame = await activeCaptureSource.StartAndWaitFirstFrameAsync(ct).ConfigureAwait(false);
                firstFrameQpc = firstFrame.QpcTimestamp;
                ctx.CaptureBounds = activeCaptureSource.CaptureBounds;
                captureInfo = activeCaptureSource.Describe() ?? captureInfo;
                faultWatcher = WatchCaptureAsync(activeCaptureSource, captureFaultCts, watcherStop.Token);
            }

            clock.Start(firstFrameQpc);

            var canvasW = script.Header.CanvasWidth > 0 ? script.Header.CanvasWidth : ctx.CaptureBounds.Width;
            var canvasH = script.Header.CanvasHeight > 0 ? script.Header.CanvasHeight : ctx.CaptureBounds.Height;
            ctx.Emit(new TakeBeginEvent
            {
                T = 0.0,
                Canvas = [canvasW, canvasH],
                Fps = fps,
            });

            if (options.LeadInSeconds > 0)
            {
                await clock.DelayAsync(options.LeadInSeconds, ct).ConfigureAwait(false);
            }

            // 3. Run the scheduled plan
            var scheduler = new Scheduler(ctx);
            await scheduler.RunPlanAsync(plan, ct, options.FromCheckpoint).ConfigureAwait(false);
        }
        catch (RunAbortedException ex)
        {
            status = TakeStatus.Aborted;
            failureMessage = ex.Message;
            ctx.LogLine($"aborted ({ex.Reason}): {ex.Message}");
            ctx.Emit(new ErrorEvent
            {
                T = clock.Now,
                Code = "STG2299",
                Message = ex.Message,
            });
        }
        catch (OperationCanceledException) when (captureFaultCts.IsCancellationRequested)
        {
            status = TakeStatus.Failed;
            failureMessage = $"capture failed: {activeCaptureSource?.Fault?.Message}";
            failureCode = "STG2402";
            ctx.LogLine("error STG2402: " + failureMessage);
            ctx.Emit(new ErrorEvent { T = clock.Now, Code = "STG2402", Message = failureMessage });
        }
        catch (OperationCanceledException ex)
        {
            status = TakeStatus.Aborted;
            failureMessage = ctx.Safety.AbortMessage ?? ex.Message;
            ctx.LogLine($"cancelled: {failureMessage}");
            if (ctx.Safety.AbortReason != AbortReason.None)
            {
                ctx.Emit(new ErrorEvent { T = clock.Now, Code = "STG2299", Message = failureMessage });
            }
        }
        catch (RunnerException ex)
        {
            status = TakeStatus.Failed;
            failureMessage = ex.Message;
            failureCode = ex.Code;
            ctx.LogLine($"error {ex.Code}: {ex.Message}");
            ctx.Emit(new ErrorEvent
            {
                T = clock.Now,
                Src = ex.Span is { } sp ? $"{sp.Start.Line}:{sp.Start.Column}" : null,
                Code = ex.Code,
                Message = ex.Message,
            });
        }
        catch (Exception ex)
        {
            status = TakeStatus.Failed;
            failureMessage = ex.Message;
            ctx.LogLine($"error STG2200: {ex.Message}");
            ctx.Emit(new ErrorEvent
            {
                T = clock.Now,
                Code = "STG2200",
                Message = ex.Message,
            });
        }
        finally
        {
            // 4. Guaranteed safety cleanup: release all held buttons and keys in every exit path (spec 00 §6.2, spec 02 §5.5).
            // Each step is isolated so one failure can never skip the ones after it.
            try { await ctx.StopTrackersAsync().ConfigureAwait(false); }
            catch (Exception ex) { ctx.LogLine($"warning: stopping trackers failed: {ex.Message}"); }
            ctx.Safety.ReleaseAllInputs(
                onButtonReleased: (btn, pos) =>
                {
                    var cap = ctx.ToCapturePoint(pos);
                    ctx.Emit(new PointerUpEvent
                    {
                        T = clock.Now,
                        Button = VirtualKeyMap.ButtonName(btn),
                        X = cap.X,
                        Y = cap.Y,
                        Sx = pos.X,
                        Sy = pos.Y,
                    });
                },
                onKeyReleased: (key, vk) =>
                {
                    ctx.Emit(new KeyUpEvent
                    {
                        T = clock.Now,
                        Key = key,
                        Vk = vk,
                        Display = KeyNames.Display(key),
                    });
                });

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
                    if (status == TakeStatus.Complete)
                    {
                        status = TakeStatus.Failed;
                        failureMessage = message;
                        failureCode = "STG2402";
                    }
                }
                foreach (var (code, message) in activeCaptureSource.CaptureWarnings)
                {
                    ctx.Emit(new WarningEvent
                    {
                        T = clock.Now,
                        Code = code,
                        Message = message,
                    });
                }
                if (activeCaptureSource.DroppedFrames > 0)
                {
                    ctx.Emit(new CaptureDropEvent
                    {
                        T = clock.Now,
                        Count = activeCaptureSource.DroppedFrames,
                    });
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

            ctx.Emit(new TakeEndEvent
            {
                T = clock.Now,
                Status = status,
            });

            eventWriter?.Flush();
        }

        var warnings = ctx.Events.OfType<WarningEvent>().Select(w => $"{w.Code}: {w.Message}").ToList();
        var finalManifest = initialManifest with
        {
            Status = status,
            Clock = new ClockInfo("qpc", clock.Frequency, clock.T0Qpc),
            Video = activeCaptureSource?.CompletedVideo,
            Capture = captureInfo,
            Targets = targetMetas,
            Duration = Math.Round(clock.Now, 4),
            Seed = ctx.Seed,
            Warnings = warnings,
        };

        if (options.WriteTakeFiles)
        {
            TakeIo.WriteManifest(manifestPath, finalManifest);
            TakeIo.WriteResolved(resolvedPath, ctx.ResolvedTargets);
            await File.WriteAllLinesAsync(runLogPath, ctx.RunLog, Utf8NoBom, CancellationToken.None).ConfigureAwait(false);
        }

        return new RunResult(status, takeDir, finalManifest, ctx.Events, ctx.ResolvedTargets, failureMessage, failureCode);
    }

    static async Task WaitForTargetReadyAsync(TargetDecl target, Condition readyCond, RunnerExecutionContext ctx, CancellationToken ct)
    {
        // Before t0 the take clock reads 0, so timeouts use the monotonic Elapsed time.
        var deadline = ctx.Clock.Elapsed + target.ReadyTimeout;
        var winState = ctx.WindowController.GetWindowState(target.Name);
        var rctx = new ResolveContext(
            "ready",
            target.Name,
            target.ReadyTimeout,
            winState?.Bounds ?? ctx.CaptureBounds,
            winState?.Dpi ?? 96,
            ctx.Input.GetCursorPosition(),
            ctx.Script.Markers,
            ctx.ResolveRuntimeVariable,
            RunnerExecutionContext.ParseHwnd(winState?.Hwnd),
            target);

        while (true)
        {
            if (await ctx.ConditionProbe.EvaluateAsync(readyCond, rctx, ct).ConfigureAwait(false))
            {
                return;
            }
            if (ctx.Clock.Elapsed >= deadline - 1e-9)
            {
                throw new RunnerException("STG2103", $"Target `{target.Name}` was not ready within {target.ReadyTimeout:0.0}s", target.Span);
            }
            await ctx.Clock.DelayAsync(0.05, ct).ConfigureAwait(false);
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

    static string ComputeSha256Hex(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexStringLower(hash);
    }
}
