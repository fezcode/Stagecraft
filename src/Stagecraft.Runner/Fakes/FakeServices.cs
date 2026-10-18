using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Formatting;
using Stagecraft.Lang.Semantics;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Fakes;

public sealed class FakeTargetResolver : ITargetResolver
{
    readonly Dictionary<string, Func<ResolvedTarget>> table = new(StringComparer.Ordinal);

    public PixelPoint DefaultTarget { get; set; } = new(300, 200);
    public PixelRect DefaultRect { get; set; } = new(250, 180, 100, 40);

    public void Register(string key, PixelPoint screenPoint, PixelRect? screenRect = null, ElementMetadata? element = null)
    {
        table[key] = () => new ResolvedTarget(
            screenPoint,
            screenRect ?? new PixelRect(screenPoint.X - 20, screenPoint.Y - 10, 40, 20),
            key,
            element ?? new ElementMetadata(key, null, "Custom", null));
    }

    public void RegisterDynamic(string key, Func<ResolvedTarget> factory) => table[key] = factory;

    public Task<ResolvedTarget> ResolveAsync(TargetExpr expr, ResolveContext context, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(expr);
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(ResolveCore(expr, context));
    }

    public Task<PixelRect> ResolveRectAsync(RectExpr expr, ResolveContext context, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(expr);
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(ResolveRectCore(expr, context));
    }

    ResolvedTarget ResolveCore(TargetExpr expr, ResolveContext ctx)
    {
        var key = DescribeTarget(expr);
        if (table.TryGetValue(key, out var fn)) return fn();

        switch (expr)
        {
            case WindowPointTarget wp:
            {
                var x = ctx.WindowBounds.X + EvalCoord(wp.X, ctx.WindowBounds.Width, ctx.WindowDpi);
                var y = ctx.WindowBounds.Y + EvalCoord(wp.Y, ctx.WindowBounds.Height, ctx.WindowDpi);
                var pt = new PixelPoint(x, y);
                return new ResolvedTarget(pt, new PixelRect(x, y, 1, 1), key, null);
            }
            case ScreenPointTarget sp:
            {
                var pt = new PixelPoint((int)Math.Round(sp.X), (int)Math.Round(sp.Y));
                return new ResolvedTarget(pt, new PixelRect(pt.X, pt.Y, 1, 1), key, null);
            }
            case CursorTarget:
                return new ResolvedTarget(ctx.CurrentCursor, new PixelRect(ctx.CurrentCursor.X, ctx.CurrentCursor.Y, 1, 1), "cursor", null);
            case WindowTarget:
            {
                var b = ctx.WindowBounds;
                return new ResolvedTarget(new PixelPoint(b.X + b.Width / 2, b.Y + b.Height / 2), b, "window", null);
            }
            case MarkerTarget m when ctx.Markers.TryGetValue(m.Name, out var decl):
                return ResolveCore(decl.Target, ctx);
            case OffsetTarget off:
            {
                var inner = ResolveCore(off.Inner, ctx);
                var dx = EvalCoord(off.Dx, ctx.WindowBounds.Width, ctx.WindowDpi);
                var dy = EvalCoord(off.Dy, ctx.WindowBounds.Height, ctx.WindowDpi);
                var pt = new PixelPoint(inner.ScreenPoint.X + dx, inner.ScreenPoint.Y + dy);
                return inner with { ScreenPoint = pt, Description = key };
            }
            case BetweenTarget btw:
            {
                var a = ResolveCore(btw.A, ctx);
                var b = ResolveCore(btw.B, ctx);
                var x = (int)Math.Round(a.ScreenPoint.X + (b.ScreenPoint.X - a.ScreenPoint.X) * btw.Fraction);
                var y = (int)Math.Round(a.ScreenPoint.Y + (b.ScreenPoint.Y - a.ScreenPoint.Y) * btw.Fraction);
                return new ResolvedTarget(new PixelPoint(x, y), null, key, null);
            }
            case AnchoredTarget anchored:
            {
                var inner = ResolveCore(anchored.Inner, ctx);
                var rect = inner.ScreenRect ?? DefaultRect;
                var pt = ApplyAnchor(rect, anchored.Anchor, ctx.WindowDpi);
                return inner with { ScreenPoint = pt, Description = key };
            }
            default:
                return new ResolvedTarget(DefaultTarget, DefaultRect, key, new ElementMetadata(key, null, "Control", null));
        }
    }

    PixelRect ResolveRectCore(RectExpr expr, ResolveContext ctx)
    {
        switch (expr)
        {
            case WindowRect:
                return ctx.WindowBounds;
            case LiteralRect lit:
                return new PixelRect(
                    ctx.WindowBounds.X + EvalCoord(lit.X, ctx.WindowBounds.Width, ctx.WindowDpi),
                    ctx.WindowBounds.Y + EvalCoord(lit.Y, ctx.WindowBounds.Height, ctx.WindowDpi),
                    lit.Width,
                    lit.Height);
            case PaddedRect pad:
            {
                var inner = ResolveRectCore(pad.Inner, ctx);
                var p = (int)Math.Round(pad.Padding);
                return new PixelRect(inner.X - p, inner.Y - p, inner.Width + p * 2, inner.Height + p * 2);
            }
            case UnionRect union:
            {
                var rects = union.Parts.Select(p => ResolveRectCore(p, ctx)).ToList();
                if (rects.Count == 0) return DefaultRect;
                var minX = rects.Min(r => r.X);
                var minY = rects.Min(r => r.Y);
                var maxR = rects.Max(r => r.Right);
                var maxB = rects.Max(r => r.Bottom);
                return new PixelRect(minX, minY, maxR - minX, maxB - minY);
            }
            case TargetRect tr:
            {
                var resolved = ResolveCore(tr.Target, ctx);
                return resolved.ScreenRect ?? new PixelRect(resolved.ScreenPoint.X - 20, resolved.ScreenPoint.Y - 10, 40, 20);
            }
            default:
                return DefaultRect;
        }
    }

    static int EvalCoord(Coord c, int span, int dpi) => c.Unit switch
    {
        CoordUnit.Percent => (int)Math.Round(span * (c.Value / 100.0)),
        CoordUnit.Dp => (int)Math.Round(c.Value * (dpi / 96.0)),
        _ => (int)Math.Round(c.Value),
    };

    static PixelPoint ApplyAnchor(PixelRect r, Anchor anchor, int dpi)
    {
        var insetX = anchor.Inset is { } icx ? EvalCoord(icx, r.Width, dpi) : (int)Math.Round(r.Width * 0.10);
        var insetY = anchor.Inset is { } icy ? EvalCoord(icy, r.Height, dpi) : (int)Math.Round(r.Height * 0.10);
        var cx = r.X + r.Width / 2;
        var cy = r.Y + r.Height / 2;

        return anchor.Name switch
        {
            "center" or "middle" => new PixelPoint(cx, cy),
            "top" => new PixelPoint(cx, r.Y + insetY),
            "bottom" => new PixelPoint(cx, r.Bottom - insetY),
            "left" => new PixelPoint(r.X + insetX, cy),
            "right" => new PixelPoint(r.Right - insetX, cy),
            "top-left" => new PixelPoint(r.X + insetX, r.Y + insetY),
            "top-right" => new PixelPoint(r.Right - insetX, r.Y + insetY),
            "bottom-left" => new PixelPoint(r.X + insetX, r.Bottom - insetY),
            "bottom-right" => new PixelPoint(r.Right - insetX, r.Bottom - insetY),
            "header" or "title" => new PixelPoint(cx, r.Y + Math.Min(r.Height / 2, (int)Math.Round(16 * (dpi / 96.0)))),
            "at" when anchor.Fractions.Count >= 2 => new PixelPoint(
                r.X + (int)Math.Round(r.Width * anchor.Fractions[0]),
                r.Y + (int)Math.Round(r.Height * anchor.Fractions[1])),
            _ => new PixelPoint(cx, cy),
        };
    }

    public static string DescribeTarget(TargetExpr expr) => expr switch
    {
        SelectorTarget s => DescribeSelector(s.Selector),
        WindowPointTarget p => $"({FormatCoord(p.X)}, {FormatCoord(p.Y)})",
        ScreenPointTarget s => $"screen({s.X}, {s.Y})",
        MarkerTarget m => "@" + m.Name,
        CursorTarget => "cursor",
        FocusedTarget => "focused",
        WindowTarget => "window",
        AnchoredTarget a => $"{DescribeTarget(a.Inner)}.{a.Anchor.Name}",
        OffsetTarget o => $"{DescribeTarget(o.Inner)} + ({FormatCoord(o.Dx)}, {FormatCoord(o.Dy)})",
        BetweenTarget b => $"between({DescribeTarget(b.A)}, {DescribeTarget(b.B)})",
        _ => expr.ToString() ?? "target",
    };

    static string DescribeSelector(Selector sel) => sel switch
    {
        SimpleSelector s when s.Name is ExactName ex => $"{s.Kind}:\"{ex.Text.Display}\"{(s.Index is { } idx ? $" #{idx}" : "")}",
        SimpleSelector s when s.Name is RegexName rx => $"{s.Kind}:~\"{rx.Pattern}\"{(s.Index is { } idx ? $" #{idx}" : "")}",
        SimpleSelector s => s.Kind,
        ChainSelector c => $"{DescribeSelector(c.Ancestor)} {(c.DirectChild ? ">>" : ">")} {DescribeSelector(c.Descendant)}",
        _ => "ui",
    };

    static string FormatCoord(Coord c) => c.Unit switch
    {
        CoordUnit.Dp => $"{c.Value}dp",
        CoordUnit.Percent => $"{c.Value}%",
        _ => $"{c.Value}",
    };
}

public sealed class FakeWindowController : IWindowController
{
    readonly Dictionary<string, WindowStateInfo> windows = new(StringComparer.Ordinal);
    public List<string> Operations { get; } = [];

    public PixelRect DefaultBounds { get; set; } = new(0, 0, 1600, 960);

    /// <summary>Bounds a window takes when maximized (null: unchanged).</summary>
    public PixelRect? MaximizedBounds { get; set; }

    /// <summary>Whether a target's window is in the foreground (default: always).</summary>
    public Func<string, bool> ForegroundCheck { get; set; } = _ => true;

    /// <summary>Simulates Windows refusing <c>SetForegroundWindow</c> (the foreground lock).</summary>
    public bool RefuseFocus { get; set; }

    /// <summary>Titles reported as visible top-level windows.</summary>
    public List<string> TopLevelTitles { get; } = [];

    public IReadOnlyList<string> GetTopLevelWindowTitles() => [.. TopLevelTitles];

    public bool IsForeground(string targetName) => ForegroundCheck(targetName);

    /// <summary>What is on top at a screen point (default: unknown, so presses are not checked).</summary>
    public Func<PixelPoint, PointerHit> Hit { get; set; } = _ => PointerHit.Unknown;

    public PointerHit HitTest(PixelPoint screenPoint) => Hit(screenPoint);

    public Task<WindowStateInfo> LaunchOrAttachAsync(TargetDecl target, Func<string, string?> interpolate, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(interpolate);
        var bounds = DefaultBounds;
        if (target.Place?.Size is { } sz) bounds = bounds with { Width = sz.W, Height = sz.H };
        if (target.Place?.At is { } at) bounds = bounds with { X = (int)at.X.Value, Y = (int)at.Y.Value };
        var info = new WindowStateInfo(
            target.Name,
            "0x1001",
            target.Name,
            target.Window?.Process ?? (target.Launch is not null ? Path.GetFileName(target.Launch.Render(interpolate)) : "app.exe"),
            target.Launch?.Render(interpolate),
            "1.0.0.0",
            4242,
            bounds,
            96,
            "FakeWindow");
        windows[target.Name] = info;
        Operations.Add($"launch-or-attach:{target.Name}");
        return Task.FromResult(info);
    }

    public Task<WindowStateInfo> LaunchMidScriptAsync(string name, string exePath, string? args, string? cwd, IReadOnlyDictionary<string, string> env, CancellationToken ct = default)
    {
        var info = new WindowStateInfo(name, "0x1002", name, Path.GetFileName(exePath), exePath, "1.0.0.0", 4243, DefaultBounds, 96, "FakeWindow");
        windows[name] = info;
        Operations.Add($"launch:{name}:{exePath}");
        return Task.FromResult(info);
    }

    public Task FocusAsync(string targetName, CancellationToken ct = default)
    {
        Operations.Add($"focus:{targetName}");
        if (RefuseFocus)
        {
            throw new Execution.RunnerException(
                "STG2203",
                $"Windows refused to focus \"{targetName}\" (foreground lock). Click the window once, then retry.");
        }
        return Task.CompletedTask;
    }

    public Task MaximizeAsync(string targetName, CancellationToken ct = default)
    {
        Operations.Add($"maximize:{targetName}");
        if (MaximizedBounds is { } max && windows.TryGetValue(targetName, out var existing))
        {
            windows[targetName] = existing with { Bounds = max };
        }
        return Task.CompletedTask;
    }

    public Task RestoreAsync(string targetName, CancellationToken ct = default)
    {
        Operations.Add($"restore:{targetName}");
        return Task.CompletedTask;
    }

    public Task MinimizeAsync(string targetName, CancellationToken ct = default)
    {
        Operations.Add($"minimize:{targetName}");
        return Task.CompletedTask;
    }

    public Task<PixelRect> PlaceAsync(string targetName, MonitorRef? monitor, WindowPointTarget? at, (int W, int H)? size, CancellationToken ct = default)
    {
        var current = GetWindowState(targetName)?.Bounds ?? DefaultBounds;
        if (at is not null) current = current with { X = (int)at.X.Value, Y = (int)at.Y.Value };
        if (size is { } sz) current = current with { Width = sz.W, Height = sz.H };
        if (windows.TryGetValue(targetName, out var existing)) windows[targetName] = existing with { Bounds = current };
        Operations.Add($"place:{targetName}:{current.X},{current.Y},{current.Width}x{current.Height}");
        return Task.FromResult(current);
    }

    public Task CloseAsync(string targetName, bool force, CancellationToken ct = default)
    {
        Operations.Add($"close:{targetName}:force={force}");
        return Task.CompletedTask;
    }

    public WindowStateInfo? GetWindowState(string targetName) =>
        windows.TryGetValue(targetName, out var info) ? info : null;
}

public sealed class FakeConditionProbe : IConditionProbe
{
    public Func<Condition, ResolveContext, bool> Predicate { get; set; } = (_, _) => true;

    public Task<bool> EvaluateAsync(Condition condition, ResolveContext context, CancellationToken ct = default) =>
        Task.FromResult(Predicate(condition, context));
}

public sealed class FakeShellRunner : IShellRunner
{
    public List<string> Commands { get; } = [];
    public Func<string, ShellCommandResult> Handler { get; set; } = cmd => new ShellCommandResult(0, $"ran: {cmd}", "");

    public Task<ShellCommandResult> RunAsync(string command, string? shell, bool wait, double timeoutSeconds, CancellationToken ct = default)
    {
        Commands.Add(command);
        return Task.FromResult(Handler(command));
    }
}

public sealed class FakeCaptureSource(PixelRect bounds, long firstFrameQpc = 1_000_000_000) : ICaptureSource
{
    public PixelRect CaptureBounds { get; } = bounds;
    public bool Started { get; private set; }
    public bool Stopped { get; private set; }

    public Task<CapturedFrame> StartAndWaitFirstFrameAsync(CancellationToken ct = default)
    {
        Started = true;
        return Task.FromResult(new CapturedFrame(firstFrameQpc, CaptureBounds.Width, CaptureBounds.Height));
    }

    public Task StopAsync(CancellationToken ct = default)
    {
        Stopped = true;
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        Stopped = true;
        return ValueTask.CompletedTask;
    }
}
