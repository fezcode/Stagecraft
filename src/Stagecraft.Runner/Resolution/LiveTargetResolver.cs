using Stagecraft.Lang.Semantics;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Resolution;

/// <summary>
/// Full target and rectangle resolver combining <see cref="SelectorMatcher"/> (with 50 ms retry loop on
/// <see cref="ITakeClock"/>) with window/screen coordinates, markers, anchors, parts, offsets, and <c>between</c>
/// interpolation (spec 01 §5, spec 02 §5.2).
/// </summary>
public sealed class LiveTargetResolver(IUiaBackend uiaBackend, ITakeClock clock) : ITargetResolver
{
    public async Task<ResolvedTarget> ResolveAsync(TargetExpr expr, ResolveContext context, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(expr);
        ArgumentNullException.ThrowIfNull(context);
        var (resolved, _) = await ResolveWithNodeAsync(expr, context, ct).ConfigureAwait(false);
        return resolved;
    }

    public async Task<PixelRect> ResolveRectAsync(RectExpr expr, ResolveContext context, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(expr);
        ArgumentNullException.ThrowIfNull(context);

        switch (expr)
        {
            case WindowRect:
                return context.WindowBounds;
            case LiteralRect lit:
                return new PixelRect(
                    context.WindowBounds.X + EvalCoord(lit.X, context.WindowBounds.Width, context.WindowDpi),
                    context.WindowBounds.Y + EvalCoord(lit.Y, context.WindowBounds.Height, context.WindowDpi),
                    lit.Width,
                    lit.Height);
            case PaddedRect pad:
            {
                var inner = await ResolveRectAsync(pad.Inner, context, ct).ConfigureAwait(false);
                var p = (int)Math.Round(pad.Padding);
                return new PixelRect(inner.X - p, inner.Y - p, inner.Width + p * 2, inner.Height + p * 2);
            }
            case UnionRect union:
            {
                var rects = new List<PixelRect>(union.Parts.Count);
                foreach (var part in union.Parts)
                {
                    rects.Add(await ResolveRectAsync(part, context, ct).ConfigureAwait(false));
                }
                if (rects.Count == 0) return context.WindowBounds;
                var minX = rects.Min(r => r.X);
                var minY = rects.Min(r => r.Y);
                var maxR = rects.Max(r => r.Right);
                var maxB = rects.Max(r => r.Bottom);
                return new PixelRect(minX, minY, maxR - minX, maxB - minY);
            }
            case TargetRect tr:
            {
                var res = await ResolveAsync(tr.Target, context, ct).ConfigureAwait(false);
                return res.ScreenRect ?? new PixelRect(res.ScreenPoint.X - 20, res.ScreenPoint.Y - 10, 40, 20);
            }
            default:
                return context.WindowBounds;
        }
    }

    async Task<(ResolvedTarget Target, UiaElementNode? Node)> ResolveWithNodeAsync(
        TargetExpr expr,
        ResolveContext ctx,
        CancellationToken ct)
    {
        var desc = FakeTargetResolver.DescribeTarget(expr);

        switch (expr)
        {
            case SelectorTarget sel:
                return await ResolveSelectorWithRetryAsync(sel.Selector, desc, ctx, ct).ConfigureAwait(false);

            case WindowPointTarget wp:
            {
                var x = ctx.WindowBounds.X + EvalCoord(wp.X, ctx.WindowBounds.Width, ctx.WindowDpi);
                var y = ctx.WindowBounds.Y + EvalCoord(wp.Y, ctx.WindowBounds.Height, ctx.WindowDpi);
                var pt = new PixelPoint(x, y);
                return (new ResolvedTarget(pt, new PixelRect(x, y, 1, 1), desc, null), null);
            }

            case ScreenPointTarget sp:
            {
                var pt = new PixelPoint((int)Math.Round(sp.X), (int)Math.Round(sp.Y));
                return (new ResolvedTarget(pt, new PixelRect(pt.X, pt.Y, 1, 1), desc, null), null);
            }

            case CursorTarget:
                return (new ResolvedTarget(ctx.CurrentCursor, new PixelRect(ctx.CurrentCursor.X, ctx.CurrentCursor.Y, 1, 1), "cursor", null), null);

            case WindowTarget:
            {
                var b = ctx.WindowBounds;
                var center = new PixelPoint(b.X + b.Width / 2, b.Y + b.Height / 2);
                return (new ResolvedTarget(center, b, "window", null), null);
            }

            case FocusedTarget:
            {
                var focused = uiaBackend.GetFocusedElement();
                if (focused is null)
                {
                    throw new RunnerException("STG2101", "No UI element currently has keyboard focus");
                }
                var b = focused.Bounds;
                var center = new PixelPoint(b.X + b.Width / 2, b.Y + b.Height / 2);
                return (new ResolvedTarget(center, b, "focused", focused.ToMetadata()), focused);
            }

            case MarkerTarget m:
            {
                if (!ctx.Markers.TryGetValue(m.Name, out var decl))
                {
                    throw new RunnerException("STG0401", $"Marker `@{m.Name}` is not defined");
                }
                var (inner, node) = await ResolveWithNodeAsync(decl.Target, ctx, ct).ConfigureAwait(false);
                return (inner with { Description = desc }, node);
            }

            case AnchoredTarget anchored:
            {
                var (inner, innerNode) = await ResolveWithNodeAsync(anchored.Inner, ctx, ct).ConfigureAwait(false);
                var anchorName = anchored.Anchor.Name;

                // Check for a `part <part> of <role> = <selector>` override when anchoring `.header` or `.title`
                if (anchorName is "header" or "title" && innerNode is not null)
                {
                    var roleKind = SelectorMatcher.GetLeafRoleKind(anchored.Inner);
                    if (roleKind is not null)
                    {
                        var partNode = SelectorMatcher.TryMatchPart(uiaBackend, innerNode, roleKind, anchorName, ctx);
                        if (partNode is not null)
                        {
                            var pb = partNode.Bounds;
                            var pt = new PixelPoint(pb.X + pb.Width / 2, pb.Y + pb.Height / 2);
                            return (
                                new ResolvedTarget(pt, pb, desc, partNode.ToMetadata(), inner.Retries),
                                partNode);
                        }
                    }
                }

                var rect = inner.ScreenRect ?? new PixelRect(inner.ScreenPoint.X - 20, inner.ScreenPoint.Y - 10, 40, 20);
                var (anchorPoint, anchorRect) = ApplyAnchor(rect, anchored.Anchor, ctx.WindowDpi);
                return (inner with { ScreenPoint = anchorPoint, ScreenRect = anchorRect, Description = desc }, innerNode);
            }

            case OffsetTarget off:
            {
                var (inner, node) = await ResolveWithNodeAsync(off.Inner, ctx, ct).ConfigureAwait(false);
                var dx = EvalCoord(off.Dx, ctx.WindowBounds.Width, ctx.WindowDpi);
                var dy = EvalCoord(off.Dy, ctx.WindowBounds.Height, ctx.WindowDpi);
                var pt = new PixelPoint(inner.ScreenPoint.X + dx, inner.ScreenPoint.Y + dy);
                return (inner with { ScreenPoint = pt, Description = desc }, node);
            }

            case BetweenTarget btw:
            {
                var (a, _) = await ResolveWithNodeAsync(btw.A, ctx, ct).ConfigureAwait(false);
                var (b, _) = await ResolveWithNodeAsync(btw.B, ctx, ct).ConfigureAwait(false);
                var x = (int)Math.Round(a.ScreenPoint.X + (b.ScreenPoint.X - a.ScreenPoint.X) * btw.Fraction);
                var y = (int)Math.Round(a.ScreenPoint.Y + (b.ScreenPoint.Y - a.ScreenPoint.Y) * btw.Fraction);
                return (new ResolvedTarget(new PixelPoint(x, y), null, desc, null, Math.Max(a.Retries, b.Retries)), null);
            }

            default:
                throw new RunnerException("STG2101", $"Unsupported target expression `{desc}`");
        }
    }

    async Task<(ResolvedTarget Target, UiaElementNode Node)> ResolveSelectorWithRetryAsync(
        Selector selector,
        string description,
        ResolveContext ctx,
        CancellationToken ct)
    {
        var timeout = Math.Max(0.0, ctx.TimeoutSeconds);
        var deadline = clock.Elapsed + timeout;
        var retries = 0;

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            // Fresh roots and a fresh query on every attempt: elements are never reused across attempts or statements.
            var roots = uiaBackend.GetSearchRoots(ctx.WindowHwnd);
            if (roots.Count > 0)
            {
                var outcome = SelectorMatcher.TryMatch(selector, uiaBackend, roots, ctx);
                if (outcome.Matched is { } matched)
                {
                    var b = matched.Bounds;
                    var center = new PixelPoint(b.X + b.Width / 2, b.Y + b.Height / 2);
                    return (
                        new ResolvedTarget(center, b, description, matched.ToMetadata(), retries),
                        matched);
                }

                // Ambiguity (`STG2102`) fails immediately without waiting for timeout
                if (outcome.ErrorCode == "STG2102")
                {
                    throw new RunnerException("STG2102", outcome.ErrorMessage!);
                }

                if (clock.Elapsed >= deadline - 1e-9)
                {
                    throw new RunnerException("STG2101", SelectorMatcher.DescribeNotFound(selector, uiaBackend, roots, ctx));
                }
            }
            else if (clock.Elapsed >= deadline - 1e-9)
            {
                throw new RunnerException("STG2101", $"Target window `{ctx.TargetWindowName ?? "app"}` UI Automation tree is not available for `{description}`");
            }

            retries++;
            await clock.DelayAsync(0.05, ct).ConfigureAwait(false);
        }
    }

    static int EvalCoord(Coord c, int span, int dpi) => c.Unit switch
    {
        CoordUnit.Percent => (int)Math.Round(span * (c.Value / 100.0)),
        CoordUnit.Dp => (int)Math.Round(c.Value * (dpi / 96.0)),
        _ => (int)Math.Round(c.Value),
    };

    static (PixelPoint Point, PixelRect Rect) ApplyAnchor(PixelRect r, Anchor anchor, int dpi)
    {
        var insetX = anchor.Inset is { } icx ? EvalCoord(icx, r.Width, dpi) : (int)Math.Round(r.Width * 0.10);
        var insetY = anchor.Inset is { } icy ? EvalCoord(icy, r.Height, dpi) : (int)Math.Round(r.Height * 0.10);
        var cx = r.X + r.Width / 2;
        var cy = r.Y + r.Height / 2;

        if (anchor.Name is "header" or "title")
        {
            var bandHeight = Math.Min(r.Height, (int)Math.Round(32 * (dpi / 96.0)));
            var headerRect = new PixelRect(r.X, r.Y, r.Width, bandHeight);
            return (new PixelPoint(cx, r.Y + bandHeight / 2), headerRect);
        }

        var pt = anchor.Name switch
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
            "at" when anchor.Fractions.Count >= 2 => new PixelPoint(
                r.X + (int)Math.Round(r.Width * anchor.Fractions[0]),
                r.Y + (int)Math.Round(r.Height * anchor.Fractions[1])),
            _ => new PixelPoint(cx, cy),
        };
        return (pt, r);
    }
}
