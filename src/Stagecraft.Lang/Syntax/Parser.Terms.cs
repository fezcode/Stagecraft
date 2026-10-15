using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Text;

namespace Stagecraft.Lang.Syntax;

sealed partial class Parser
{
    List<Term> ParseTerms(string verb, int statementColumn)
    {
        var terms = new List<Term>();
        var chordMode = hints.IsChordVerb(verb);
        var breakNext = false;
        while (true)
        {
            if (Current.Kind == TokenKind.Newline && IsContinuation(verb, statementColumn))
            {
                Advance();
                breakNext = true;
                continue;
            }
            if (AtStatementEnd || Current.Kind == TokenKind.Comment || (Current.Kind == TokenKind.LBrace && !IsVarRefAt(0))) break;

            var before = index;
            var glued = terms.Count > 0 && !Current.LeadingSpace && !breakNext;
            Term? term;
            if (chordMode && !(Current.Kind == TokenKind.Identifier && hints.IsOptionOf(verb, Current.Text)))
            {
                term = ParseChord();
            }
            else
            {
                chordMode = false;
                term = ParseFullTerm();
            }
            if (term is not null)
            {
                terms.Add(term with { Glued = glued, BreakBefore = breakNext });
                breakNext = false;
            }
            if (index == before) Advance(); // guarantee progress
        }
        return terms;
    }

    /// <summary>An indented next line starting with an option of this verb continues the statement.</summary>
    bool IsContinuation(string verb, int statementColumn) =>
        PeekToken(1) is { Kind: TokenKind.Identifier } next
        && next.Span.Start.Column > statementColumn
        && hints.IsOptionOf(verb, next.Text);

    ChordTerm ParseChord()
    {
        var first = Advance();
        var text = first.Text;
        while (!Current.LeadingSpace
               && Current.Kind is not (TokenKind.Newline or TokenKind.Semicolon or TokenKind.RBrace or TokenKind.EndOfFile or TokenKind.Comment))
        {
            text += Advance().Text;
        }
        return new ChordTerm(text, new SourceSpan(first.Span.Start, last.Span.End));
    }

    Term? ParseFullTerm() => ParseTerm() is { } t ? ParsePostfix(t) : null;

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
            case TokenKind.Duration:
                Advance();
                var duration = Unit(t, 1, t.Span, t.Text);
                if (Current is { Kind: TokenKind.Slash, LeadingSpace: false } && PeekToken(1) is { Kind: TokenKind.Identifier, LeadingSpace: false } per)
                {
                    Advance();
                    Advance();
                    return new RateTerm(duration, per.Text, SourceSpan.Cover(t.Span, per.Span));
                }
                return duration;
            case TokenKind.Scale or TokenKind.Percent or TokenKind.Angle or TokenKind.Dimension:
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
            case TokenKind.LBracket:
                var open = Advance();
                var items = ParseCommaList(TokenKind.RBracket, open);
                return new ListTerm(items, new SourceSpan(open.Span.Start, last.Span.End));
            case TokenKind.Hash:
                Advance();
                if (IsColor(t.Text)) return new ColorTerm(t.Text, t.Span);
                Error(DiagnosticCodes.UnexpectedToken, t.Span, $"Expected a colour like `#7c5cff`, found `{t.Text}`");
                return null;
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

    static bool IsColor(string text) =>
        text.Length - 1 is 3 or 4 or 6 or 8 && text.Skip(1).All(char.IsAsciiHexDigit);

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

    static bool IsTargetable(Term t) => t switch
    {
        SelectorTerm or AttrSelectorTerm or ChainTerm or AnchorTerm or OffsetTerm or MarkerTerm or VarTerm or CallTerm => true,
        WordTerm { Name: "cursor" or "window" or "focused" or "theme" } => true,
        _ => false,
    };

    bool StartsSelectorAt(int offset) =>
        PeekToken(offset).Kind == TokenKind.Identifier
        && PeekToken(offset + 1) is { LeadingSpace: false, Kind: TokenKind.Colon or TokenKind.LBracket };

    Term ParsePostfix(Term t)
    {
        while (true)
        {
            if (t is SelectorTerm or AttrSelectorTerm && Current.Kind == TokenKind.Hash && Current.Text.Length > 1 && Current.Text.Skip(1).All(char.IsAsciiDigit))
            {
                t = ParseIndexOnly(t);
                continue;
            }
            if (!IsTargetable(t)) return t;

            if (Current is { Kind: TokenKind.Dot, LeadingSpace: false } && PeekToken(1) is { Kind: TokenKind.Identifier, LeadingSpace: false })
            {
                Advance();
                var name = Advance();
                IReadOnlyList<Term>? args = null;
                if (Current is { Kind: TokenKind.LParen, LeadingSpace: false })
                {
                    var open = Advance();
                    args = ParseCommaList(TokenKind.RParen, open);
                }
                t = new AnchorTerm(t, name.Text, args, new SourceSpan(t.Span.Start, last.Span.End));
                continue;
            }
            if (Current.Kind is TokenKind.Greater or TokenKind.GreaterGreater && StartsSelectorAt(1))
            {
                var direct = Advance().Kind == TokenKind.GreaterGreater;
                var right = ParseTerm()!;
                if (right is SelectorTerm or AttrSelectorTerm) right = ParseIndexOnly(right);
                t = new ChainTerm(t, direct, right, SourceSpan.Cover(t.Span, right.Span));
                continue;
            }
            if (Current.Kind is TokenKind.Plus or TokenKind.Minus && PeekToken(1).Kind == TokenKind.LParen)
            {
                var negative = Advance().Kind == TokenKind.Minus;
                var delta = ParsePoint();
                t = new OffsetTerm(t, negative, delta, SourceSpan.Cover(t.Span, delta.Span));
                continue;
            }
            return t;
        }
    }

    Term ParseIndexOnly(Term t)
    {
        if (Current.Kind == TokenKind.Hash && Current.Text.Length > 1 && Current.Text.Skip(1).All(char.IsAsciiDigit))
        {
            var hash = Advance();
            if (!int.TryParse(hash.Text.AsSpan(1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) || n < 1)
            {
                Error(DiagnosticCodes.OutOfRange, hash.Span, $"`{hash.Text}` is not a valid index; matches are numbered from #1");
                return t;
            }
            var span = SourceSpan.Cover(t.Span, hash.Span);
            return t is SelectorTerm s ? s with { Index = n, Span = span } : ((AttrSelectorTerm)t) with { Index = n, Span = span };
        }
        return t;
    }

    PointTerm ParsePoint()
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
        if (!EnterNesting(open))
        {
            SkipNested(open.Kind, close);
            return items;
        }
        try
        {
            ParseCommaItems(close, open, items);
        }
        finally
        {
            nesting--;
        }
        return items;
    }

    void ParseCommaItems(TokenKind close, Token open, List<Term> items)
    {
        while (Current.Kind != close)
        {
            if (Current.Kind is TokenKind.EndOfFile or TokenKind.Newline or TokenKind.RBrace or TokenKind.Semicolon || (Current.Kind == TokenKind.LBrace && !IsVarRefAt(0)))
            {
                Error(DiagnosticCodes.MissingClose, open.Span, $"Missing `{(close == TokenKind.RParen ? ")" : "]")}` for the `{open.Text}` opened here");
                return;
            }
            if (Current.Kind == TokenKind.Comma)
            {
                Advance();
                continue;
            }
            if (Current.Kind == TokenKind.Comment)
            {
                InnerComment(Advance());
                continue;
            }
            var before = index;
            if (ParseFullTerm() is { } item) items.Add(item);
            if (index == before) Advance();
        }
        Advance();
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
        if (Current is { Kind: TokenKind.LBracket, LeadingSpace: false })
        {
            return ParseAttrSelector(id);
        }
        if (Current is { Kind: TokenKind.LParen, LeadingSpace: false })
        {
            var open = Advance();
            var args = ParseCommaList(TokenKind.RParen, open);
            return new CallTerm(id.Text, args, new SourceSpan(id.Span.Start, last.Span.End));
        }
        return new WordTerm(id.Text, id.Span);
    }

    AttrSelectorTerm ParseAttrSelector(Token kind)
    {
        var open = Advance();
        if (!EnterNesting(open))
        {
            SkipNested(TokenKind.LBracket, TokenKind.RBracket);
            return new AttrSelectorTerm(kind.Text, [], null, new SourceSpan(kind.Span.Start, last.Span.End));
        }
        try
        {
            return ParseAttrSelectorBody(kind, open);
        }
        finally
        {
            nesting--;
        }
    }

    AttrSelectorTerm ParseAttrSelectorBody(Token kind, Token open)
    {
        var attrs = new List<SelectorAttr>();
        while (Current.Kind != TokenKind.RBracket)
        {
            if (Current.Kind is TokenKind.EndOfFile or TokenKind.Newline or TokenKind.RBrace or TokenKind.Semicolon || (Current.Kind == TokenKind.LBrace && !IsVarRefAt(0)))
            {
                Error(DiagnosticCodes.MissingClose, open.Span, "Missing `]` for the `[` opened here");
                return new AttrSelectorTerm(kind.Text, attrs, null, new SourceSpan(kind.Span.Start, last.Span.End));
            }
            if (Current.Kind == TokenKind.Comma)
            {
                Advance();
                continue;
            }
            if (Current.Kind == TokenKind.Comment)
            {
                InnerComment(Advance());
                continue;
            }
            if (Current.Kind != TokenKind.Identifier)
            {
                Error(DiagnosticCodes.UnexpectedToken, Current.Span, $"Expected an attribute like `name=\"…\"`, found `{Current.Text}`");
                Advance();
                continue;
            }
            var name = Advance();
            if (Current.Kind != TokenKind.Equals)
            {
                Error(DiagnosticCodes.UnexpectedToken, Current.Span, $"Expected `=` after `{name.Text}`");
                continue;
            }
            Advance();
            var before = index;
            var value = ParseTerm();
            if (value is null)
            {
                if (index == before && Current.Kind != TokenKind.RBracket) Advance();
                Error(DiagnosticCodes.UnexpectedToken, name.Span, $"Attribute `{name.Text}` needs a value");
                continue;
            }
            attrs.Add(new SelectorAttr(name.Text, value, SourceSpan.Cover(name.Span, value.Span)));
        }
        Advance();
        return new AttrSelectorTerm(kind.Text, attrs, null, new SourceSpan(kind.Span.Start, last.Span.End));
    }
}
