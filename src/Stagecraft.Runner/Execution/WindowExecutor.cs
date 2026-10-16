using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Runner.Execution;

/// <summary>
/// Executes live window and application statements (<c>focus</c>, <c>maximize</c>, <c>restore</c>,
/// <c>minimize</c>, <c>place</c>, <c>launch</c>, <c>close</c>, <c>run</c>) (spec 01 §7.3, spec 02 §5.1).
/// </summary>
public static class WindowExecutor
{
    public static async Task ExecuteAsync(BoundStatement stmt, string stepId, RunnerExecutionContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(stmt);
        ArgumentNullException.ThrowIfNull(ctx);
        var v = stmt.Values;
        var src = RunnerExecutionContext.FormatSrc(stmt);

        switch (stmt.Verb)
        {
            case "focus":
            {
                var target = ResolveTargetName(v, ctx);
                await ctx.WindowController.FocusAsync(target, ct).ConfigureAwait(false);
                break;
            }
            case "maximize":
            {
                var target = ResolveTargetName(v, ctx);
                await ctx.WindowController.MaximizeAsync(target, ct).ConfigureAwait(false);
                break;
            }
            case "restore":
            {
                var target = ResolveTargetName(v, ctx);
                await ctx.WindowController.RestoreAsync(target, ct).ConfigureAwait(false);
                break;
            }
            case "minimize":
            {
                var target = ResolveTargetName(v, ctx);
                await ctx.WindowController.MinimizeAsync(target, ct).ConfigureAwait(false);
                break;
            }
            case "place":
            {
                var target = ResolveTargetName(v, ctx);
                var mon = v.GetOrDefault<MonitorRef>("on");
                var at = v.GetOrDefault<WindowPointTarget>("at");
                var sz = v.Has("size") ? v.Get<(int, int)>("size") : ((int, int)?)null;
                var newBounds = await ctx.WindowController.PlaceAsync(target, mon, at, sz, ct).ConfigureAwait(false);

                var capturedTarget = ctx.Script.Capture?.TargetName ?? ctx.Script.Targets.FirstOrDefault()?.Name;
                if (target == capturedTarget)
                {
                    ctx.CaptureBounds = newBounds;
                    ctx.Emit(new WindowMovedEvent
                    {
                        T = ctx.Clock.Now,
                        Step = stepId,
                        Src = src,
                        Rect = newBounds.ToArray(),
                    });
                }
                break;
            }
            case "launch":
            {
                var exe = ctx.Interpolate(v.Get<StringLiteral>("path"));
                var args = v.GetOrDefault<StringLiteral>("args") is { } a ? ctx.Interpolate(a) : null;
                var cwd = v.GetOrDefault<StringLiteral>("cwd") is { } c ? ctx.Interpolate(c) : null;
                var name = v.GetOrDefault<StringLiteral>("as") is { } asLit ? ctx.Interpolate(asLit) : Path.GetFileNameWithoutExtension(exe);
                var envList = v.GetOrDefault<IReadOnlyList<Assignment>>("env") ?? [];
                var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var assign in envList)
                {
                    env[assign.Name] = ctx.Interpolate(assign.Value);
                }
                await ctx.WindowController.LaunchMidScriptAsync(name, exe, args, cwd, env, ct).ConfigureAwait(false);
                ctx.LogLine($"launched '{name}': {exe}");
                break;
            }
            case "close":
            {
                var target = ResolveTargetName(v, ctx);
                var force = v.GetOrDefault<bool>("force");
                await ctx.WindowController.CloseAsync(target, force, ct).ConfigureAwait(false);
                ctx.LogLine($"closed '{target}' (force={force})");
                break;
            }
            case "run":
            {
                var cmd = ctx.Interpolate(v.Get<StringLiteral>("command"));
                var shell = v.GetOrDefault<string>("shell");
                var wait = !v.GetOrDefault<bool>("no-wait");
                var timeout = v.Has("timeout") ? v.Get<double>("timeout") : 60.0;
                ctx.LogLine($"run ({shell ?? "default"}): {cmd}");
                var res = await ctx.ShellRunner.RunAsync(cmd, shell, wait, timeout, ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(res.StdOut)) ctx.LogLine(res.StdOut.Trim());
                if (!string.IsNullOrWhiteSpace(res.StdErr)) ctx.LogLine("stderr: " + res.StdErr.Trim());
                if (wait && res.ExitCode != 0)
                {
                    throw new RunnerException("STG2205", $"Command `{cmd}` exited with code {res.ExitCode}", stmt.Span);
                }
                break;
            }
        }
    }

    static string ResolveTargetName(BoundValues v, RunnerExecutionContext ctx)
    {
        if (v.GetOrDefault<StringLiteral>("window") is { } lit) return ctx.Interpolate(lit);
        if (v.GetOrDefault<string>("window") is { } s) return s;
        return ctx.Script.Targets.FirstOrDefault()?.Name ?? "default";
    }
}
