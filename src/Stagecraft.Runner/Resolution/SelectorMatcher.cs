using System.Text.RegularExpressions;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;

namespace Stagecraft.Runner.Resolution;

public sealed record SelectorMatchOutcome(
    UiaElementNode? Matched,
    string? ErrorCode,
    string? ErrorMessage);

/// <summary>
/// Evaluates <see cref="Selector"/> trees against a <see cref="UiaElementNode"/> root, applying built-in role mappings,
/// per-target <c>role</c> and <c>part</c> overrides, offscreen filtering, 1-based <c>#n</c> indexing, ambiguity
/// checks (<c>STG2102</c>), and Levenshtein + prefix suggestions (<c>STG2101</c>) (spec 01 §5, spec 02 §5.2).
/// </summary>
public static class SelectorMatcher
{
    public static SelectorMatchOutcome TryMatch(
        Selector selector,
        UiaElementNode root,
        ResolveContext context)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(context);

        var matches = EvaluateSelector(selector, [root], directChildrenOnly: false, context, out var hadExplicitIndex);
        if (matches.Count == 1)
        {
            return new SelectorMatchOutcome(matches[0], null, null);
        }

        var selectorText = FakeTargetResolver.DescribeTarget(new SelectorTarget(selector));
        var winName = context.TargetWindowName ?? root.Name;

        if (matches.Count > 1 && !hadExplicitIndex)
        {
            var rects = string.Join(", ", matches.Take(5).Select(m =>
                $"\"{m.Name}\" ({m.ControlType}) at [{m.Bounds.X}, {m.Bounds.Y}, {m.Bounds.Width}, {m.Bounds.Height}]"));
            return new SelectorMatchOutcome(
                null,
                "STG2102",
                $"{selectorText} matched {matches.Count} elements in window \"{winName}\" (use #1..#{matches.Count} to disambiguate): {rects}");
        }

        var suggestionSuffix = BuildSuggestionSuffix(selector, root, context.Interpolate);
        return new SelectorMatchOutcome(
            null,
            "STG2101",
            $"{selectorText} not found in window \"{winName}\" after {context.TimeoutSeconds:0.0}s{suggestionSuffix}");
    }

    public static string? GetLeafRoleKind(TargetExpr expr) => expr switch
    {
        SelectorTarget { Selector: SimpleSelector s } => s.Kind,
        SelectorTarget { Selector: ChainSelector c } => GetLeafRoleKind(new SelectorTarget(c.Descendant)),
        AnchoredTarget a => GetLeafRoleKind(a.Inner),
        OffsetTarget o => GetLeafRoleKind(o.Inner),
        _ => null,
    };

    public static UiaElementNode? TryMatchPart(
        UiaElementNode parentNode,
        string roleKind,
        string partName,
        ResolveContext context)
    {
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

        var matches = EvaluateSelector(partDecl.Selector, [parentNode], directChildrenOnly: false, context, out _);
        return matches.FirstOrDefault();
    }

    static List<UiaElementNode> EvaluateSelector(
        Selector selector,
        IReadOnlyList<UiaElementNode> scopeRoots,
        bool directChildrenOnly,
        ResolveContext context,
        out bool hadExplicitIndex)
    {
        switch (selector)
        {
            case ChainSelector chain:
            {
                var ancestors = EvaluateSelector(chain.Ancestor, scopeRoots, directChildrenOnly, context, out _);
                if (ancestors.Count == 0)
                {
                    hadExplicitIndex = false;
                    return [];
                }
                return EvaluateSelector(chain.Descendant, ancestors, chain.DirectChild, context, out hadExplicitIndex);
            }
            case SimpleSelector simple:
            {
                var expanded = ExpandRoleOverride(simple, context.TargetDeclaration);
                if (expanded is not SimpleSelector expandedSimple)
                {
                    return EvaluateSelector(expanded, scopeRoots, directChildrenOnly, context, out hadExplicitIndex);
                }

                var includeOffscreen = expandedSimple.Index.HasValue;
                hadExplicitIndex = includeOffscreen;
                var candidates = CollectScopeCandidates(scopeRoots, directChildrenOnly, includeRootWhenSelfWindow: expandedSimple.Kind == "window");
                var matched = candidates
                    .Where(node => MatchesSimple(node, expandedSimple, context.Interpolate, includeOffscreen))
                    .ToList();

                if (expandedSimple.Index is { } idx)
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

    static Selector ExpandRoleOverride(SimpleSelector simple, TargetDecl? targetDecl)
    {
        if (targetDecl is null || !targetDecl.Roles.TryGetValue(simple.Kind, out var template))
        {
            return simple;
        }

        var nameArg = simple.Name switch
        {
            ExactName ex => ex.Text.Display,
            RegexName rx => rx.Pattern,
            _ => null,
        };

        var substituted = SubstituteParameter(template, nameArg);
        if (simple.Index.HasValue && substituted is SimpleSelector subSimple && !subSimple.Index.HasValue)
        {
            return subSimple with { Index = simple.Index };
        }
        return substituted;
    }

    static Selector SubstituteParameter(Selector template, string? nameArg)
    {
        switch (template)
        {
            case SimpleSelector s:
            {
                var newName = SubstituteNameMatch(s.Name, nameArg);
                var newAttrs = new Dictionary<string, NameMatch>(StringComparer.Ordinal);
                foreach (var (k, v) in s.Attributes)
                {
                    if (SubstituteNameMatch(v, nameArg) is { } subVal)
                    {
                        newAttrs[k] = subVal;
                    }
                }
                return new SimpleSelector(s.Kind, newName, newAttrs, s.Index);
            }
            case ChainSelector c:
                return new ChainSelector(
                    SubstituteParameter(c.Ancestor, nameArg),
                    c.DirectChild,
                    SubstituteParameter(c.Descendant, nameArg));
            default:
                return template;
        }
    }

    static NameMatch? SubstituteNameMatch(NameMatch? match, string? nameArg)
    {
        if (match is null || nameArg is null) return match;
        return match switch
        {
            ParameterName => new ExactName(StringLiteral.Constant(nameArg)),
            ExactName ex => new ExactName(ex.Text.Substitute(p => p == "name" ? StringLiteral.Constant(nameArg) : null)),
            RegexName rx when rx.Pattern.Contains("{name}", StringComparison.Ordinal) =>
                new RegexName(rx.Pattern.Replace("{name}", Regex.Escape(nameArg), StringComparison.Ordinal)),
            _ => match,
        };
    }

    static List<UiaElementNode> CollectScopeCandidates(
        IReadOnlyList<UiaElementNode> scopeRoots,
        bool directChildrenOnly,
        bool includeRootWhenSelfWindow)
    {
        var list = new List<UiaElementNode>();
        foreach (var root in scopeRoots)
        {
            if (includeRootWhenSelfWindow)
            {
                list.Add(root);
            }
            if (directChildrenOnly)
            {
                list.AddRange(root.ChildNodes);
            }
            else
            {
                list.AddRange(root.EnumerateDescendants());
            }
        }
        return list;
    }

    static bool MatchesSimple(UiaElementNode node, SimpleSelector sel, Func<string, string?> interpolate, bool includeOffscreen)
    {
        if (!includeOffscreen && node.IsOffscreen)
        {
            return false;
        }

        // 1. Role control-type constraint (when Kind != "ui")
        if (!string.Equals(sel.Kind, "ui", StringComparison.Ordinal)
            && SelectorVocabulary.RoleControlTypes.TryGetValue(sel.Kind, out var allowedTypes))
        {
            if (!allowedTypes.Any(t => string.Equals(t, node.ControlType, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }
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
            var caseInsensitive = attr == "type";
            if (!MatchesField(actual, match, interpolate, caseInsensitive))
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

    static string BuildSuggestionSuffix(Selector selector, UiaElementNode root, Func<string, string?> interpolate)
    {
        var searchedName = ExtractSearchedName(selector, interpolate);
        if (string.IsNullOrWhiteSpace(searchedName)) return "";

        var namedElements = root.EnumerateDescendants()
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
