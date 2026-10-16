using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Text;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Fakes;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Execution;

/// <summary>Overlay border highlighter for <c>stagecraft dry-run --highlight</c> (spec 02 §2).</summary>
public interface IHighlightOverlay
{
    Task HighlightAsync(PixelRect screenRect, string label, double durationSeconds = 0.25, CancellationToken ct = default);
}

public sealed class NullHighlightOverlay : IHighlightOverlay
{
    public static readonly NullHighlightOverlay Instance = new();

    public Task HighlightAsync(PixelRect screenRect, string label, double durationSeconds = 0.25, CancellationToken ct = default) =>
        Task.CompletedTask;
}

public sealed record DryRunEntry(
    string StepId,
    string Verb,
    string Src,
    string Selector,
    PixelPoint ScreenPoint,
    PixelRect ScreenRect,
    ElementMetadata? Element);

public sealed record DryRunResult(
    bool Success,
    IReadOnlyList<DryRunEntry> Entries,
    string? FailureCode = null,
    string? FailureMessage = null,
    SourceSpan? FailureSpan = null);

/// <summary>
/// Walks a <see cref="Plan"/> for <c>stagecraft dry-run [--highlight]</c>: launches/attaches targets, resolves every
/// target and rectangle expression in order without injecting mouse or keyboard input, and optionally flashes a
/// highlight border around each resolved element (spec 02 §2).
/// </summary>
public sealed class DryRunInspector(
    ITakeClock clock,
    ITargetResolver targetResolver,
    IWindowController windowController,
    IConditionProbe conditionProbe,
    IHighlightOverlay? highlightOverlay = null)
{
    static readonly string[] TargetValueKeys = ["from", "to", "target", "rect", "pointing", "around", "at"];

    readonly IHighlightOverlay overlay = highlightOverlay ?? NullHighlightOverlay.Instance;

    public async Task<DryRunResult> RunAsync(Plan plan, bool highlight, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var script = plan.Script;
        var entries = new List<DryRunEntry>();
        var launchedTargets = new List<TargetDecl>();

        using var ctx = new RunnerExecutionContext(
            script,
            clock,
            new FakeInputDriver(clock),
            targetResolver,
            windowController,
            conditionProbe,
            new FakeShellRunner());

        clock.Start();

        try
        {
            foreach (var target in script.Targets)
            {
                var winInfo = await windowController.LaunchOrAttachAsync(target, ctx.ResolveRuntimeVariable, ct).ConfigureAwait(false);
                if (target.Launch is not null && !target.Attach)
                {
                    launchedTargets.Add(target);
                }
                if (target.Place is { } place)
                {
                    var placed = await windowController.PlaceAsync(target.Name, place.Monitor, place.At, place.Size, ct).ConfigureAwait(false);
                    winInfo = winInfo with { Bounds = placed };
                }
                if (target.Ready is { } readyCond)
                {
                    var rctx = new ResolveContext(
                        "ready",
                        target.Name,
                        target.ReadyTimeout,
                        winInfo.Bounds,
                        winInfo.Dpi,
                        new PixelPoint(0, 0),
                        script.Markers,
                        ctx.ResolveRuntimeVariable,
                        RunnerExecutionContext.ParseHwnd(winInfo.Hwnd),
                        target);
                    _ = await conditionProbe.EvaluateAsync(readyCond, rctx, ct).ConfigureAwait(false);
                }
            }

            var capTargetName = script.Capture?.TargetName ?? script.Targets.FirstOrDefault()?.Name;
            if (capTargetName is not null && windowController.GetWindowState(capTargetName) is { } capWin)
            {
                ctx.CaptureBounds = capWin.Bounds;
            }

            await WalkNodeAsync(plan.Root, ctx, entries, highlight, ct).ConfigureAwait(false);
            return new DryRunResult(true, entries);
        }
        catch (RunnerException ex)
        {
            return new DryRunResult(false, entries, ex.Code, ex.Message, ex.Span);
        }
        finally
        {
            foreach (var launched in launchedTargets.Where(t => t.CloseOnFinish))
            {
                try { await windowController.CloseAsync(launched.Name, force: false, CancellationToken.None).ConfigureAwait(false); } catch { /* ignore */ }
            }
        }
    }

    async Task WalkNodeAsync(
        PlanNode node,
        RunnerExecutionContext ctx,
        List<DryRunEntry> entries,
        bool highlight,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (node.Kind == PlanNodeKind.Action && node.Statement is { } stmt)
        {
            if (stmt.Verb == "set")
            {
                ctx.ApplySetStatement(stmt);
                return;
            }
            await InspectStatementAsync(stmt, node.Id, ctx, entries, highlight, ct).ConfigureAwait(false);
            return;
        }

        foreach (var child in node.Children)
        {
            await WalkNodeAsync(child, ctx, entries, highlight, ct).ConfigureAwait(false);
        }
    }

    async Task InspectStatementAsync(
        BoundStatement stmt,
        string stepId,
        RunnerExecutionContext ctx,
        List<DryRunEntry> entries,
        bool highlight,
        CancellationToken ct)
    {
        var rctx = ctx.CreateResolveContext(stmt, stepId);
        var src = RunnerExecutionContext.FormatSrc(stmt);

        foreach (var key in TargetValueKeys)
        {
            if (!stmt.Values.Has(key)) continue;
            var raw = stmt.Values.Get<object>(key);
            if (raw is TargetExpr targetExpr)
            {
                await ResolveAndRecordTargetAsync(targetExpr, stepId, stmt.Verb, src, rctx, entries, highlight, ct).ConfigureAwait(false);
            }
            else if (raw is RectExpr rectExpr)
            {
                await ResolveAndRecordRectAsync(rectExpr, stepId, stmt.Verb, src, rctx, entries, highlight, ct).ConfigureAwait(false);
            }
        }

        if (stmt.Values.Has("condition") && stmt.Values.Get<object>("condition") is Condition cond)
        {
            foreach (var targetExpr in ExtractConditionTargets(cond))
            {
                await ResolveAndRecordTargetAsync(targetExpr, stepId, stmt.Verb, src, rctx, entries, highlight, ct).ConfigureAwait(false);
            }
        }
    }

    async Task ResolveAndRecordTargetAsync(
        TargetExpr expr,
        string stepId,
        string verb,
        string src,
        ResolveContext rctx,
        List<DryRunEntry> entries,
        bool highlight,
        CancellationToken ct)
    {
        ResolvedTarget resolved;
        try
        {
            resolved = await targetResolver.ResolveAsync(expr, rctx, ct).ConfigureAwait(false);
        }
        catch (RunnerException ex) when (ex.Span is null)
        {
            throw new RunnerException(ex.Code, ex.Message, null);
        }

        var rect = resolved.ScreenRect ?? new PixelRect(resolved.ScreenPoint.X - 16, resolved.ScreenPoint.Y - 16, 32, 32);
        entries.Add(new DryRunEntry(stepId, verb, src, resolved.Description, resolved.ScreenPoint, rect, resolved.Element));
        if (highlight)
        {
            await overlay.HighlightAsync(rect, resolved.Description, 0.25, ct).ConfigureAwait(false);
        }
    }

    async Task ResolveAndRecordRectAsync(
        RectExpr expr,
        string stepId,
        string verb,
        string src,
        ResolveContext rctx,
        List<DryRunEntry> entries,
        bool highlight,
        CancellationToken ct)
    {
        if (expr is TargetRect tr)
        {
            await ResolveAndRecordTargetAsync(tr.Target, stepId, verb, src, rctx, entries, highlight, ct).ConfigureAwait(false);
            return;
        }

        var rect = await targetResolver.ResolveRectAsync(expr, rctx, ct).ConfigureAwait(false);
        var center = new PixelPoint(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        var desc = expr switch
        {
            WindowRect => "window",
            PaddedRect p => $"rect padded {p.Padding}",
            _ => "rect",
        };
        entries.Add(new DryRunEntry(stepId, verb, src, desc, center, rect, null));
        if (highlight)
        {
            await overlay.HighlightAsync(rect, desc, 0.25, ct).ConfigureAwait(false);
        }
    }

    static IEnumerable<TargetExpr> ExtractConditionTargets(Condition cond) => cond switch
    {
        ElementCondition e => [e.Target],
        TextCondition t => [t.Target],
        NotCondition n => ExtractConditionTargets(n.Inner),
        AndCondition a => ExtractConditionTargets(a.Left).Concat(ExtractConditionTargets(a.Right)),
        OrCondition o => ExtractConditionTargets(o.Left).Concat(ExtractConditionTargets(o.Right)),
        _ => [],
    };
}
