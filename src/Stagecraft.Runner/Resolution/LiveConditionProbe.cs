using System.Text.RegularExpressions;
using Stagecraft.Lang.Semantics;
using Stagecraft.Runner.Abstractions;

namespace Stagecraft.Runner.Resolution;

/// <summary>
/// Evaluates <see cref="Condition"/> trees for <c>wait until</c> and <c>ready when</c> against
/// <see cref="IUiaBackend"/>, <see cref="IWindowController"/>, and the filesystem (spec 01 §7.5).
/// </summary>
public sealed class LiveConditionProbe(IUiaBackend uiaBackend, IWindowController windowController) : IConditionProbe
{
    public async Task<bool> EvaluateAsync(Condition condition, ResolveContext context, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(condition);
        ArgumentNullException.ThrowIfNull(context);

        switch (condition)
        {
            case ElementCondition elemCond:
                return EvaluateElementCondition(elemCond, context);

            case TextCondition textCond:
                return EvaluateTextCondition(textCond, context);

            case WindowCondition winCond:
            {
                var title = winCond.Title.Render(context.Interpolate);
                var state = windowController.GetWindowState(title);
                var isOpen = state is not null;
                return winCond.Open ? isOpen : !isOpen;
            }

            case FileExistsCondition fileCond:
            {
                var path = fileCond.Path.Render(context.Interpolate);
                return File.Exists(path) || Directory.Exists(path);
            }

            case IdleCondition:
                return true;

            case NotCondition notCond:
                return !await EvaluateAsync(notCond.Inner, context, ct).ConfigureAwait(false);

            case AndCondition andCond:
                return await EvaluateAsync(andCond.Left, context, ct).ConfigureAwait(false)
                       && await EvaluateAsync(andCond.Right, context, ct).ConfigureAwait(false);

            case OrCondition orCond:
                return await EvaluateAsync(orCond.Left, context, ct).ConfigureAwait(false)
                       || await EvaluateAsync(orCond.Right, context, ct).ConfigureAwait(false);

            default:
                return false;
        }
    }

    bool EvaluateElementCondition(ElementCondition cond, ResolveContext context)
    {
        var node = FindTargetNode(cond.Target, context);
        return cond.State switch
        {
            ElementState.Visible => node is not null && !node.IsOffscreen && node.Bounds.Width > 0 && node.Bounds.Height > 0,
            ElementState.Hidden => node is null || node.IsOffscreen || node.Bounds.Width <= 0 || node.Bounds.Height <= 0,
            ElementState.Enabled => node is not null && node.IsEnabled,
            ElementState.Focused => node is not null && node.HasKeyboardFocus,
            _ => false,
        };
    }

    bool EvaluateTextCondition(TextCondition cond, ResolveContext context)
    {
        var node = FindTargetNode(cond.Target, context);
        if (node is null) return false;

        var needle = cond.Text.Render(context.Interpolate);
        var haystacks = new[] { node.Name, node.ValueText }.Where(s => !string.IsNullOrEmpty(s)).Select(s => s!);

        if (cond.IsRegex)
        {
            return haystacks.Any(h => Regex.IsMatch(h, needle, RegexOptions.CultureInvariant));
        }
        return haystacks.Any(h => h.Contains(needle, StringComparison.Ordinal));
    }

    UiaElementNode? FindTargetNode(TargetExpr target, ResolveContext context)
    {
        while (target is AnchoredTarget { Inner: var a } || target is OffsetTarget { Inner: var o } && (a = o) is not null)
        {
            target = target is AnchoredTarget at ? at.Inner : ((OffsetTarget)target).Inner;
        }

        if (target is MarkerTarget m && context.Markers.TryGetValue(m.Name, out var decl))
        {
            target = decl.Target;
        }

        if (target is SelectorTarget sel)
        {
            var root = uiaBackend.GetWindowRoot(context.WindowHwnd);
            if (root is null) return null;
            return SelectorMatcher.TryMatch(sel.Selector, root, context).Matched;
        }

        return null;
    }
}
