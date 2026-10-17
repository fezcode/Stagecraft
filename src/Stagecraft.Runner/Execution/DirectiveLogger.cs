using System.Text.Json;
using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Formatting;
using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Stagecraft.Runner.Fakes;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Runner.Execution;

/// <summary>
/// Logs render directives as <see cref="DirectiveEvent"/>s, resolves target/rect arguments into capture space,
/// and samples tracked rects (<c>redact</c>, <c>blur</c>, <c>highlight</c>, <c>spotlight</c>) at 10 Hz (spec 02 §5.7).
/// </summary>
public static class DirectiveLogger
{
    public static async Task ExecuteAsync(BoundStatement stmt, string stepId, bool isAsync, RunnerExecutionContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(stmt);
        ArgumentNullException.ThrowIfNull(ctx);

        var v = stmt.Values;
        var src = RunnerExecutionContext.FormatSrc(stmt);
        var args = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        PixelRect? captureRect = null;
        PixelPoint? capturePoint = null;
        RectExpr? trackedRectExpr = null;

        var rctx = ctx.CreateResolveContext(stmt, stepId);

        foreach (var (key, val) in v.All)
        {
            switch (val)
            {
                case RectExpr rectExpr:
                {
                    trackedRectExpr ??= rectExpr;
                    var screenRect = await ctx.TargetResolver.ResolveRectAsync(rectExpr, rctx, ct).ConfigureAwait(false);
                    captureRect = ctx.ToCaptureRect(screenRect);
                    break;
                }
                case TargetExpr targetExpr:
                {
                    var resolved = await ctx.ResolveAndRecordTargetAsync(targetExpr, stmt, stepId, ct).ConfigureAwait(false);
                    var capPt = ctx.ToCapturePoint(resolved.ScreenPoint);
                    capturePoint ??= capPt;
                    if (resolved.ScreenRect is { } sr) captureRect ??= ctx.ToCaptureRect(sr);
                    args[key] = JsonSerializer.SerializeToElement(capPt.ToArray());
                    break;
                }
                case StringLiteral str:
                    args[key] = JsonSerializer.SerializeToElement(ctx.Interpolate(str));
                    break;
                case LifeSpan life:
                    if (life.Seconds is { } sec)
                    {
                        args["lifespanSeconds"] = JsonSerializer.SerializeToElement(ctx.ScaleDuration(sec));
                    }
                    if (life.Scope is { } scope)
                    {
                        args["scope"] = JsonSerializer.SerializeToElement(scope);
                    }
                    break;
                case TimePoint tp:
                    args[key] = JsonSerializer.SerializeToElement(tp.Seconds);
                    args[key + "FromTake"] = JsonSerializer.SerializeToElement(tp.FromTakeStart);
                    break;
                case TransitionSpec tr:
                    args[key] = JsonSerializer.SerializeToElement(new { name = tr.Name, seconds = tr.Seconds, color = tr.Color });
                    break;
                case Coord coord:
                    args[key] = JsonSerializer.SerializeToElement(new { value = coord.Value, unit = coord.Unit.ToString().ToLowerInvariant() });
                    break;
                case bool or int or double or string:
                    args[key] = JsonSerializer.SerializeToElement(val);
                    break;
                default:
                    args[key] = JsonSerializer.SerializeToElement(val.ToString());
                    break;
            }
        }

        if (stmt.Rest.Count > 0)
        {
            args["rest"] = JsonSerializer.SerializeToElement(stmt.Rest.Select(TermPrinter.Print).ToArray());
        }

        if (stmt.Children.Count > 0)
        {
            args["elements"] = JsonSerializer.SerializeToElement(SerializeChildren(stmt.Children, ctx));
            foreach (var child in stmt.Children)
            {
                if (child.Verb is "title" or "subtitle" or "kicker" or "quote" or "author" or "code" or "qr" or "logo" or "id" &&
                    child.Values.GetOrDefault<StringLiteral>("text") is { } textLit &&
                    !args.ContainsKey(child.Verb))
                {
                    args[child.Verb] = JsonSerializer.SerializeToElement(ctx.Interpolate(textLit));
                }
                else if (child.Verb == "bullets" &&
                         child.Values.GetOrDefault<IReadOnlyList<StringLiteral>>("items") is { } items &&
                         !args.ContainsKey("bullets"))
                {
                    args["bullets"] = JsonSerializer.SerializeToElement(items.Select(ctx.Interpolate).ToArray());
                }
            }
        }

        double? duration = null;
        if (v.Has("duration"))
        {
            duration = ctx.ScaleDuration(v.Get<double>("duration"));
        }
        else if (v.GetOrDefault<LifeSpan>("lifespan") is { Seconds: { } lifeSec })
        {
            duration = ctx.ScaleDuration(lifeSec);
        }
        else if (stmt.Spec.Blocks)
        {
            var est = stmt.Spec.Estimate(stmt, new EstimateContext(ctx.Script.Header.Fps));
            if (est.Lo > 0) duration = ctx.ScaleDuration(est.Lo);
        }

        var now = ctx.Clock.Now;
        ctx.Emit(new DirectiveEvent
        {
            T = now,
            Step = stepId,
            Src = src,
            Name = stmt.Verb,
            Args = args,
            Duration = duration,
            Rect = captureRect?.ToArray(),
            Point = capturePoint?.ToArray(),
        });

        // Start 10 Hz rect tracker for tracked directives (spec 02 §5.7)
        if (trackedRectExpr is not null && stmt.Verb is "redact" or "blur" or "highlight" or "spotlight")
        {
            StartRectTracker(stmt, stepId, trackedRectExpr, duration, ctx);
        }

        if (!isAsync && stmt.Spec.Blocks && duration is { } d && d > 0)
        {
            await ctx.Clock.DelayAsync(d, ct).ConfigureAwait(false);
        }
    }

    static void StartRectTracker(
        BoundStatement stmt,
        string stepId,
        RectExpr rectExpr,
        double? durationSeconds,
        RunnerExecutionContext ctx)
    {
        var life = stmt.Values.GetOrDefault<LifeSpan>("lifespan");
        var until = stmt.Values.GetOrDefault<TimePoint>("until");
        var scope = life?.Scope ?? (durationSeconds is not null || until is not null ? "duration" : "scene");

        var endTime = double.PositiveInfinity;
        var startTime = ctx.Clock.Now;
        if (durationSeconds is { } d && d > 0)
        {
            endTime = startTime + d;
        }
        else if (until is not null)
        {
            endTime = until.FromTakeStart ? until.Seconds : ctx.CurrentSceneStart + until.Seconds;
        }

        var trackerCts = new CancellationTokenSource();
        var fakeClock = ctx.Clock as FakeClock;
        fakeClock?.RegisterConcurrentWorkers(1);

        const double tickInterval = 0.10; // 10 Hz (spec 02 §5.7)
        var firstTick = startTime + tickInterval;
        var initialWait = ctx.Clock.WaitUntilAsync(firstTick, trackerCts.Token);

        var task = Task.Run(async () =>
        {
            try
            {
                var nextTick = firstTick;
                var first = true;
                while (!trackerCts.Token.IsCancellationRequested && nextTick <= endTime + 1e-9)
                {
                    if (first)
                    {
                        first = false;
                        await initialWait.ConfigureAwait(false);
                    }
                    else
                    {
                        await ctx.Clock.WaitUntilAsync(nextTick, trackerCts.Token).ConfigureAwait(false);
                    }
                    if (trackerCts.Token.IsCancellationRequested) break;

                    var rctx = ctx.CreateResolveContext(stmt, stepId);
                    var screenRect = await ctx.TargetResolver.ResolveRectAsync(rectExpr, rctx, trackerCts.Token).ConfigureAwait(false);
                    var capRect = ctx.ToCaptureRect(screenRect);
                    ctx.Emit(new TrackRectEvent
                    {
                        T = ctx.Clock.Now,
                        Step = stepId,
                        Src = RunnerExecutionContext.FormatSrc(stmt),
                        Id = stepId,
                        Rect = capRect.ToArray(),
                    });
                    nextTick += tickInterval;
                }
            }
            catch (OperationCanceledException)
            {
                // Expected when tracker ends
            }
            finally
            {
                fakeClock?.CompleteConcurrentWorker();
            }
        });

        ctx.RegisterTracker(trackerCts, task, scope);
    }

    static List<Dictionary<string, object?>> SerializeChildren(IReadOnlyList<BoundStatement> children, RunnerExecutionContext ctx)
    {
        var list = new List<Dictionary<string, object?>>(children.Count);
        foreach (var child in children)
        {
            var dict = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["verb"] = child.Verb,
            };
            if (child.Values.GetOrDefault<StringLiteral>("text") is { } strLit)
            {
                dict["text"] = ctx.Interpolate(strLit);
            }
            if (child.Values.GetOrDefault<IReadOnlyList<StringLiteral>>("items") is { } items)
            {
                dict["items"] = items.Select(ctx.Interpolate).ToArray();
            }
            if (child.Values.GetOrDefault<IconRef>("icon") is { } icon)
            {
                dict["icon"] = $"{icon.Set}:{icon.Name}";
            }
            if (child.Values.GetOrDefault<string>("element") is { } elemName)
            {
                dict["element"] = elemName;
            }
            if (child.Rest.Count > 0)
            {
                dict["rest"] = child.Rest.Select(TermPrinter.Print).ToArray();
            }
            if (child.Children.Count > 0)
            {
                dict["children"] = SerializeChildren(child.Children, ctx);
            }
            list.Add(dict);
        }
        return list;
    }
}
