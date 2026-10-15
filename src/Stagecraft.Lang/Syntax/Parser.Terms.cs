using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Text;

namespace Stagecraft.Lang.Syntax;

sealed partial class Parser
{
    List<Term> ParseTerms(string verb, int statementColumn)
    {
        _ = hints.IsChordVerb(verb); // chord mode and continuation lines come with the full term grammar
        _ = statementColumn;
        var terms = new List<Term>();
        while (!AtStatementEnd && Current.Kind != TokenKind.Comment && !(Current.Kind == TokenKind.LBrace && !IsVarRefAt(0)))
        {
            var before = index;
            var glued = terms.Count > 0 && !Current.LeadingSpace;
            var term = ParseTerm();
            if (term is not null) terms.Add(glued ? term with { Glued = true } : term);
            if (index == before) Advance(); // guarantee progress
        }
        return terms;
    }

    Term? ParseTerm()
    {
        var t = Current;
        switch (t.Kind)
        {
            case TokenKind.String:
                Advance();
                return new StringTerm(t.StringValue!, t.Text, t.Span);
            case TokenKind.Number:
                Advance();
                return new NumberTerm(t.Number, t.Text, t.Span);
            case TokenKind.Duration or TokenKind.Scale or TokenKind.Percent or TokenKind.Angle or TokenKind.Dimension:
                Advance();
                return Unit(t, 1, t.Span, t.Text);
            case TokenKind.Size:
                Advance();
                return new SizeTerm(t.Width, t.Height, t.Text, t.Span);
            case TokenKind.Minus when PeekToken(1) is { LeadingSpace: false } n && IsNumeric(n.Kind):
                Advance();
                Advance();
                var span = SourceSpan.Cover(t.Span, n.Span);
                return n.Kind == TokenKind.Number ? new NumberTerm(-n.Number, "-" + n.Text, span) : Unit(n, -1, span, "-" + n.Text);
            case TokenKind.At when PeekToken(1) is { Kind: TokenKind.Identifier, LeadingSpace: false } name:
                Advance();
                Advance();
                return new MarkerTerm(name.Text, SourceSpan.Cover(t.Span, name.Span));
            case TokenKind.LBrace when IsVarRefAt(0):
                Advance();
                var v = Advance();
                var close = Advance();
                return new VarTerm(v.Text, SourceSpan.Cover(t.Span, close.Span));
            case TokenKind.LParen:
                return ParsePoint();
            case TokenKind.Identifier:
                return ParseIdentifierTerm();
            case TokenKind.Bad:
                Advance(); // already reported by the lexer
                return null;
            case TokenKind.RParen or TokenKind.RBracket:
                Error(DiagnosticCodes.UnexpectedToken, t.Span, $"Unexpected `{t.Text}`");
                Advance();
                return null;
            default:
                Advance();
                return new OpTerm(t.Text, t.Span);
        }
    }

    static bool IsNumeric(TokenKind kind) =>
        kind is TokenKind.Number or TokenKind.Duration or TokenKind.Scale or TokenKind.Percent or TokenKind.Angle or TokenKind.Dimension;

    static UnitTerm Unit(Token t, int sign, SourceSpan span, string text)
    {
        var kind = t.Kind switch
        {
            TokenKind.Duration => UnitKind.Duration,
            TokenKind.Scale => UnitKind.Scale,
            TokenKind.Percent => UnitKind.Percent,
            TokenKind.Angle => UnitKind.Angle,
            _ => UnitKind.Dimension,
        };
        return new UnitTerm(kind, sign * t.Number, t.Unit, text, span);
    }

    Term ParsePoint()
    {
        var open = Advance();
        var items = ParseCommaList(TokenKind.RParen, open);
        var span = new SourceSpan(open.Span.Start, last.Span.End);
        if (items.Count != 2)
        {
            Error(DiagnosticCodes.UnexpectedToken, span, "A point needs two coordinates, like `(120, 225)`");
            return new PointTerm(items.ElementAtOrDefault(0) ?? new NumberTerm(0, "0", span), items.ElementAtOrDefault(1) ?? new NumberTerm(0, "0", span), span);
        }
        return new PointTerm(items[0], items[1], span);
    }

    /// <summary>Terms separated by commas up to <paramref name="close"/> (consumed). Reports an unclosed opener.</summary>
    List<Term> ParseCommaList(TokenKind close, Token open)
    {
        var items = new List<Term>();
        while (Current.Kind != close)
        {
            if (Current.Kind is TokenKind.EndOfFile or TokenKind.Newline or TokenKind.RBrace or TokenKind.Semicolon)
            {
                Error(DiagnosticCodes.MissingClose, open.Span, $"Missing `{(close == TokenKind.RParen ? ")" : "]")}` for the `{open.Text}` opened here");
                return items;
            }
            if (Current.Kind == TokenKind.Comma)
            {
                Advance();
                continue;
            }
            var before = index;
            if (ParseTerm() is { } item) items.Add(item);
            if (index == before) Advance();
        }
        Advance();
        return items;
    }

    Term ParseIdentifierTerm()
    {
        var id = Advance();
        if (Current is { Kind: TokenKind.Colon, LeadingSpace: false })
        {
            Advance();
            var isRegex = false;
            if (Current.Kind == TokenKind.Tilde)
            {
                isRegex = true;
                Advance();
            }
            if (Current.Kind == TokenKind.String)
            {
                var s = Advance();
                return new SelectorTerm(id.Text, isRegex, new StringTerm(s.StringValue!, s.Text, s.Span), null, SourceSpan.Cover(id.Span, s.Span));
            }
            if (IsVarRefAt(0))
            {
                var v = (VarTerm)ParseTerm()!;
                return new SelectorTerm(id.Text, isRegex, v, null, SourceSpan.Cover(id.Span, v.Span));
            }
            Error(DiagnosticCodes.UnexpectedToken, Current.Span, $"Expected a string after `{id.Text}:`, like `{id.Text}:\"Name\"`");
            return new WordTerm(id.Text, id.Span);
        }
        return new WordTerm(id.Text, id.Span);
    }
}
