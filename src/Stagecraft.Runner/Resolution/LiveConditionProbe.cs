using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Stagecraft.Lang.Semantics;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;

namespace Stagecraft.Runner.Resolution;

/// <summary>
/// Evaluates <see cref="Condition"/> trees for <c>wait until</c> and <c>ready when</c> against
/// <see cref="IUiaBackend"/>, the real top-level windows, the capture's content changes and the filesystem
/// (spec 01 §7.5).
/// <list type="bullet">
/// <item><c>window "title"</c> matches a visible top-level window title exactly; a title starting with <c>~</c>
/// is a regular expression (<c>window "~^Merge" open</c>).</item>
/// <item><c>idle d</c> is true once the capture saw no content change for <c>d</c>. Without a capture (rehearse,
/// the ready-wait) it degrades to a plain wait of <c>d</c> from the first evaluation in that step.</item>
/// <item><c>text = "…"</c> is an exact (trimmed) match of the element's name or value; <c>text ~</c> is a regex.</item>
/// <item>A selector that matches several elements is an <c>STG2102</c> error, not "false".</item>
/// </list>
/// </summary>
public sealed class LiveConditionProbe(IUiaBackend uiaBackend, IWindowController windowController, ITakeClock? clock = null) : IConditionProbe
{
    readonly ITakeClock fallbackClock = clock ?? new QpcTakeClock();
    readonly ConcurrentDictionary<(string Step, IdleCondition Condition), double> idleStarts = new();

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
                var isOpen = windowController.GetTopLevelWindowTitles().Any(t => TitleMatches(t, title));
                return winCond.Open ? isOpen : !isOpen;
            }

            case FileExistsCondition fileCond:
            {
                var path = fileCond.Path.Render(context.Interpolate);
                return File.Exists(path) || Directory.Exists(path);
            }

            case IdleCondition idle:
                return EvaluateIdle(idle, context);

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

    static bool TitleMatches(string actual, string expected) =>
        expected.StartsWith('~')
            ? Regex.IsMatch(actual, expected[1..], RegexOptions.CultureInvariant)
            : string.Equals(actual, expected, StringComparison.Ordinal);

    bool EvaluateIdle(IdleCondition idle, ResolveContext context)
    {
        if (context.SecondsSinceContentChange?.Invoke() is { } since)
        {
            return since >= idle.Seconds - 1e-9;
        }

        // No capture: a documented plain wait of `d`, counted from this step's first evaluation.
        var now = fallbackClock.Elapsed;
        var start = idleStarts.GetOrAdd((context.StepId, idle), now);
        return now - start >= idle.Seconds - 1e-9;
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
        var trimmed = needle.Trim();
        return haystacks.Any(h => string.Equals(h.Trim(), trimmed, StringComparison.Ordinal));
    }

    UiaElementNode? FindTargetNode(TargetExpr target, ResolveContext context)
    {
        while (true)
        {
            switch (target)
            {
                case AnchoredTarget a:
                    target = a.Inner;
                    continue;
                case OffsetTarget o:
                    target = o.Inner;
                    continue;
                case MarkerTarget m when context.Markers.TryGetValue(m.Name, out var decl):
                    target = decl.Target;
                    continue;
            }
            break;
        }

        if (target is FocusedTarget) return uiaBackend.GetFocusedElement();
        if (target is not SelectorTarget sel) return null;

        var roots = uiaBackend.GetSearchRoots(context.WindowHwnd);
        if (roots.Count == 0) return null;
        var outcome = SelectorMatcher.TryMatch(sel.Selector, uiaBackend, roots, context);
        if (outcome.ErrorCode == "STG2102")
        {
            throw new RunnerException("STG2102", outcome.ErrorMessage!);
        }
        return outcome.Matched;
    }
}
