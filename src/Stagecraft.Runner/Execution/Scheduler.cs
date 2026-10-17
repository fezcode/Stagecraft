using System.Globalization;
using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Formatting;
using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Registry;
using Stagecraft.Lang.Syntax;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Runner.Execution;

/// <summary>
/// Walks a <see cref="Plan"/> on the take clock, executing scenes, sequences, <c>together</c> blocks,
/// <c>repeat</c> blocks, <c>at</c> pins, and live/render statements (spec 02 §5.4).
/// </summary>
public sealed class Scheduler(RunnerExecutionContext context)
{
    int sceneIndex;
    bool skippingUntilCheckpoint;
    string? targetCheckpoint;

    public async Task RunPlanAsync(Plan plan, CancellationToken ct, string? fromCheckpoint = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, context.Safety.CancellationToken);
        var token = linked.Token;

        sceneIndex = 0;
        targetCheckpoint = fromCheckpoint;
        skippingUntilCheckpoint = !string.IsNullOrEmpty(fromCheckpoint);
        if (skippingUntilCheckpoint)
        {
            var names = CheckpointNames(plan);
            if (!names.Contains(fromCheckpoint!, StringComparer.Ordinal))
            {
                throw new RunnerException(
                    "STG2201",
                    names.Count == 0
                        ? $"--from \"{fromCheckpoint}\": the script has no checkpoints"
                        : $"--from \"{fromCheckpoint}\": no such checkpoint; the script has {string.Join(", ", names.Select(n => $"\"{n}\""))}");
            }
        }

        if (context.Script.Header.DefaultCursor is { } defaultCursor)
        {
            await DirectiveLogger.ExecuteAsync(defaultCursor, "s0", isAsync: true, context, token).ConfigureAwait(false);
        }

        await RunSequenceAsync(plan.Root.Children, token).ConfigureAwait(false);
        await context.StopTrackersAsync().ConfigureAwait(false);
    }

    /// <summary>The names of the plan's <c>checkpoint</c> statements in document order (for <c>--from</c>).</summary>
    public static IReadOnlyList<string> CheckpointNames(Plan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var names = new List<string>();
        Collect(plan.Root);
        return names;

        void Collect(PlanNode node)
        {
            if (node.Statement is { Verb: "checkpoint" } stmt && stmt.Values.GetOrDefault<StringLiteral>("name") is { } name)
            {
                names.Add(name.Display);
            }
            foreach (var child in node.Children) Collect(child);
        }
    }

    async Task RunSequenceAsync(IReadOnlyList<PlanNode> nodes, CancellationToken ct)
    {
        // Async children share a token that is cancelled when the sequence fails, so they never outlive it.
        using var asyncCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var asyncTasks = new List<Task>();
        var clock = context.Clock;

        try
        {
            foreach (var node in nodes)
            {
                await context.Safety.WaitIfPausedAsync(ct).ConfigureAwait(false);

                if (node.Async && node.Kind == PlanNodeKind.Action)
                {
                    await ApplyPinIfNeededAsync(node.Statement, node.Id, ct).ConfigureAwait(false);
                    clock.RegisterConcurrentWorkers(1);
                    var token = asyncCts.Token;
                    var task = Task.Run(async () =>
                    {
                        try
                        {
                            await ExecuteActionNodeAsync(node, pinAlreadyApplied: true, token).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            // Cancel before this worker counts as finished, so the clock cannot run siblings on first.
                            await asyncCts.CancelAsync().ConfigureAwait(false);
                            throw;
                        }
                        finally
                        {
                            clock.CompleteConcurrentWorker();
                        }
                    }, CancellationToken.None);
                    asyncTasks.Add(task);
                }
                else
                {
                    await ExecuteNodeAsync(node, ct).ConfigureAwait(false);
                }
            }

            if (asyncTasks.Count > 0)
            {
                await AwaitAllCancellingOnFaultAsync(asyncTasks, asyncCts).ConfigureAwait(false);
            }
        }
        catch
        {
            if (asyncTasks.Count > 0)
            {
                await asyncCts.CancelAsync().ConfigureAwait(false);
                try { await Task.WhenAll(asyncTasks).ConfigureAwait(false); } catch { /* surface primary exception */ }
            }
            throw;
        }
    }

    /// <summary>Waits for all tasks; the first one to fail cancels the others, and its exception is rethrown.</summary>
    static async Task AwaitAllCancellingOnFaultAsync(List<Task> tasks, CancellationTokenSource cts)
    {
        var pending = new List<Task>(tasks);
        Exception? first = null;
        while (pending.Count > 0)
        {
            var done = await Task.WhenAny(pending).ConfigureAwait(false);
            pending.Remove(done);
            if (done.IsFaulted && first is null)
            {
                first = done.Exception!.GetBaseException();
                await cts.CancelAsync().ConfigureAwait(false);
            }
        }
        if (first is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
        foreach (var t in tasks) await t.ConfigureAwait(false); // surfaces cancellation from the outer token
    }

    async Task ExecuteNodeAsync(PlanNode node, CancellationToken ct)
    {
        await context.Safety.WaitIfPausedAsync(ct).ConfigureAwait(false);

        switch (node.Kind)
        {
            case PlanNodeKind.Scene:
                await ExecuteSceneAsync(node, ct).ConfigureAwait(false);
                break;

            case PlanNodeKind.Sequence:
                await ApplyPinIfNeededAsync(node.Statement, node.Id, ct).ConfigureAwait(false);
                await RunSequenceAsync(node.Children, ct).ConfigureAwait(false);
                break;

            case PlanNodeKind.Together:
                await ExecuteTogetherAsync(node, ct).ConfigureAwait(false);
                break;

            case PlanNodeKind.Repeat:
                await ApplyPinIfNeededAsync(node.Statement, node.Id, ct).ConfigureAwait(false);
                for (var i = 0; i < Math.Max(1, node.Repeat); i++)
                {
                    await RunSequenceAsync(node.Children, ct).ConfigureAwait(false);
                }
                break;

            case PlanNodeKind.Action:
                await ExecuteActionNodeAsync(node, pinAlreadyApplied: false, ct).ConfigureAwait(false);
                break;
        }
    }

    async Task ExecuteSceneAsync(PlanNode node, CancellationToken ct)
    {
        var idx = sceneIndex++;
        var nameLit = node.Statement?.Values.GetOrDefault<StringLiteral>("name");
        var name = nameLit is not null ? context.Interpolate(nameLit) : $"Scene {idx + 1}";

        await ApplyPinIfNeededAsync(node.Statement, node.Id, ct).ConfigureAwait(false);
        context.CurrentSceneStart = context.Clock.Now;

        context.Emit(new SceneBeginEvent
        {
            T = context.Clock.Now,
            Step = node.Id,
            Src = node.Statement is not null ? RunnerExecutionContext.FormatSrc(node.Statement) : null,
            Name = name,
            Index = idx,
            Hidden = node.Hidden,
        });

        try
        {
            await RunSequenceAsync(node.Children, ct).ConfigureAwait(false);
        }
        finally
        {
            await context.StopTrackersAsync("scene").ConfigureAwait(false);
            context.Emit(new SceneEndEvent
            {
                T = context.Clock.Now,
                Step = node.Id,
                Src = node.Statement is not null ? RunnerExecutionContext.FormatSrc(node.Statement) : null,
                Name = name,
                Index = idx,
            });
        }
    }

    async Task ExecuteTogetherAsync(PlanNode node, CancellationToken ct)
    {
        await ApplyPinIfNeededAsync(node.Statement, node.Id, ct).ConfigureAwait(false);
        if (node.Children.Count == 0) return;
        if (node.Children.Count == 1)
        {
            await ExecuteNodeAsync(node.Children[0], ct).ConfigureAwait(false);
            return;
        }

        var clock = context.Clock;
        using var scope = clock.EnterConcurrentScope(node.Children.Count);
        using var siblings = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = siblings.Token;

        var tasks = node.Children.Select(child => Task.Run(async () =>
        {
            try
            {
                await ExecuteNodeAsync(child, token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await siblings.CancelAsync().ConfigureAwait(false);
                throw;
            }
            finally
            {
                clock.CompleteConcurrentWorker();
            }
        }, CancellationToken.None)).ToList();

        // One child failing cancels its siblings (a held key must not stay down for the rest of its duration).
        await AwaitAllCancellingOnFaultAsync(tasks, siblings).ConfigureAwait(false);
    }

    async Task ExecuteActionNodeAsync(PlanNode node, bool pinAlreadyApplied, CancellationToken ct)
    {
        if (node.Statement is not { } stmt) return;

        if (skippingUntilCheckpoint)
        {
            if (stmt.Verb == "set") context.ApplySetStatement(stmt);
            if (stmt.Verb == "checkpoint")
            {
                var cpName = context.Interpolate(stmt.Values.Get<StringLiteral>("name"));
                if (cpName == targetCheckpoint)
                {
                    skippingUntilCheckpoint = false;
                }
            }
            return;
        }

        var wasLate = false;
        if (!pinAlreadyApplied)
        {
            wasLate = await ApplyPinIfNeededAsync(stmt, node.Id, ct).ConfigureAwait(false);
        }

        // Non-runtime structural declarations (marker, role, etc.) need no step events
        if (stmt.Spec.Kind is StatementKind.Structure or StatementKind.Header or StatementKind.TargetSetting)
        {
            return;
        }

        var src = RunnerExecutionContext.FormatSrc(stmt);
        context.Emit(new StepBeginEvent
        {
            T = context.Clock.Now,
            Step = node.Id,
            Src = src,
            Verb = stmt.Verb,
            Label = stmt.Label,
        });

        try
        {
            await DispatchStatementAsync(stmt, node.Id, node.Async, ct).ConfigureAwait(false);
            context.Emit(new StepEndEvent
            {
                T = context.Clock.Now,
                Step = node.Id,
                Src = src,
                Verb = stmt.Verb,
                Label = stmt.Label,
                Status = wasLate ? "late" : "ok",
            });
        }
        catch (Exception ex)
        {
            context.Emit(new StepEndEvent
            {
                T = context.Clock.Now,
                Step = node.Id,
                Src = src,
                Verb = stmt.Verb,
                Label = stmt.Label,
                Status = "failed",
            });
            // Resolver and window-controller errors know nothing of the script: give them the statement's span so
            // the message reads file:line:col (spec 02 §7).
            if (ex is RunnerException { Span: null } re) throw new RunnerException(re.Code, re.Message, stmt.Span);
            throw;
        }
    }

    async Task DispatchStatementAsync(BoundStatement stmt, string stepId, bool isAsync, CancellationToken ct)
    {
        switch (stmt.Spec.Kind)
        {
            case StatementKind.Control:
                ExecuteControlStatement(stmt, stepId);
                break;

            case StatementKind.Render:
                await DirectiveLogger.ExecuteAsync(stmt, stepId, isAsync, context, ct).ConfigureAwait(false);
                break;

            case StatementKind.Live:
                if (stmt.Spec.UsesPointer)
                {
                    await PointerExecutor.ExecuteAsync(stmt, stepId, context, ct).ConfigureAwait(false);
                }
                else if (stmt.Verb is "keys" or "type" or "hold-key")
                {
                    await KeyboardExecutor.ExecuteAsync(stmt, stepId, context, ct).ConfigureAwait(false);
                }
                else if (stmt.Verb is "wait" or "wait until")
                {
                    await SyncExecutor.ExecuteAsync(stmt, stepId, context, ct).ConfigureAwait(false);
                }
                else
                {
                    await WindowExecutor.ExecuteAsync(stmt, stepId, context, ct).ConfigureAwait(false);
                }
                break;
        }
    }

    void ExecuteControlStatement(BoundStatement stmt, string stepId)
    {
        var src = RunnerExecutionContext.FormatSrc(stmt);
        switch (stmt.Verb)
        {
            case "set":
                context.ApplySetStatement(stmt);
                break;

            case "log":
            {
                var msg = context.Interpolate(stmt.Values.Get<StringLiteral>("message"));
                context.LogLine(msg);
                context.Emit(new LogEvent
                {
                    T = context.Clock.Now,
                    Step = stepId,
                    Src = src,
                    Message = msg,
                });
                break;
            }

            case "checkpoint":
            {
                var name = context.Interpolate(stmt.Values.Get<StringLiteral>("name"));
                context.LogLine($"checkpoint: {name}");
                break;
            }

            case "fail":
            {
                var msg = context.Interpolate(stmt.Values.Get<StringLiteral>("message"));
                throw new RunnerException("STG2200", msg, stmt.Span);
            }
        }
    }

    async Task<bool> ApplyPinIfNeededAsync(BoundStatement? stmt, string stepId, CancellationToken ct)
    {
        // While skipping to a `--from` checkpoint nothing runs, so pins must not wait in real time either.
        if (stmt?.Pin is not { } pin || skippingUntilCheckpoint) return false;
        // `at` pin times are NOT scaled by speed (spec 01 §4)
        var targetTime = pin.FromTakeStart ? pin.Seconds : context.CurrentSceneStart + pin.Seconds;
        var now = context.Clock.Now;

        if (now < targetTime - 1e-6)
        {
            await context.Clock.WaitUntilAsync(targetTime, ct).ConfigureAwait(false);
            return false;
        }

        if (now > targetTime + 1e-3)
        {
            var lateness = now - targetTime;
            var pinSyntax = stmt.Syntax.Pin is not null ? TermPrinter.Print(stmt.Syntax.Pin.Time) : $"{pin.Seconds:0.00}s";
            var msg = $"`at {(pin.FromTakeStart ? "take " : "")}{pinSyntax}` started {lateness.ToString("0.00", CultureInfo.InvariantCulture)}s late (at {now.ToString("0.00", CultureInfo.InvariantCulture)}s)";
            context.LogLine("warning STG0301: " + msg);
            context.Emit(new WarningEvent
            {
                T = now,
                Step = stepId,
                Src = RunnerExecutionContext.FormatSrc(stmt),
                Code = DiagnosticCodes.LatePin,
                Message = msg,
            });
            return true;
        }

        return false;
    }
}
