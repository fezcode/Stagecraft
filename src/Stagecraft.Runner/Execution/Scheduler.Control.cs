using System.Globalization;
using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Formatting;
using Stagecraft.Lang.Syntax;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Runner.Execution;

/// <summary>Script control statements and <c>at</c> pins.</summary>
public sealed partial class Scheduler
{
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
