using System.Text.RegularExpressions;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Semantics;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Fakes;

namespace Stagecraft.Runner.Resolution;

public sealed record SelectorMatchOutcome(
    UiaElementNode? Matched,
    string? ErrorCode,
    string? ErrorMessage);

/// <summary>
/// Evaluates <see cref="Selector"/> trees by querying an <see cref="IUiaBackend"/>: exact properties become
/// UI Automation conditions, regex names are matched client-side, and built-in role mappings, per-target
/// <c>role</c>/<c>part</c> overrides, offscreen filtering, 1-based <c>#n</c> indexing and ambiguity checks
/// (<c>STG2102</c>) are applied to the results (spec 01 §5, spec 02 §5.2). Suggestions for <c>STG2101</c> are
/// computed only by <see cref="DescribeNotFound"/>, once, when resolution finally gives up.
/// </summary>
public static class SelectorMatcher
{
    public static SelectorMatchOutcome TryMatch(
        Selector selector,
        IUiaBackend uia,
        IReadOnlyList<UiaElementNode> roots,
        ResolveContext context)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(uia);
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(context);

        var matches = Evaluate(selector, uia, roots, isTopLevel: true, directChildrenOnly: false, context, out var hadExplicitIndex);
        if (matches.Count == 1)
        {
            return new SelectorMatchOutcome(matches[0], null, null);
        }

        var selectorText = FakeTargetResolver.DescribeTarget(new SelectorTarget(selector));
        var winName = WindowName(roots, context);
        if (matches.Count > 1 && !hadExplicitIndex)
        {
            var rects = string.Join(", ", matches.Take(5).Select(m =>
                $"\"{m.Name}\" ({m.ControlType}) at [{m.Bounds.X}, {m.Bounds.Y}, {m.Bounds.Width}, {m.Bounds.Height}]"));
            return new SelectorMatchOutcome(
                null,
                "STG2102",
                $"{selectorText} matched {matches.Count} elements in window \"{winName}\" (use #1..#{matches.Count} to disambiguate): {rects}");
        }

        return new SelectorMatchOutcome(null, "STG2101", $"{selectorText} not found in window \"{winName}\"");
    }

    /// <summary>The final <c>STG2101</c> message, with the closest names found in the window (one broad query).</summary>
    public static string DescribeNotFound(Selector selector, IUiaBackend uia, IReadOnlyList<UiaElementNode> roots, ResolveContext context)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(uia);
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(context);
        var selectorText = FakeTargetResolver.DescribeTarget(new SelectorTarget(selector));
        var suffix = BuildSuggestionSuffix(selector, uia, roots, context.Interpolate);
        return $"{selectorText} not found in window \"{WindowName(roots, context)}\" after {context.TimeoutSeconds:0.0}s{suffix}";
    }

    static string WindowName(IReadOnlyList<UiaElementNode> roots, ResolveContext context) =>
        context.TargetWindowName ?? (roots.Count > 0 ? roots[0].Name : "app");

    public static string? GetLeafRoleKind(TargetExpr expr) => expr switch
    {
        SelectorTarget { Selector: SimpleSelector s } => s.Kind,
        SelectorTarget { Selector: ChainSelector c } => GetLeafRoleKind(new SelectorTarget(c.Descendant)),
        AnchoredTarget a => GetLeafRoleKind(a.Inner),
        OffsetTarget o => GetLeafRoleKind(o.Inner),
        _ => null,
    };

    public static UiaElementNode? TryMatchPart(
        IUiaBackend uia,
        UiaElementNode parentNode,
        string roleKind,
        string partName,
        ResolveContext context)
    {
        ArgumentNullException.ThrowIfNull(uia);
        ArgumentNullException.ThrowIfNull(parentNode);
        ArgumentNullException.ThrowIfNull(context);

        var targetDecl = context.TargetDeclaration;
        if (targetDecl is null) return null;

        // `title` is an alias of `header` (spec 01 §5.5)
        var canonicalPart = partName == "title" ? "header" : partName;
        var partDecl = targetDecl.Parts.FirstOrDefault(p =>
            string.Equals(p.Role, roleKind, StringComparison.Ordinal)
            && (string.Equals(p.Part, partName, StringComparison.Ordinal)
                || string.Equals(p.Part, canonicalPart, StringComparison.Ordinal)));
        if (partDecl is null) return null;

        return Evaluate(partDecl.Selector, uia, [parentNode], isTopLevel: false, directChildrenOnly: false, context, out _)
            .FirstOrDefault();
    }

    static List<UiaElementNode> Evaluate(
        Selector selector,
        IUiaBackend uia,
        IReadOnlyList<UiaElementNode> scopes,
        bool isTopLevel,
        bool directChildrenOnly,
        ResolveContext context,
        out bool hadExplicitIndex)
    {
        switch (selector)
        {
            case ChainSelector chain:
            {
                var ancestors = Evaluate(chain.Ancestor, uia, scopes, isTopLevel, directChildrenOnly, context, out _);
                if (ancestors.Count == 0)
                {
                    hadExplicitIndex = false;
                    return [];
                }
                return Evaluate(chain.Descendant, uia, ancestors, isTopLevel: false, chain.DirectChild, context, out hadExplicitIndex);
            }
            case SimpleSelector simple:
            {
                var expanded = RoleOverrides.Expand(simple, context.TargetDeclaration);
                if (expanded is not SimpleSelector sel)
                {
                    return Evaluate(expanded, uia, scopes, isTopLevel, directChildrenOnly, context, out hadExplicitIndex);
                }

                var includeOffscreen = sel.Index.HasValue;
                hadExplicitIndex = includeOffscreen;
                var query = BuildQuery(sel, context.Interpolate);
                var matched = new List<UiaElementNode>();
                foreach (var scope in scopes)
                {
                    // `window:"x"` may be the searched top-level window itself.
                    if (isTopLevel && sel.Kind == "window" && query.Matches(scope) && MatchesSimple(scope, sel, context.Interpolate, includeOffscreen))
                    {
                        matched.Add(scope);
                    }
                    matched.AddRange(uia.FindAll(scope, directChildrenOnly, query)
                        .Where(node => MatchesSimple(node, sel, context.Interpolate, includeOffscreen)));
                }

                if (sel.Index is { } idx)
                {
                    return idx >= 1 && idx <= matched.Count ? [matched[idx - 1]] : [];
                }
                return matched;
            }
            default:
                hadExplicitIndex = false;
                return [];
        }
    }

    /// <summary>The exact parts of a selector that UI Automation can filter on; regex parts are left to the client.</summary>
    public static UiaQuery BuildQuery(SimpleSelector sel, Func<string, string?> interpolate)
    {
        ArgumentNullException.ThrowIfNull(sel);
        ArgumentNullException.ThrowIfNull(interpolate);
        IReadOnlyList<string>? types = null;
        if (!string.Equals(sel.Kind, "ui", StringComparison.Ordinal)
            && SelectorVocabulary.RoleControlTypes.TryGetValue(sel.Kind, out var roleTypes))
        {
            types = roleTypes;
        }
        if (sel.Attributes.TryGetValue("type", out var typeMatch) && typeMatch is ExactName exactType)
        {
            types = [exactType.Text.Render(interpolate).Trim()];
        }

        var name = Exact(sel.Name, interpolate)
                   ?? (sel.Attributes.TryGetValue("name", out var nm) ? Exact(nm, interpolate) : null);
        return new UiaQuery(
            types,
            name,
            sel.Attributes.TryGetValue("id", out var id) ? Exact(id, interpolate) : null,
            sel.Attributes.TryGetValue("class", out var cls) ? Exact(cls, interpolate) : null,
            sel.Attributes.TryGetValue("help", out var help) ? Exact(help, interpolate) : null);
    }

    static string? Exact(NameMatch? match, Func<string, string?> interpolate) =>
        match is ExactName ex ? ex.Text.Render(interpolate).Trim() : null;

    static bool MatchesSimple(UiaElementNode node, SimpleSelector sel, Func<string, string?> interpolate, bool includeOffscreen)
    {
        if (!includeOffscreen && node.IsOffscreen)
        {
            return false;
        }

        // 1. Role control-type constraint (when Kind != "ui")
        if (!string.Equals(sel.Kind, "ui", StringComparison.Ordinal)
            && SelectorVocabulary.RoleControlTypes.TryGetValue(sel.Kind, out var allowedTypes)
            && !allowedTypes.Any(t => string.Equals(t, node.ControlType, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        // 2. Primary name match (`ui:"Name"` or `button:~"^Save"`)
        if (sel.Name is not null && !MatchesField(node.Name.Trim(), sel.Name, interpolate))
        {
            return false;
        }

        // 3. Attribute matches (`name`, `id`, `type`, `class`, `help`)
        foreach (var (attr, match) in sel.Attributes)
        {
            var actual = attr switch
            {
                "name" => node.Name.Trim(),
                "id" => node.AutomationId ?? "",
                "type" => node.ControlType,
                "class" => node.ClassName ?? "",
                "help" => node.HelpText ?? "",
                _ => "",
            };
            if (!MatchesField(actual, match, interpolate, ignoreCase: attr == "type"))
            {
                return false;
            }
        }

        return true;
    }

    static bool MatchesField(string actual, NameMatch expected, Func<string, string?> interpolate, bool ignoreCase = false)
    {
        switch (expected)
        {
            case ExactName ex:
            {
                var target = ex.Text.Render(interpolate).Trim();
                return string.Equals(actual, target, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
            }
            case RegexName rx:
            {
                var opts = RegexOptions.CultureInvariant | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None);
                return Regex.IsMatch(actual, rx.Pattern, opts);
            }
            default:
                return true;
        }
    }

    static string BuildSuggestionSuffix(Selector selector, IUiaBackend uia, IReadOnlyList<UiaElementNode> roots, Func<string, string?> interpolate)
    {
        var searchedName = ExtractSearchedName(selector, interpolate);
        if (string.IsNullOrWhiteSpace(searchedName) || roots.Count == 0) return "";

        // One broad query over the main window only (popups rarely hold the intended name).
        var namedElements = uia.FindAll(roots[0], childrenOnly: false, UiaQuery.Any)
            .Where(e => !string.IsNullOrWhiteSpace(e.Name))
            .Select(e => (Name: e.Name.Trim(), e.ControlType))
            .DistinctBy(e => (e.Name, e.ControlType))
            .ToList();
        if (namedElements.Count == 0) return "";

        var ranked = namedElements
            .Select(e => (
                e.Name,
                e.ControlType,
                Distance: Suggest.Distance(searchedName, e.Name),
                IsPrefixOrContains: e.Name.StartsWith(searchedName, StringComparison.OrdinalIgnoreCase)
                                    || searchedName.StartsWith(e.Name, StringComparison.OrdinalIgnoreCase)))
            .Where(x => x.Distance <= 3 || (searchedName.Length >= 3 && x.IsPrefixOrContains))
            .OrderBy(x => x.Distance)
            .ThenBy(x => x.Name.Length)
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .Take(5)
            .Select(x => $"\"{x.Name}\" ({x.ControlType})")
            .ToList();

        return ranked.Count > 0 ? $"; did you mean: {string.Join(", ", ranked)}" : "";
    }

    static string? ExtractSearchedName(Selector sel, Func<string, string?> interpolate) => sel switch
    {
        SimpleSelector { Name: ExactName ex } => ex.Text.Render(interpolate),
        SimpleSelector s when s.Attributes.TryGetValue("name", out var nm) && nm is ExactName ex => ex.Text.Render(interpolate),
        ChainSelector c => ExtractSearchedName(c.Descendant, interpolate),
        _ => null,
    };
}
