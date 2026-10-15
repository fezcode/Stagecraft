using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;

namespace Stagecraft.Lang.Binding;

/// <summary>
/// <code>
/// or      := and ('or' and)*
/// and     := unary ('and' unary)*
/// unary   := 'not' unary | primary
/// primary := 'idle' DURATION | 'file' STRING 'exists' | 'window' STRING ('open'|'closed')
///          | TARGET ('visible'|'hidden'|'enabled'|'focused') | TARGET 'text' ('='|'~') STRING
/// </code>
/// </summary>
public static class ConditionBinder
{
    const string Help = "expected a condition such as `ui:\"Save\" visible`, `field:\"x\" text = \"…\"`, `window \"…\" open`, `idle 500ms` or `file \"…\" exists`";

    public static Condition? Bind(TermCursor c, BindContext ctx)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(ctx);
        return Or(c, ctx);
    }

    static Condition? Or(TermCursor c, BindContext ctx)
    {
        var left = And(c, ctx);
        while (left is not null && c.IsWord("or"))
        {
            c.Take();
            var right = And(c, ctx);
            if (right is null) return null;
            left = new OrCondition(left, right);
        }
        return left;
    }

    static Condition? And(TermCursor c, BindContext ctx)
    {
        var left = Unary(c, ctx);
        while (left is not null && c.IsWord("and"))
        {
            c.Take();
            var right = Unary(c, ctx);
            if (right is null) return null;
            left = new AndCondition(left, right);
        }
        return left;
    }

    static Condition? Unary(TermCursor c, BindContext ctx)
    {
        if (c.IsWord("not"))
        {
            c.Take();
            return Unary(c, ctx) is { } inner ? new NotCondition(inner) : null;
        }
        return Primary(c, ctx);
    }

    static Condition? Primary(TermCursor c, BindContext ctx)
    {
        var at = c.Current;
        if (at is null)
        {
            ctx.Diagnostics.Error(DiagnosticCodes.MissingArgument, default, Help);
            return null;
        }
        if (c.IsWord("idle"))
        {
            c.Take();
            if (ValueBinder.TryDuration(c, ctx, out var s)) return new IdleCondition(s);
            return Fail(c, ctx, at, "`idle` needs a duration, like `idle 500ms`");
        }
        if (c.IsWord("file") && c.Peek(1) is StringTerm path)
        {
            c.Take();
            c.Take();
            if (c.IsWord("exists"))
            {
                c.Take();
                return new FileExistsCondition(path.Value);
            }
            return Fail(c, ctx, at, "expected `exists` after `file \"…\"`");
        }
        if (c.IsWord("window") && c.Peek(1) is StringTerm title)
        {
            c.Take();
            c.Take();
            if (c.IsWord("open") || c.IsWord("closed"))
            {
                var open = ((WordTerm)c.Take()).Name == "open";
                return new WindowCondition(title.Value, open);
            }
            return Fail(c, ctx, at, "expected `open` or `closed` after `window \"…\"`");
        }
        if (ValueBinder.TryTarget(c, ctx, out var target))
        {
            if (c.Current is WordTerm { Name: "visible" or "hidden" or "enabled" or "focused" } state)
            {
                c.Take();
                var s = state.Name switch
                {
                    "visible" => ElementState.Visible,
                    "hidden" => ElementState.Hidden,
                    "enabled" => ElementState.Enabled,
                    _ => ElementState.Focused,
                };
                return new ElementCondition(target!, s);
            }
            if (c.IsWord("text") && c.Peek(1) is OpTerm { Op: "=" or "~" } op && c.Peek(2) is StringTerm text)
            {
                c.Take();
                c.Take();
                c.Take();
                return new TextCondition(target!, op.Op == "~", text.Value);
            }
            return Fail(c, ctx, at, "after a target, expected `visible`, `hidden`, `enabled`, `focused` or `text = \"…\"`");
        }
        return Fail(c, ctx, at, Help);
    }

    static Condition? Fail(TermCursor c, BindContext ctx, Term at, string message)
    {
        var span = c.Current?.Span ?? at.Span;
        ctx.Diagnostics.Error(DiagnosticCodes.UnexpectedArgument, span, char.ToUpperInvariant(message[0]) + message[1..]);
        return null;
    }
}
