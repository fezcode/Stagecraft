using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Semantics;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Motion;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Runner.Execution;

/// <summary>
/// Executes live pointer actions (<c>move</c>, <c>click</c>, <c>double-click</c>, <c>right-click</c>,
/// <c>middle-click</c>, <c>press</c>, <c>release</c>, <c>drag</c>, <c>hover</c>, <c>scroll</c>) (spec 01 §7.1, spec 02 §5.3).
/// </summary>
public static class PointerExecutor
{
    public static Task ExecuteAsync(BoundStatement stmt, string stepId, RunnerExecutionContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(stmt);
        ArgumentNullException.ThrowIfNull(ctx);
        return ctx.InputQueue.RunPointerAsync(innerCt => ExecuteCoreAsync(stmt, stepId, ctx, innerCt), ct);
    }

    static async Task ExecuteCoreAsync(BoundStatement stmt, string stepId, RunnerExecutionContext ctx, CancellationToken ct)
    {
        var v = stmt.Values;
        var src = RunnerExecutionContext.FormatSrc(stmt);
        var ease = v.GetOrDefault<string>("ease") ?? "ease-in-out";
        var path = v.GetOrDefault<string>("path") ?? "arc";

        switch (stmt.Verb)
        {
            case "move":
            {
                var target = v.Get<TargetExpr>("to");
                var resolved = await ctx.ResolveAndRecordTargetAsync(target, stmt, stepId, ct).ConfigureAwait(false);
                var dur = v.Has("duration") ? v.Get<double>("duration") : (double?)null;
                await GlideAsync(resolved.ScreenPoint, dur, path, ease, stepId, src, ctx, ct).ConfigureAwait(false);
                break;
            }

            case "click":
            case "double-click":
            case "right-click":
            case "middle-click":
            {
                if (v.Has("target"))
                {
                    var target = v.Get<TargetExpr>("target");
                    var resolved = await ctx.ResolveAndRecordTargetAsync(target, stmt, stepId, ct).ConfigureAwait(false);
                    var moveDur = v.Has("duration") ? v.Get<double>("duration") : (double?)null;
                    await GlideAsync(resolved.ScreenPoint, moveDur, path, ease, stepId, src, ctx, ct).ConfigureAwait(false);
                }

                var btn = stmt.Verb switch
                {
                    "right-click" => MouseButton.Right,
                    "middle-click" => MouseButton.Middle,
                    _ => VirtualKeyMap.ParseButton(v.GetOrDefault<string>("button")),
                };
                var hold = ctx.ScaleDuration(v.Has("hold") ? v.Get<double>("hold") : 0.02);

                await EnsureTargetUnderCursorAsync(stmt, ctx, ct).ConfigureAwait(false);
                await ClickOnceAsync(btn, hold, stepId, src, ctx, ct).ConfigureAwait(false);
                if (stmt.Verb == "double-click")
                {
                    var gap = ctx.Input.DoubleClickIntervalSeconds * 0.5;
                    await ctx.Clock.DelayAsync(gap, ct).ConfigureAwait(false);
                    await ClickOnceAsync(btn, hold, stepId, src, ctx, ct).ConfigureAwait(false);
                }
                break;
            }

            case "press":
            {
                if (v.Has("target"))
                {
                    var target = v.Get<TargetExpr>("target");
                    var resolved = await ctx.ResolveAndRecordTargetAsync(target, stmt, stepId, ct).ConfigureAwait(false);
                    await GlideAsync(resolved.ScreenPoint, null, path, ease, stepId, src, ctx, ct).ConfigureAwait(false);
                }
                var btn = VirtualKeyMap.ParseButton(v.GetOrDefault<string>("button"));
                await EnsureTargetUnderCursorAsync(stmt, ctx, ct).ConfigureAwait(false);
                PressButton(btn, stepId, src, ctx);
                await ctx.Clock.DelayAsync(ctx.ScaleDuration(0.02), ct).ConfigureAwait(false);
                break;
            }

            case "release":
            {
                var btn = VirtualKeyMap.ParseButton(v.GetOrDefault<string>("button"));
                ReleaseButton(btn, stepId, src, ctx);
                await ctx.Clock.DelayAsync(ctx.ScaleDuration(0.02), ct).ConfigureAwait(false);
                break;
            }

            case "drag":
            {
                if (v.Has("from"))
                {
                    var fromTarget = v.Get<TargetExpr>("from");
                    var fromResolved = await ctx.ResolveAndRecordTargetAsync(fromTarget, stmt, stepId, ct).ConfigureAwait(false);
                    await GlideAsync(fromResolved.ScreenPoint, null, path, ease, stepId, src, ctx, ct).ConfigureAwait(false);
                }

                var toTarget = v.Get<TargetExpr>("to");
                var toResolved = await ctx.ResolveAndRecordTargetAsync(toTarget, stmt, stepId, ct).ConfigureAwait(false);

                var pauseBefore = ctx.ScaleDuration(v.Has("pause-before") ? v.Get<double>("pause-before") : 0.15);
                var pauseAfter = ctx.ScaleDuration(v.Has("pause-after") ? v.Get<double>("pause-after") : 0.15);
                var hold = ctx.ScaleDuration(v.Has("hold") ? v.Get<double>("hold") : 0.0);
                var moveDur = v.Has("duration") ? v.Get<double>("duration") : (double?)null;

                await EnsureTargetUnderCursorAsync(stmt, ctx, ct).ConfigureAwait(false);
                PressButton(MouseButton.Left, stepId, src, ctx);
                if (pauseBefore > 0) await ctx.Clock.DelayAsync(pauseBefore, ct).ConfigureAwait(false);

                await GlideAsync(toResolved.ScreenPoint, moveDur, path, ease, stepId, src, ctx, ct).ConfigureAwait(false);

                if (pauseAfter + hold > 0) await ctx.Clock.DelayAsync(pauseAfter + hold, ct).ConfigureAwait(false);
                ReleaseButton(MouseButton.Left, stepId, src, ctx);
                break;
            }

            case "hover":
            {
                var target = v.Get<TargetExpr>("target");
                var resolved = await ctx.ResolveAndRecordTargetAsync(target, stmt, stepId, ct).ConfigureAwait(false);
                await GlideAsync(resolved.ScreenPoint, null, path, ease, stepId, src, ctx, ct).ConfigureAwait(false);
                var dwell = ctx.ScaleDuration(v.Has("duration") ? v.Get<double>("duration") : 0.6);
                if (dwell > 0) await ctx.Clock.DelayAsync(dwell, ct).ConfigureAwait(false);
                break;
            }

            case "scroll":
            {
                if (v.Has("target"))
                {
                    var target = v.Get<TargetExpr>("target");
                    var resolved = await ctx.ResolveAndRecordTargetAsync(target, stmt, stepId, ct).ConfigureAwait(false);
                    await GlideAsync(resolved.ScreenPoint, null, path, ease, stepId, src, ctx, ct).ConfigureAwait(false);
                }

                var dir = v.GetOrDefault<string>("direction") ?? "down";
                var amount = v.Get<Coord>("amount");
                var dur = ctx.ScaleDuration(v.Has("duration") ? v.Get<double>("duration") : 0.3);
                // The binder gives a bare number and `120px` the same Coord unit, so the syntax tells them apart:
                // a bare number counts wheel notches (spec 01 §7.1).
                var inPixels = stmt.Syntax.Terms.Any(t => t is Stagecraft.Lang.Syntax.UnitTerm { Kind: Stagecraft.Lang.Syntax.UnitKind.Dimension });
                await EnsureTargetUnderCursorAsync(stmt, ctx, ct).ConfigureAwait(false);
                await ScrollAsync(dir, amount.Value, inPixels, dur, stepId, src, ctx, ct).ConfigureAwait(false);
                break;
            }
        }
    }

    /// <summary>
    /// Sends the scroll as wheel steps (one per notch, or 120 px chunks) spread evenly over the duration, like a
    /// real wheel, instead of one jump followed by a sleep.
    /// </summary>
    static async Task ScrollAsync(string dir, double amount, bool inPixels, double duration, string stepId, string src, RunnerExecutionContext ctx, CancellationToken ct)
    {
        const int WheelDelta = 120;
        var total = inPixels ? (int)Math.Round(amount) : (int)Math.Round(amount * WheelDelta);
        var steps = new List<int>();
        for (var remaining = Math.Abs(total); remaining > 0; remaining -= WheelDelta)
        {
            steps.Add(Math.Min(WheelDelta, remaining));
        }
        if (steps.Count == 0)
        {
            if (duration > 0) await ctx.Clock.DelayAsync(duration, ct).ConfigureAwait(false);
            return;
        }

        var sign = total < 0 ? -1 : 1;
        var interval = duration / steps.Count;
        foreach (var step in steps)
        {
            await ctx.Safety.WaitIfPausedAsync(ct).ConfigureAwait(false);
            var delta = step * sign;
            var dx = dir switch { "right" => delta, "left" => -delta, _ => 0 };
            var dy = dir switch { "up" => delta, "down" => -delta, _ => 0 };
            var pos = ctx.Input.GetCursorPosition();
            var cap = ctx.ToCapturePoint(pos);
            ctx.Input.MouseWheel(dx, dy, pos);
            ctx.Emit(new PointerWheelEvent
            {
                T = ctx.Clock.Now,
                Step = stepId,
                Src = src,
                Dx = dx,
                Dy = dy,
                X = cap.X,
                Y = cap.Y,
                Sx = pos.X,
                Sy = pos.Y,
            });
            if (interval > 0) await ctx.Clock.DelayAsync(interval, ct).ConfigureAwait(false);
        }
    }

    static async Task GlideAsync(
        PixelPoint toScreen,
        double? authoredDuration,
        string pathKind,
        string easingName,
        string stepId,
        string src,
        RunnerExecutionContext ctx,
        CancellationToken ct)
    {
        var fromScreen = ctx.Input.GetCursorPosition();
        var rawDur = authoredDuration ?? PathSampler.AutoDuration(fromScreen, toScreen);
        var duration = ctx.ScaleDuration(rawDur);
        var stepIdx = ctx.NextStepIndex();

        var samples = PathSampler.Sample(
            fromScreen,
            toScreen,
            duration,
            ctx.SampleRateHz,
            pathKind,
            easingName,
            ctx.Seed,
            stepIdx,
            ctx.CaptureBounds);

        var startTime = ctx.Clock.Now;
        var pausedBefore = ctx.Safety.TotalPausedSeconds;
        for (var i = 0; i < samples.Count; i++)
        {
            // Time spent paused (interference prompt) shifts the rest of the path, so resuming continues the glide
            // at its normal pace instead of firing the overdue samples in a burst.
            await ctx.Safety.WaitIfPausedAsync(ct).ConfigureAwait(false);
            var paused = ctx.Safety.TotalPausedSeconds;
            startTime += paused - pausedBefore;
            pausedBefore = paused;
            var sample = samples[i];
            if (i > 0)
            {
                await ctx.Clock.WaitUntilAsync(startTime + sample.OffsetSeconds, ct).ConfigureAwait(false);
            }
            ctx.Input.MoveCursor(sample.Point);
            var cap = ctx.ToCapturePoint(sample.Point);
            ctx.Emit(new PointerMoveEvent
            {
                T = ctx.Clock.Now,
                Step = stepId,
                Src = src,
                X = cap.X,
                Y = cap.Y,
                Sx = sample.Point.X,
                Sy = sample.Point.Y,
            });
        }
    }

    /// <summary>
    /// A press goes to whatever window is on top at the cursor, so before every press (and wheel step) the window
    /// there must belong to one of the run's targets. A covered target is brought to the front once; if something
    /// else is still on top the press is not sent (STG2208): the run never clicks into a window it does not drive.
    /// Scripts without targets (raw screen coordinates) are not checked.
    /// </summary>
    internal static async Task EnsureTargetUnderCursorAsync(BoundStatement stmt, RunnerExecutionContext ctx, CancellationToken ct)
    {
        var pos = ctx.Input.GetCursorPosition();
        var hit = ctx.WindowController.HitTest(pos);
        if (!hit.Known || hit.Target is not null) return;
        var name = stmt.Values.GetOrDefault<Stagecraft.Lang.Syntax.StringLiteral>("in") is { } lit ? ctx.Interpolate(lit) : ctx.CaptureTargetName;
        if (name is not null && ctx.WindowController.GetWindowState(name) is not null)
        {
            ctx.LogLine($"`{name}` is covered by {hit.Covering} at ({pos.X}, {pos.Y}); bringing it to the front before the press");
            try
            {
                await ctx.WindowController.FocusAsync(name, ct).ConfigureAwait(false);
            }
            catch (RunnerException)
            {
                // Checked again below; the error names what is in the way.
            }
            await ctx.Clock.DelayAsync(0.05, ct).ConfigureAwait(false);
            hit = ctx.WindowController.HitTest(pos);
            if (!hit.Known || hit.Target is not null) return;
        }
        throw new RunnerException(
            "STG2208",
            $"The press was not sent: at ({pos.X}, {pos.Y}) the window on top belongs to {hit.Covering}, not to {(name is null ? "a target of this run" : $"`{name}`")}. "
            + "Stagecraft never clicks into a window the run does not drive. Bring the target to the front or move the other window, then retry.",
            stmt.Span);
    }

    static async Task ClickOnceAsync(MouseButton btn, double holdSeconds, string stepId, string src, RunnerExecutionContext ctx, CancellationToken ct)
    {
        PressButton(btn, stepId, src, ctx);
        if (holdSeconds > 0) await ctx.Clock.DelayAsync(holdSeconds, ct).ConfigureAwait(false);
        ReleaseButton(btn, stepId, src, ctx);
    }

    static void PressButton(MouseButton btn, string stepId, string src, RunnerExecutionContext ctx)
    {
        var pos = ctx.Input.GetCursorPosition();
        var cap = ctx.ToCapturePoint(pos);
        ctx.Input.MouseButton(btn, down: true, pos);
        ctx.Emit(new PointerDownEvent
        {
            T = ctx.Clock.Now,
            Step = stepId,
            Src = src,
            Button = VirtualKeyMap.ButtonName(btn),
            X = cap.X,
            Y = cap.Y,
            Sx = pos.X,
            Sy = pos.Y,
        });
    }

    static void ReleaseButton(MouseButton btn, string stepId, string src, RunnerExecutionContext ctx)
    {
        var pos = ctx.Input.GetCursorPosition();
        var cap = ctx.ToCapturePoint(pos);
        ctx.Input.MouseButton(btn, down: false, pos);
        ctx.Emit(new PointerUpEvent
        {
            T = ctx.Clock.Now,
            Step = stepId,
            Src = src,
            Button = VirtualKeyMap.ButtonName(btn),
            X = cap.X,
            Y = cap.Y,
            Sx = pos.X,
            Sy = pos.Y,
        });
    }
}
