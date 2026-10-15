using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;

namespace Stagecraft.Lang.Binding;

/// <summary>A position in a statement's term list.</summary>
public sealed class TermCursor(IReadOnlyList<Term> terms, int start = 0)
{
    public IReadOnlyList<Term> Terms { get; } = terms;
    public int Position { get; set; } = start;
    public bool AtEnd => Position >= Terms.Count;
    public Term? Current => Peek();

    public Term? Peek(int n = 0) => Position + n < Terms.Count ? Terms[Position + n] : null;

    public Term Take() => Terms[Position++];

    public bool IsWord(string name, int n = 0) => Peek(n) is WordTerm w && w.Name == name;
}

/// <summary>State shared while binding the statements of one script.</summary>
public sealed class BindContext(DiagnosticBag diagnostics, double fps = 60)
{
    public DiagnosticBag Diagnostics { get; } = diagnostics;

    /// <summary>Frames per second for <c>12f</c> durations (the canvas fps).</summary>
    public double Fps { get; set; } = fps;

    /// <summary>Selector kinds: built-in roles plus every <c>role</c> declared by a target.</summary>
    public IReadOnlySet<string> RoleNames { get; set; } = new HashSet<string>(SelectorVocabulary.BuiltinRoles, StringComparer.Ordinal);
}
