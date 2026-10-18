using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Formatting;
using Stagecraft.Lang.Semantics;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Runner.Execution;

/// <summary>Executes <c>wait</c> and <c>wait until</c> statements (spec 01 §7.5, spec 02 §5.4).</summary>
public static class SyncExecutor
{
    public static async Task ExecuteAsync(BoundStatement stmt, string stepId, RunnerExecutionContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(stmt);
        ArgumentNullException.ThrowIfNull(ctx);
        var v = stmt.Values;
        var src = RunnerExecutionContext.FormatSrc(stmt);
        var startTime = ctx.Clock.Now;

        if (stmt.Verb == "wait")
        {
            var duration = ctx.ScaleDuration(v.Get<double>("duration"));
            if (duration > 0)
            {
                await ctx.Clock.DelayAsync(duration, ct).ConfigureAwait(false);
            }
            ctx.Emit(new WaitEvent
            {
                T = ctx.Clock.Now,
                Step = stepId,
                Src = src,
                Kind = "duration",
                Actual = ctx.Clock.Now - startTime,
            });
            return;
        }

        if (stmt.Verb == "wait until")
        {
            var cond = v.Get<Condition>("condition");
            // wait until timeouts are NOT scaled by speed (spec 01 §4)
            var timeout = v.Has("timeout") ? v.Get<double>("timeout") : 10.0;
            var poll = v.Has("poll") ? v.Get<double>("poll") : 0.05;
            var deadline = ctx.Clock.Elapsed + timeout;
            var rctx = ctx.CreateResolveContext(stmt, stepId);
            if (rctx.SecondsSinceContentChange is null && ContainsIdle(cond))
            {
                WarnIdleFallback(ctx, stepId, src);
            }

            while (true)
            {
                await ctx.Safety.WaitIfPausedAsync(ct).ConfigureAwait(false);
                if (await ctx.ConditionProbe.EvaluateAsync(cond, rctx, ct).ConfigureAwait(false))
                {
                    ctx.Emit(new WaitEvent
                    {
                        T = ctx.Clock.Now,
                        Step = stepId,
                        Src = src,
                        Kind = "until",
                        Condition = TermPrinter.PrintStatementHead(stmt.Syntax),
                        Actual = ctx.Clock.Now - startTime,
                    });
                    return;
                }

                if (ctx.Clock.Elapsed >= deadline - 1e-9)
                {
                    throw new RunnerException(
                        "STG2108",
                        $"`{TermPrinter.PrintStatementHead(stmt.Syntax)}` timed out after {timeout:0.0}s",
                        stmt.Span);
                }

                var nextWait = Math.Min(poll, deadline - ctx.Clock.Elapsed);
                await ctx.Clock.DelayAsync(Math.Max(0.001, nextWait), ct).ConfigureAwait(false);
            }
        }
    }

    public static bool ContainsIdle(Condition condition) => condition switch
    {
        IdleCondition => true,
        NotCondition n => ContainsIdle(n.Inner),
        AndCondition a => ContainsIdle(a.Left) || ContainsIdle(a.Right),
        OrCondition o => ContainsIdle(o.Left) || ContainsIdle(o.Right),
        _ => false,
    };

    /// <summary>
    /// Without a capture (rehearse, the ready-wait before t0) there are no frames to diff, so <c>idle &lt;d&gt;</c>
    /// becomes a plain wait of d; say so, since the app may still be repainting (STG2107).
    /// </summary>
    public static void WarnIdleFallback(RunnerExecutionContext ctx, string? stepId, string? src)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        const string message = "`idle` has no capture to watch here, so it waits its full duration instead of for the app to stop repainting";
        ctx.LogLine("warning STG2107: " + message);
        ctx.Emit(new WarningEvent { T = ctx.Clock.Now, Step = stepId, Src = src, Code = "STG2107", Message = message });
    }
}
