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
    TargetDecl? TargetDeclaration = null);

/// <summary>Resolves <see cref="TargetExpr"/> and <see cref="RectExpr"/> to screen coordinates (spec 02 §5.2).</summary>
public interface ITargetResolver
{
    Task<ResolvedTarget> ResolveAsync(TargetExpr expr, ResolveContext context, CancellationToken ct = default);

    Task<PixelRect> ResolveRectAsync(RectExpr expr, ResolveContext context, CancellationToken ct = default);
}
