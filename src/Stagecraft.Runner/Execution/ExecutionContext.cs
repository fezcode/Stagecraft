using System.Globalization;
using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Safety;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Runner.Execution;

public sealed class RunnerException(string code, string message, SourceSpan? span = null) : Exception(message)
{
    public string Code { get; } = code;
    public SourceSpan? Span { get; } = span;
}

/// <summary>Shared execution context for a single run, holding runtime settings, services, and logged events.</summary>
public sealed class RunnerExecutionContext : IDisposable
{
    readonly Lock sync = new();
    readonly List<TakeEvent> events = [];
    readonly List<ResolvedTargetRecord> resolvedTargets = [];
    readonly List<string> runLog = [];
    readonly List<(CancellationTokenSource Cts, Task Task, string Scope)> activeTrackers = [];
    int stepCounter;

    public RunnerExecutionContext(
        BoundScript script,
        ITakeClock clock,
        IInputDriver inputDriver,
        ITargetResolver targetResolver,
        IWindowController windowController,
        IConditionProbe conditionProbe,
        IShellRunner shellRunner,
        PixelRect captureBounds = default,
        Action<TakeEvent>? onEventEmitted = null,
        string? takeDirectory = null,
        string? runId = null)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(inputDriver);
        ArgumentNullException.ThrowIfNull(targetResolver);
        ArgumentNullException.ThrowIfNull(windowController);
        ArgumentNullException.ThrowIfNull(conditionProbe);
        ArgumentNullException.ThrowIfNull(shellRunner);

        Script = script;
        Clock = clock;
        InputTracker = inputDriver as InputStateTracker ?? new InputStateTracker(inputDriver);
        TargetResolver = targetResolver;
        WindowController = windowController;
        ConditionProbe = conditionProbe;
        ShellRunner = shellRunner;
        CaptureBounds = captureBounds.Width > 0 ? captureBounds : new PixelRect(0, 0, 1600, 960);
        OnEventEmitted = onEventEmitted;
        TakeDirectory = takeDirectory ?? Path.Combine(Path.GetTempPath(), "stagecraft-take");
        RunId = runId ?? "0001";
        Speed = script.Header.Speed > 0 ? script.Header.Speed : 1.0;
        Safety = new SafetyMonitor(Clock, InputTracker);

        ApplyInitialSettings(script.Settings);
    }

    public BoundScript Script { get; }
    public ITakeClock Clock { get; }
    public InputStateTracker InputTracker { get; }
    public IInputDriver Input => InputTracker;
    public ITargetResolver TargetResolver { get; }
    public IWindowController WindowController { get; }
    public IConditionProbe ConditionProbe { get; }
    public IShellRunner ShellRunner { get; }
    public InputQueue InputQueue { get; } = new();
    public SafetyMonitor Safety { get; }
    public Action<TakeEvent>? OnEventEmitted { get; }

    public string TakeDirectory { get; }
    public string RunId { get; }
    public PixelRect CaptureBounds { get; set; }
    public double Speed { get; set; }
    public double CurrentSceneStart { get; set; }

    // Runtime settings (spec 01 §7.6)
    public double TargetTimeoutSeconds { get; set; } = 3.0;
    public int SampleRateHz { get; set; } = 240;
    public int Seed { get; set; } = 42;
    public bool KeycastEnabled { get; set; }
    public bool AutoCursor { get; set; } = true;

    public IReadOnlyList<TakeEvent> Events
    {
        get { lock (sync) return [.. events]; }
    }

    public IReadOnlyList<ResolvedTargetRecord> ResolvedTargets
    {
        get { lock (sync) return [.. resolvedTargets]; }
    }

    public IReadOnlyList<string> RunLog
    {
        get { lock (sync) return [.. runLog]; }
    }

    /// <summary>The target whose window is captured (the declared capture target, else the first target).</summary>
    public string? CaptureTargetName => Script.Capture?.TargetName ?? Script.Targets.FirstOrDefault()?.Name;

    public int NextStepIndex() => Interlocked.Increment(ref stepCounter);

    public double ScaleDuration(double authoredSeconds) =>
        Speed > 0 ? authoredSeconds / Speed : authoredSeconds;

    public PixelPoint ToCapturePoint(PixelPoint screenPoint) => CaptureBounds.ToRelative(screenPoint);

    public PixelRect ToCaptureRect(PixelRect screenRect) => CaptureBounds.ToRelative(screenRect);

    public string Interpolate(StringLiteral literal)
    {
        ArgumentNullException.ThrowIfNull(literal);
        return literal.Render(ResolveRuntimeVariable);
    }

    public string? ResolveRuntimeVariable(string name) => name switch
    {
        "take" => TakeDirectory.Replace('\\', '/'),
        "run-id" => RunId,
        "script-dir" => (Path.GetDirectoryName(Path.GetFullPath(Script.Path)) ?? ".").Replace('\\', '/'),
        _ => null,
    };

    public static string FormatSrc(BoundStatement stmt)
    {
        ArgumentNullException.ThrowIfNull(stmt);
        return $"{stmt.Span.Start.Line}:{stmt.Span.Start.Column}";
    }

    public void Emit(TakeEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        lock (sync)
        {
            events.Add(evt);
        }
        OnEventEmitted?.Invoke(evt);
    }

    public void LogLine(string line)
    {
        lock (sync)
        {
            runLog.Add($"[{Clock.Now.ToString("0.000", CultureInfo.InvariantCulture)}s] {line}");
        }
    }

    public ResolveContext CreateResolveContext(BoundStatement stmt, string stepId)
    {
        ArgumentNullException.ThrowIfNull(stmt);
        var targetName = stmt.Values.GetOrDefault<StringLiteral>("in")?.Display
                         ?? Script.Capture?.TargetName
                         ?? Script.Targets.FirstOrDefault()?.Name;
        var winState = targetName is not null ? WindowController.GetWindowState(targetName) : null;
        var targetDecl = targetName is not null
            ? Script.Targets.FirstOrDefault(t => string.Equals(t.Name, targetName, StringComparison.Ordinal))
            : Script.Targets.FirstOrDefault();
        var bounds = winState?.Bounds ?? CaptureBounds;
        var dpi = winState?.Dpi ?? 96;
        var timeout = stmt.Values.Has("timeout") ? stmt.Values.Get<double>("timeout") : TargetTimeoutSeconds;
        var hwnd = ParseHwnd(winState?.Hwnd);

        return new ResolveContext(
            stepId,
            targetName,
            timeout,
            bounds,
            dpi,
            Input.GetCursorPosition(),
            Script.Markers,
            ResolveRuntimeVariable,
            hwnd,
            targetDecl);
    }

    public static nint ParseHwnd(string? hwndText)
    {
        if (string.IsNullOrWhiteSpace(hwndText)) return 0;
        var s = hwndText.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? hwndText[2..] : hwndText;
        return long.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var val) ? (nint)val : 0;
    }

    public async Task<ResolvedTarget> ResolveAndRecordTargetAsync(TargetExpr expr, BoundStatement stmt, string stepId, CancellationToken ct)
    {
        var rctx = CreateResolveContext(stmt, stepId);
        var resolved = await TargetResolver.ResolveAsync(expr, rctx, ct).ConfigureAwait(false);
        var t = Clock.Now;
        var capPt = ToCapturePoint(resolved.ScreenPoint);
        var capRect = resolved.ScreenRect is { } sr ? ToCaptureRect(sr) : (PixelRect?)null;

        Emit(new TargetResolvedEvent
        {
            T = t,
            Step = stepId,
            Src = FormatSrc(stmt),
            Selector = resolved.Description,
            Point = capPt.ToArray(),
            Rect = capRect?.ToArray(),
            Element = resolved.Element,
        });

        lock (sync)
        {
            resolvedTargets.Add(new ResolvedTargetRecord
            {
                Step = stepId,
                Selector = resolved.Description,
                At = t,
                Retries = resolved.Retries,
                Element = resolved.Element,
                RectScreen = resolved.ScreenRect?.ToArray(),
                RectCapture = capRect?.ToArray(),
                Point = capPt.ToArray(),
            });
        }

        return resolved;
    }

    public void ApplySetStatement(BoundStatement stmt)
    {
        ArgumentNullException.ThrowIfNull(stmt);
        if (!stmt.Values.Has("option") || !stmt.Values.Has("value")) return;
        ApplySetting(stmt.Values.Get<string>("option"), stmt.Values.Get<object>("value"));
    }

    void ApplyInitialSettings(IReadOnlyDictionary<string, object> settings)
    {
        foreach (var (k, v) in settings) ApplySetting(k, v);
    }

    void ApplySetting(string option, object value)
    {
        switch (option)
        {
            case "target-timeout" when value is double d:
                TargetTimeoutSeconds = d;
                break;
            case "sample-rate" when value is int sr:
                SampleRateHz = Math.Max(10, sr);
                break;
            case "seed" when value is int sd:
                Seed = sd;
                break;
            case "keycast" when value is bool kc:
                KeycastEnabled = kc;
                break;
            case "auto-cursor" when value is bool ac:
                AutoCursor = ac;
                break;
            case "on-interference" when value is string pol:
                Safety.Policy = pol == "abort" ? InterferencePolicy.Abort : InterferencePolicy.Pause;
                break;
        }
    }

    public void RegisterTracker(CancellationTokenSource cts, Task task, string scope)
    {
        lock (sync)
        {
            activeTrackers.Add((cts, task, scope));
        }
    }

    public async Task StopTrackersAsync(string? scopeFilter = null)
    {
        List<(CancellationTokenSource Cts, Task Task, string Scope)> toStop;
        lock (sync)
        {
            if (scopeFilter is null)
            {
                toStop = [.. activeTrackers];
                activeTrackers.Clear();
            }
            else
            {
                toStop = [.. activeTrackers.Where(t => t.Scope == scopeFilter)];
                activeTrackers.RemoveAll(t => t.Scope == scopeFilter);
            }
        }

        foreach (var (cts, _, _) in toStop)
        {
            await cts.CancelAsync().ConfigureAwait(false);
        }
        foreach (var (_, task, _) in toStop)
        {
            try
            {
                await task.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected when stopping tracker
            }
            catch (Exception ex)
            {
                // A tracker losing its element must never block cleanup or fail the run (spec 02 §5.5).
                var code = ex is RunnerException re ? re.Code : "STG2106";
                LogLine($"warning {code}: tracking stopped: {ex.Message}");
                Emit(new WarningEvent { T = Clock.Now, Code = code, Message = $"tracking stopped: {ex.Message}" });
            }
        }
        foreach (var (cts, _, _) in toStop)
        {
            cts.Dispose();
        }
    }

    public void Dispose()
    {
        InputQueue.Dispose();
        Safety.Dispose();
    }
}
