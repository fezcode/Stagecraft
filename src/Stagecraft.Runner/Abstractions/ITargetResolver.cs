using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Semantics;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Abstractions;

public sealed record ResolvedTarget(
    PixelPoint ScreenPoint,
    PixelRect? ScreenRect,
    string Description,
    ElementMetadata? Element,
    int Retries = 0);

public sealed record ResolveContext(
    string StepId,
    string? TargetWindowName,
    double TimeoutSeconds,
    PixelRect WindowBounds,
    int WindowDpi,
    PixelPoint CurrentCursor,
    IReadOnlyDictionary<string, MarkerDecl> Markers,
    Func<string, string?> Interpolate,
    nint WindowHwnd = 0,
    TargetDecl? TargetDeclaration = null)
{
    /// <summary>
    /// Seconds since the capture last saw the window's content change (frame diff), or null when no capture runs
    /// (rehearse, dry-run, the ready-wait before t0). Used by <c>idle &lt;d&gt;</c> (spec 01 §7.5).
    /// </summary>
    public Func<double?>? SecondsSinceContentChange { get; init; }
}

/// <summary>Resolves <see cref="TargetExpr"/> and <see cref="RectExpr"/> to screen coordinates (spec 02 §5.2).</summary>
public interface ITargetResolver
{
    Task<ResolvedTarget> ResolveAsync(TargetExpr expr, ResolveContext context, CancellationToken ct = default);

    Task<PixelRect> ResolveRectAsync(RectExpr expr, ResolveContext context, CancellationToken ct = default);
}
