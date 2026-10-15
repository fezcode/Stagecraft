using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Text;

namespace Stagecraft.Lang.Syntax;

/// <summary>
/// Forgiving recursive-descent parser. Every loop consumes at least one token per iteration, so any input —
/// including a script cut off mid-token — terminates with diagnostics.
/// </summary>
sealed partial class Parser(SourceText source, IReadOnlyList<Token> tokens, DiagnosticBag diagnostics, ISyntaxHints hints)
{
    int index;
    Token last = tokens[0];

    Token Current => tokens[index];

    Token PeekToken(int n) => tokens[Math.Min(index + n, tokens.Count - 1)];

    Token Advance()
    {
        var t = tokens[index];
        last = t;
        if (index < tokens.Count - 1) index++;
        return t;
    }

    bool AtStatementEnd => Current.Kind is TokenKind.Newline or TokenKind.Semicolon or TokenKind.RBrace or TokenKind.EndOfFile;

    /// <summary><c>{name}</c> written without spaces.</summary>
    bool IsVarRefAt(int offset) =>
        PeekToken(offset).Kind == TokenKind.LBrace
        && PeekToken(offset + 1) is { Kind: TokenKind.Identifier, LeadingSpace: false }
        && PeekToken(offset + 2) is { Kind: TokenKind.RBrace, LeadingSpace: false };

    void Error(string code, SourceSpan span, string message) => diagnostics.Error(code, span, message);

    static string Describe(Token t) => t.Kind switch
    {
        TokenKind.EndOfFile => "end of file",
        TokenKind.Newline => "end of line",
        _ => $"`{t.Text}`",
    };

    public ScriptSyntax ParseScript()
    {
        var statements = ParseStatements(inBlock: false, out var trailing);
        return new ScriptSyntax(source.Path, statements, trailing, source) { InnerComments = innerComments };
    }

    List<StatementSyntax> ParseStatements(bool inBlock, out List<Trivia> trailing)
    {
        var list = new List<StatementSyntax>();
        var pending = new List<Trivia>();
        var newlines = 0;
        var seenAny = false;
        while (true)
        {
            var t = Current;
            switch (t.Kind)
            {
                case TokenKind.Newline:
                    newlines++;
                    Advance();
                    continue;
                case TokenKind.Semicolon:
                    Advance();
                    continue;
                case TokenKind.Comment:
                    if (newlines >= 2 && seenAny) pending.Add(Blank(t));
                    newlines = 0;
                    pending.Add(new Trivia(TriviaKind.Comment, t.Text, t.Span));
                    seenAny = true;
                    Advance();
                    continue;
                case TokenKind.EndOfFile:
                    trailing = pending;
                    return list;
                case TokenKind.RBrace when inBlock:
                    trailing = pending;
                    return list;
                case TokenKind.RBrace:
                    Error(DiagnosticCodes.UnexpectedToken, t.Span, "Unexpected `}`; expected a statement");
                    Advance();
                    continue;
            }
            if (newlines >= 2 && seenAny) pending.Add(Blank(t));
            newlines = 0;
            if (ParseStatement() is { } statement)
            {
                list.Add(statement with { LeadingTrivia = pending });
                pending = [];
                seenAny = true;
            }
        }
    }

    static Trivia Blank(Token before) => new(TriviaKind.BlankLine, "", new SourceSpan(before.Span.Start, before.Span.Start));

    StatementSyntax? ParseStatement()
    {
        var first = Current;
        PinSyntax? pin = null;
        if (first is { Kind: TokenKind.Identifier, Text: "at" })
        {
            Advance();
            var fromTake = false;
            if (Current is { Kind: TokenKind.Identifier, Text: "take" })
            {
                fromTake = true;
                Advance();
            }
            if (Current.Kind == TokenKind.Duration && ParseTerm() is UnitTerm time)
            {
                pin = new PinSyntax(fromTake, time, SourceSpan.Cover(first.Span, time.Span));
            }
            else
            {
                Error(DiagnosticCodes.UnexpectedToken, Current.Span, $"Expected a duration after `at`, found {Describe(Current)}");
                SkipToStatementEnd();
                return null;
            }
        }

        if (Current.Kind != TokenKind.Identifier)
        {
            Error(DiagnosticCodes.UnexpectedToken, Current.Span, $"Unexpected {Describe(Current)}; expected a statement");
            SkipToStatementEnd();
            return null;
        }

        var verb = Advance();
        var terms = ParseTerms(verb.Text, first.Span.Start.Column);
        BlockSyntax? block = null;
        if (Current.Kind == TokenKind.LBrace && !IsVarRefAt(0)) block = ParseBlock();

        Trivia? trailingComment = null;
        if (Current.Kind == TokenKind.Comment)
        {
            trailingComment = new Trivia(TriviaKind.Comment, Current.Text, Current.Span);
            Advance();
        }

        var isAsync = false;
        if (terms.Count > 0 && terms[^1] is WordTerm { Name: "async" })
        {
            isAsync = true;
            terms.RemoveAt(terms.Count - 1);
        }

        var endToken = trailingComment is null ? last : PreviousNonComment();
        var span = new SourceSpan(first.Span.Start, endToken.Span.End);
        return new StatementSyntax(verb.Text, verb.Span, terms, block, pin, isAsync, span) { TrailingComment = trailingComment };
    }

    Token PreviousNonComment()
    {
        for (var i = index - 1; i >= 0; i--)
        {
            if (tokens[i].Kind != TokenKind.Comment) return tokens[i];
        }
        return tokens[0];
    }

    BlockSyntax ParseBlock()
    {
        var open = Advance();
        if (!EnterNesting(open))
        {
            SkipNested(TokenKind.LBrace, TokenKind.RBrace);
            return new BlockSyntax([], [], true, new SourceSpan(open.Span.Start, last.Span.End));
        }
        try
        {
            return ParseBlockBody(open);
        }
        finally
        {
            nesting--;
        }
    }

    BlockSyntax ParseBlockBody(Token open)
    {
        Trivia? openComment = null;
        if (Current.Kind == TokenKind.Comment)
        {
            openComment = new Trivia(TriviaKind.Comment, Current.Text, Current.Span);
            Advance();
        }
        var statements = ParseStatements(inBlock: true, out var trailing);
        var closed = Current.Kind == TokenKind.RBrace;
        if (closed) Advance();
        else Error(DiagnosticCodes.MissingClose, open.Span, "Missing `}` for the block opened here");
        return new BlockSyntax(statements, trailing, closed, new SourceSpan(open.Span.Start, last.Span.End)) { OpenComment = openComment };
    }

    void SkipToStatementEnd()
    {
        while (!AtStatementEnd) Advance();
    }

    /// <summary>Blocks, parentheses and brackets nest at most this deep, so deep input cannot overflow the stack.</summary>
    public const int MaxNesting = 64;

    int nesting;

    readonly List<Trivia> innerComments = [];

    /// <summary>Comments inside ( ) or [ ] have no place in the tree; the formatter refuses rather than drop them.</summary>
    void InnerComment(Token comment) => innerComments.Add(new Trivia(TriviaKind.Comment, comment.Text, comment.Span));

    bool EnterNesting(Token open)
    {
        if (nesting >= MaxNesting)
        {
            Error(DiagnosticCodes.OutOfRange, open.Span, $"Nesting is too deep (more than {MaxNesting} levels of blocks, parentheses or brackets)");
            return false;
        }
        nesting++;
        return true;
    }

    /// <summary>Skips to the closer matching an opener already consumed (or to the end of the file).</summary>
    void SkipNested(TokenKind openKind, TokenKind closeKind)
    {
        var depth = 1;
        while (Current.Kind != TokenKind.EndOfFile)
        {
            var t = Advance();
            if (t.Kind == openKind) depth++;
            else if (t.Kind == closeKind && --depth == 0) return;
        }
    }
}
