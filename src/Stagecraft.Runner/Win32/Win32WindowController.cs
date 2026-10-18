using System.Globalization;
using System.Text.RegularExpressions;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Text;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Win32;

/// <summary>
/// Win32 implementation of <see cref="IWindowController"/>: launches or attaches target apps, enforces UIPI checks,
/// places windows with DWM extended-frame shadow compensation, forces foreground activation, and tears down only
/// processes launched by this run (spec 02 §5.1, §5.3).
/// </summary>
public sealed class Win32WindowController(IWindowInterop? interop = null, ITakeClock? clock = null) : IWindowController
{
    readonly IWindowInterop api = interop ?? new Win32WindowInterop();
    readonly ITakeClock timer = clock ?? new QpcTakeClock();
    readonly Dictionary<string, ManagedTarget> targets = new(StringComparer.Ordinal);

    sealed record ManagedTarget(
        string Name,
        nint Hwnd,
        int Pid,
        int? RootLaunchedPid,
        bool WasLaunchedByUs,
        WindowStateInfo State,
        SourceSpan? Span);

    public async Task<WindowStateInfo> LaunchOrAttachAsync(TargetDecl target, Func<string, string?> interpolate, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(interpolate);

        int? launchedRootPid = null;
        var launchedByUs = false;

        if (target.Launch is not null && !target.Attach)
        {
            var exe = target.Launch.Render(interpolate);
            var args = target.Args?.Render(interpolate);
            var cwd = target.Cwd?.Render(interpolate);
            var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var assign in target.Env)
            {
                env[assign.Name] = assign.Value.Render(interpolate);
            }
            launchedRootPid = api.StartProcess(exe, args, cwd, env);
            launchedByUs = true;
        }

        var timeout = target.ReadyTimeout > 0 ? target.ReadyTimeout : 20.0;
        var deadline = timer.Elapsed + timeout;

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var pidSet = launchedRootPid is { } rpid ? api.GetProcessTreePids(rpid) : null;
            var candidates = api.EnumTopLevelWindows()
                .Where(w => MatchesWindow(w, target.Window, pidSet, interpolate))
                .ToList();

            if (target.Attach)
            {
                if (candidates.Count == 0)
                {
                    throw new RunnerException(
                        "STG2104",
                        $"No running window matched target `{target.Name}` ({DescribeWindowMatch(target.Window, interpolate)})",
                        target.Span);
                }
                if (candidates.Count > 1)
                {
                    var list = string.Join(", ", candidates.Select(c => $"\"{c.Title}\" (0x{c.Hwnd:X})"));
                    throw new RunnerException(
                        "STG2105",
                        $"Ambiguous `attach` for target `{target.Name}` matched {candidates.Count} windows: {list}",
                        target.Span);
                }
                return RegisterTarget(target.Name, candidates[0], launchedRootPid: null, launchedByUs: false, target.Span);
            }

            if (candidates.Count > 0)
            {
                return RegisterTarget(target.Name, candidates[0], launchedRootPid, launchedByUs, target.Span);
            }

            if (timer.Elapsed >= deadline - 1e-9)
            {
                throw new RunnerException(
                    "STG2104",
                    $"Window for target `{target.Name}` did not appear within {timeout:0.0}s",
                    target.Span);
            }

            await timer.DelayAsync(0.05, ct).ConfigureAwait(false);
        }
    }

    public async Task<WindowStateInfo> LaunchMidScriptAsync(string name, string exePath, string? args, string? cwd, IReadOnlyDictionary<string, string> env, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(exePath);
        ArgumentNullException.ThrowIfNull(env);

        var rootPid = api.StartProcess(exePath, args, cwd, env);
        var deadline = timer.Elapsed + 20.0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var pids = api.GetProcessTreePids(rootPid);
            var win = api.EnumTopLevelWindows().FirstOrDefault(w => pids.Contains(w.Pid) && !string.IsNullOrWhiteSpace(w.Title));
            if (win is not null)
            {
                return RegisterTarget(name, win, rootPid, launchedByUs: true, span: null);
            }
            if (timer.Elapsed >= deadline - 1e-9)
            {
                throw new RunnerException("STG2104", $"Launched process `{exePath}` for target `{name}` did not create a window within 20s");
            }
            await timer.DelayAsync(0.05, ct).ConfigureAwait(false);
        }
    }

    public PointerHit HitTest(PixelPoint screenPoint)
    {
        if (targets.Count == 0) return PointerHit.Unknown;
        var (root, pid) = api.RootWindowAtPoint(screenPoint);
        if (root == 0 && pid == 0) return PointerHit.Unknown;
        foreach (var t in targets.Values)
        {
            // The target's own window, or any window of its process tree (menus, popups, dialogs it opened).
            if (t.Hwnd == root || t.Pid == pid) return new PointerHit(true, t.Name, null);
            if (t.RootLaunchedPid is { } launched && api.GetProcessTreePids(launched).Contains(pid)) return new PointerHit(true, t.Name, null);
        }
        return new PointerHit(true, null, api.ProcessNameOf(pid) ?? "another program");
    }

    public async Task FocusAsync(string targetName, CancellationToken ct = default)
    {
        var t = GetManagedOrThrow(targetName);
        if (api.IsMinimized(t.Hwnd))
        {
            api.ShowWindow(t.Hwnd, WindowShowCommand.Restore);
        }

        if (api.TryForceForeground(t.Hwnd) && api.GetForegroundWindow() == t.Hwnd)
        {
            return;
        }

        await timer.DelayAsync(0.025, ct).ConfigureAwait(false);
        if (api.TryForceForeground(t.Hwnd) && api.GetForegroundWindow() == t.Hwnd)
        {
            return;
        }

        throw new RunnerException(
            "STG2203",
            $"Windows refused to focus \"{targetName}\" (foreground lock). Click the window once, then retry.",
            t.Span);
    }

    public Task MaximizeAsync(string targetName, CancellationToken ct = default)
    {
        var t = GetManagedOrThrow(targetName);
        api.ShowWindow(t.Hwnd, WindowShowCommand.Maximize);
        RefreshBounds(t);
        return Task.CompletedTask;
    }

    public Task RestoreAsync(string targetName, CancellationToken ct = default)
    {
        var t = GetManagedOrThrow(targetName);
        api.ShowWindow(t.Hwnd, WindowShowCommand.Restore);
        RefreshBounds(t);
        return Task.CompletedTask;
    }

    public Task MinimizeAsync(string targetName, CancellationToken ct = default)
    {
        var t = GetManagedOrThrow(targetName);
        api.ShowWindow(t.Hwnd, WindowShowCommand.Minimize);
        return Task.CompletedTask;
    }

    public async Task<PixelRect> PlaceAsync(string targetName, MonitorRef? monitor, WindowPointTarget? at, (int W, int H)? size, CancellationToken ct = default)
    {
        var t = GetManagedOrThrow(targetName);
        if (api.IsMinimized(t.Hwnd) || api.IsMaximized(t.Hwnd))
        {
            api.ShowWindow(t.Hwnd, WindowShowCommand.Restore);
        }

        var mon = ResolveMonitor(monitor);
        var currentExt = api.GetExtendedFrameBounds(t.Hwnd);
        var dpi = api.GetWindowDpi(t.Hwnd);

        var desiredW = size?.W ?? currentExt.Width;
        var desiredH = size?.H ?? currentExt.Height;
        var desiredX = at is not null
            ? mon.WorkArea.X + EvalCoord(at.X, mon.WorkArea.Width, dpi)
            : currentExt.X;
        var desiredY = at is not null
            ? mon.WorkArea.Y + EvalCoord(at.Y, mon.WorkArea.Height, dpi)
            : currentExt.Y;

        var desiredExt = new PixelRect(desiredX, desiredY, desiredW, desiredH);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var outer = api.GetWindowRect(t.Hwnd);
            var ext = api.GetExtendedFrameBounds(t.Hwnd);
            var marginLeft = ext.X - outer.X;
            var marginTop = ext.Y - outer.Y;
            var marginRight = outer.Right - ext.Right;
            var marginBottom = outer.Bottom - ext.Bottom;

            var targetOuter = new PixelRect(
                desiredExt.X - marginLeft,
                desiredExt.Y - marginTop,
                desiredExt.Width + marginLeft + marginRight,
                desiredExt.Height + marginTop + marginBottom);

            api.SetWindowPos(t.Hwnd, targetOuter);

            var verified = api.GetExtendedFrameBounds(t.Hwnd);
            if (Math.Abs(verified.X - desiredExt.X) <= 2
                && Math.Abs(verified.Y - desiredExt.Y) <= 2
                && Math.Abs(verified.Width - desiredExt.Width) <= 2
                && Math.Abs(verified.Height - desiredExt.Height) <= 2)
            {
                UpdateStateBounds(t, verified, dpi);
                return verified;
            }

            await timer.DelayAsync(0.02, ct).ConfigureAwait(false);
        }

        var finalExt = api.GetExtendedFrameBounds(t.Hwnd);
        UpdateStateBounds(t, finalExt, dpi);
        return finalExt;
    }

    public Task CloseAsync(string targetName, bool force, CancellationToken ct = default)
    {
        if (!targets.TryGetValue(targetName, out var t)) return Task.CompletedTask;

        // Spec 02 §5.1: never touch a process this run did not start. An attached window belongs to the user,
        // so `close` (with or without `force`) must not close or kill it.
        if (!t.WasLaunchedByUs)
        {
            throw new RunnerException(
                "STG2207",
                $"`{targetName}` was attached, not launched by this run; Stagecraft only closes windows it started",
                t.Span);
        }

        api.PostCloseMessage(t.Hwnd);
        var killPid = t.RootLaunchedPid ?? t.Pid;
        if (force || !api.WaitForProcessExit(killPid, timeoutMs: 3000))
        {
            api.KillProcessTree(killPid);
        }
        return Task.CompletedTask;
    }

    public WindowStateInfo? GetWindowState(string targetName) =>
        targets.TryGetValue(targetName, out var t) ? t.State : null;

    public IReadOnlyList<string> GetTopLevelWindowTitles() =>
        [.. api.EnumTopLevelWindows().Select(w => w.Title).Where(t => !string.IsNullOrWhiteSpace(t))];

    public bool IsForeground(string targetName) =>
        targets.TryGetValue(targetName, out var t) && api.GetForegroundWindow() == t.Hwnd;

    WindowStateInfo RegisterTarget(string name, TopLevelWindowRecord win, int? launchedRootPid, bool launchedByUs, SourceSpan? span)
    {
        if (!api.IsCurrentProcessElevated() && api.IsProcessElevated(win.Pid))
        {
            throw new RunnerException(
                "STG2204",
                $"Target `{name}` (PID {win.Pid}) is running elevated (Administrator), while Stagecraft is not. Windows UIPI blocks input injection into elevated windows.",
                span);
        }

        var state = new WindowStateInfo(
            name,
            $"0x{win.Hwnd:X}",
            win.Title,
            win.ProcessName,
            win.ExePath,
            win.FileVersion,
            win.Pid,
            win.ExtendedBounds,
            win.Dpi,
            win.ClassName);

        targets[name] = new ManagedTarget(name, win.Hwnd, win.Pid, launchedRootPid, launchedByUs, state, span);
        return state;
    }

    ManagedTarget GetManagedOrThrow(string name) =>
        targets.TryGetValue(name, out var t)
            ? t
            : throw new RunnerException("STG2104", $"Target `{name}` has not been launched or attached");

    void RefreshBounds(ManagedTarget t)
    {
        var ext = api.GetExtendedFrameBounds(t.Hwnd);
        var dpi = api.GetWindowDpi(t.Hwnd);
        UpdateStateBounds(t, ext, dpi);
    }

    void UpdateStateBounds(ManagedTarget t, PixelRect bounds, int dpi)
    {
        targets[t.Name] = t with { State = t.State with { Bounds = bounds, Dpi = dpi } };
    }

    MonitorDescriptor ResolveMonitor(MonitorRef? monitorRef)
    {
        var monitors = api.GetMonitors();
        if (monitors.Count == 0)
        {
            throw new RunnerException("STG2109", "No display monitors were found to place the window on.");
        }
        if (monitorRef is null || monitorRef.Primary)
        {
            return monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
        }
        if (monitorRef.Index is { } idx)
        {
            return monitors.FirstOrDefault(m => m.Index == idx) ?? throw MonitorNotFound($"monitor {idx}", monitors);
        }
        if (!string.IsNullOrEmpty(monitorRef.Device))
        {
            return monitors.FirstOrDefault(m => string.Equals(m.Device, monitorRef.Device, StringComparison.OrdinalIgnoreCase))
                   ?? throw MonitorNotFound($"monitor \"{monitorRef.Device}\"", monitors);
        }
        return monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
    }

    // Placing a window on a different monitor than the script asked for would record the wrong screen.
    static RunnerException MonitorNotFound(string what, IReadOnlyList<MonitorDescriptor> monitors) =>
        new("STG2109", $"{what} does not exist; available: " + string.Join(", ", monitors.Select(m =>
            $"monitor {m.Index} {m.Device}{(m.IsPrimary ? " (primary)" : "")} {m.Bounds.Width}x{m.Bounds.Height}")));

    static bool MatchesWindow(TopLevelWindowRecord w, WindowMatch? match, IReadOnlySet<int>? allowedPids, Func<string, string?> interpolate)
    {
        if (allowedPids is not null && !allowedPids.Contains(w.Pid)) return false;
        if (match is null) return !string.IsNullOrWhiteSpace(w.Title);

        if (match.Process is { } proc && !string.IsNullOrEmpty(proc))
        {
            var expected = proc.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? proc : proc + ".exe";
            if (!string.Equals(w.ProcessName, expected, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(Path.GetFileNameWithoutExtension(w.ProcessName), Path.GetFileNameWithoutExtension(proc), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (match.ClassName is { } cls && !string.IsNullOrEmpty(cls))
        {
            if (!string.Equals(w.ClassName, cls, StringComparison.Ordinal)) return false;
        }

        if (match.Title is { } titleMatch)
        {
            var pattern = titleMatch.Text.Render(interpolate);
            if (titleMatch.IsRegex)
            {
                if (!Regex.IsMatch(w.Title, pattern, RegexOptions.CultureInvariant)) return false;
            }
            else
            {
                if (!string.Equals(w.Title, pattern, StringComparison.Ordinal)) return false;
            }
        }

        return true;
    }

    static string DescribeWindowMatch(WindowMatch? match, Func<string, string?> interpolate)
    {
        if (match is null) return "any visible window";
        var parts = new List<string>();
        if (match.Title is { } t) parts.Add($"title {(t.IsRegex ? "~" : "=")} \"{t.Text.Render(interpolate)}\"");
        if (match.Process is { } p) parts.Add($"process \"{p}\"");
        if (match.ClassName is { } c) parts.Add($"class \"{c}\"");
        return string.Join(" ", parts);
    }

    static int EvalCoord(Coord c, int span, int dpi) => c.Unit switch
    {
        CoordUnit.Percent => (int)Math.Round(span * (c.Value / 100.0)),
        CoordUnit.Dp => (int)Math.Round(c.Value * (dpi / 96.0)),
        _ => (int)Math.Round(c.Value),
    };
}
