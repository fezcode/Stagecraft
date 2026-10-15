using Stagecraft.Lang.Text;

namespace Stagecraft.Lang.Syntax;

/// <summary>
/// A generic argument of a statement. The parser does not know verb signatures; the registry-driven binder
/// gives terms their meaning.
/// </summary>
public abstract record Term(SourceSpan Span)
{
    /// <summary>First term of a continuation line (an indented option on the next line).</summary>
    public bool BreakBefore { get; init; }

    /// <summary>No whitespace between this term and the previous one in the source.</summary>
    public bool Glued { get; init; }
}

public sealed record StringTerm(StringLiteral Value, string RawText, SourceSpan Span) : Term(Span);

public sealed record NumberTerm(double Value, string Text, SourceSpan Span) : Term(Span);

public enum UnitKind { Duration, Scale, Percent, Angle, Dimension }

public sealed record UnitTerm(UnitKind Kind, double Value, string Unit, string Text, SourceSpan Span) : Term(Span);

public sealed record SizeTerm(int Width, int Height, string Text, SourceSpan Span) : Term(Span);

/// <summary><c>#7c5cff</c> — <see cref="Hex"/> includes the <c>#</c>.</summary>
public sealed record ColorTerm(string Hex, SourceSpan Span) : Term(Span);

public sealed record WordTerm(string Name, SourceSpan Span) : Term(Span);

/// <summary><c>{name}</c> outside a string.</summary>
public sealed record VarTerm(string Name, SourceSpan Span) : Term(Span);

/// <summary>An operator or stray punctuation: <c>= ~ / + - &gt; &gt;&gt;</c> and other characters.</summary>
public sealed record OpTerm(string Op, SourceSpan Span) : Term(Span);

public sealed record PointTerm(Term X, Term Y, SourceSpan Span) : Term(Span);

public sealed record CallTerm(string Name, IReadOnlyList<Term> Args, SourceSpan Span) : Term(Span);

public sealed record ListTerm(IReadOnlyList<Term> Items, SourceSpan Span) : Term(Span);

/// <summary><c>@name</c></summary>
public sealed record MarkerTerm(string Name, SourceSpan Span) : Term(Span);

/// <summary><c>kind:"value"</c> or <c>kind:~"regex"</c>, optionally <c>#n</c>. Value is a StringTerm or VarTerm.</summary>
public sealed record SelectorTerm(string Kind, bool IsRegex, Term Value, int? Index, SourceSpan Span) : Term(Span);

public sealed record SelectorAttr(string Name, Term Value, SourceSpan Span);

/// <summary><c>ui[type=Button, name="Close"]</c>, optionally <c>#n</c>.</summary>
public sealed record AttrSelectorTerm(string Kind, IReadOnlyList<SelectorAttr> Attrs, int? Index, SourceSpan Span) : Term(Span);

/// <summary><c>a &gt; b</c> (descendant) or <c>a &gt;&gt; b</c> (child).</summary>
public sealed record ChainTerm(Term Left, bool DirectChild, Term Right, SourceSpan Span) : Term(Span);

/// <summary><c>target.name</c> or <c>target.name(args)</c>; <see cref="Args"/> is null without parentheses.</summary>
public sealed record AnchorTerm(Term Target, string Name, IReadOnlyList<Term>? Args, SourceSpan Span) : Term(Span);

/// <summary><c>target + (x, y)</c> or <c>target - (x, y)</c>.</summary>
public sealed record OffsetTerm(Term Target, bool Negative, PointTerm Delta, SourceSpan Span) : Term(Span);

/// <summary>A key chord such as <c>ctrl+shift+p</c>, exactly as written.</summary>
public sealed record ChordTerm(string Text, SourceSpan Span) : Term(Span);

/// <summary><c>60ms/char</c></summary>
public sealed record RateTerm(UnitTerm Duration, string Per, SourceSpan Span) : Term(Span);
