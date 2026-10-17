using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Semantics;
using Stagecraft.Runner.Abstractions;

namespace Stagecraft.Runner.Execution;

/// <summary>Waits for a target's <c>ready when</c> condition (spec 01 §7.5, spec 02 §5.1), shared by runs and dry-runs.</summary>
public static class TargetReadiness
{
    /// <summary>
    /// Polls the condition every 50 ms until it holds, or fails with STG2103 after the target's ready timeout.
    /// Before t0 the take clock reads 0, so the timeout uses the monotonic <see cref="ITakeClock.Elapsed"/>.
    /// </summary>
    public static async Task WaitAsync(TargetDecl target, Condition readyCond, RunnerExecutionContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(readyCond);
        ArgumentNullException.ThrowIfNull(ctx);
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
        if (SyncExecutor.ContainsIdle(readyCond))
        {
            // The ready-wait always runs before the capture starts.
            SyncExecutor.WarnIdleFallback(ctx, "ready", $"{target.Span.Start.Line}:{target.Span.Start.Column}");
        }

        while (true)
        {
            try
            {
                if (await ctx.ConditionProbe.EvaluateAsync(readyCond, rctx, ct).ConfigureAwait(false)) return;
            }
            catch (RunnerException ex) when (ex.Span is null)
            {
                throw new RunnerException(ex.Code, ex.Message, target.Span);
            }
            if (ctx.Clock.Elapsed >= deadline - 1e-9)
            {
                throw new RunnerException("STG2103", $"Target `{target.Name}` was not ready within {target.ReadyTimeout:0.0}s", target.Span);
            }
            await ctx.Clock.DelayAsync(0.05, ct).ConfigureAwait(false);
        }
    }
}
