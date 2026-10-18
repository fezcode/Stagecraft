using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Semantics;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Abstractions;

/// <summary>
/// Who owns the window on top at a screen point: one of the run's targets (<see cref="Target"/>), another program
/// (<see cref="Covering"/>), or unknown when the controller cannot tell (no targets, fakes).
/// </summary>
public sealed record PointerHit(bool Known, string? Target, string? Covering)
{
    public static PointerHit Unknown { get; } = new(false, null, null);
}

public sealed record WindowStateInfo(
    string TargetName,
    string? Hwnd,
    string? Title,
    string? ProcessName,
    string? ExePath,
    string? FileVersion,
    int? Pid,
    PixelRect Bounds,
    int Dpi,
    string? ClassName = null);

/// <summary>Controls target application windows (spec 02 §5.1, §5.3).</summary>
public interface IWindowController
{
    Task<WindowStateInfo> LaunchOrAttachAsync(TargetDecl target, Func<string, string?> interpolate, CancellationToken ct = default);

    Task<WindowStateInfo> LaunchMidScriptAsync(string name, string exePath, string? args, string? cwd, IReadOnlyDictionary<string, string> env, CancellationToken ct = default);

    Task FocusAsync(string targetName, CancellationToken ct = default);

    Task MaximizeAsync(string targetName, CancellationToken ct = default);

    Task RestoreAsync(string targetName, CancellationToken ct = default);

    Task MinimizeAsync(string targetName, CancellationToken ct = default);

    Task<PixelRect> PlaceAsync(string targetName, MonitorRef? monitor, WindowPointTarget? at, (int W, int H)? size, CancellationToken ct = default);

    Task CloseAsync(string targetName, bool force, CancellationToken ct = default);

    WindowStateInfo? GetWindowState(string targetName);

    /// <summary>Titles of the visible top-level windows right now (for <c>window "title" open|closed</c>).</summary>
    IReadOnlyList<string> GetTopLevelWindowTitles() => [];

    /// <summary>True when the target's window is the foreground window (checked before keyboard input, spec 02 §5.3).</summary>
    bool IsForeground(string targetName) => true;

    /// <summary>Which window a press at <paramref name="screenPoint"/> would reach (checked before every press).</summary>
    PointerHit HitTest(PixelPoint screenPoint) => PointerHit.Unknown;
}

/// <summary>Evaluates <see cref="Condition"/> expressions for <c>wait until</c> and <c>ready when</c> (spec 01 §7.5).</summary>
public interface IConditionProbe
{
    Task<bool> EvaluateAsync(Condition condition, ResolveContext context, CancellationToken ct = default);
}

public sealed record ShellCommandResult(int ExitCode, string StdOut, string StdErr);

/// <summary>Executes <c>run "..."</c> setup/teardown shell commands (spec 01 §7.3).</summary>
public interface IShellRunner
{
    Task<ShellCommandResult> RunAsync(string command, string? shell, bool wait, double timeoutSeconds, CancellationToken ct = default);
}
