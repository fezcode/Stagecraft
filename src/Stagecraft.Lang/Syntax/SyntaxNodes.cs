using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Text;

namespace Stagecraft.Lang.Syntax;

public enum TriviaKind { Comment, BlankLine }

public sealed record Trivia(TriviaKind Kind, string Text, SourceSpan Span);

/// <summary><c>at 4s</c> or <c>at take 12s</c> before a statement.</summary>
public sealed record PinSyntax(bool FromTakeStart, Term Time, SourceSpan Span);

public sealed record BlockSyntax(IReadOnlyList<StatementSyntax> Statements, IReadOnlyList<Trivia> TrailingTrivia, bool Closed, SourceSpan Span)
{
    /// <summary>A comment on the same line as the opening <c>{</c>.</summary>
    public Trivia? OpenComment { get; init; }
}

/// <summary>Every statement has the same shape: <c>[at …] verb term* [block] [async]</c>.</summary>
public sealed record StatementSyntax(string Verb, SourceSpan VerbSpan, IReadOnlyList<Term> Terms, BlockSyntax? Block,
                                     PinSyntax? Pin, bool IsAsync, SourceSpan Span)
{
    public IReadOnlyList<Trivia> LeadingTrivia { get; init; } = [];
    public Trivia? TrailingComment { get; init; }
}

public sealed record ScriptSyntax(string Path, IReadOnlyList<StatementSyntax> Statements, IReadOnlyList<Trivia> TrailingTrivia, SourceText Source)
{
    /// <summary>Comments inside ( ) or [ ]: kept out of the tree, so the formatter refuses rather than drop them.</summary>
    public IReadOnlyList<Trivia> InnerComments { get; init; } = [];
}

public sealed record ParseResult(ScriptSyntax Script, IReadOnlyList<Diagnostic> Diagnostics)
{
    public bool HasErrors => Diagnostics.Any(d => d.Severity == Severity.Error);
}
