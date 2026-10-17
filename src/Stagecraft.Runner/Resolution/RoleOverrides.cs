using System.Text.RegularExpressions;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;

namespace Stagecraft.Runner.Resolution;

/// <summary>Expands per-target <c>role</c> templates (<c>role tab = ui[..., name={name}]</c>, spec 01 §5.3).</summary>
static class RoleOverrides
{
    public static Selector Expand(SimpleSelector simple, TargetDecl? targetDecl)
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

        var substituted = Substitute(template, nameArg);
        if (simple.Index.HasValue && substituted is SimpleSelector subSimple && !subSimple.Index.HasValue)
        {
            return subSimple with { Index = simple.Index };
        }
        return substituted;
    }

    static Selector Substitute(Selector template, string? nameArg)
    {
        switch (template)
        {
            case SimpleSelector s:
            {
                var newAttrs = new Dictionary<string, NameMatch>(StringComparer.Ordinal);
                foreach (var (k, v) in s.Attributes)
                {
                    if (SubstituteName(v, nameArg) is { } subVal) newAttrs[k] = subVal;
                }
                return new SimpleSelector(s.Kind, SubstituteName(s.Name, nameArg), newAttrs, s.Index);
            }
            case ChainSelector c:
                return new ChainSelector(Substitute(c.Ancestor, nameArg), c.DirectChild, Substitute(c.Descendant, nameArg));
            default:
                return template;
        }
    }

    static NameMatch? SubstituteName(NameMatch? match, string? nameArg)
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
}
