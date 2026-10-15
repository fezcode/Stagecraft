using Stagecraft.Lang.Registry;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;

namespace Stagecraft.Lang.Binding;

/// <summary>Argument and option values of a bound statement, by name.</summary>
public sealed class BoundValues
{
    readonly Dictionary<string, object> values = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, object> All => values;

    public void Set(string name, object value) => values[name] = value;

    public bool Has(string name) => values.ContainsKey(name);

    public T Get<T>(string name) =>
        values.TryGetValue(name, out var v) ? (T)v : throw new KeyNotFoundException($"No value `{name}`");

    public T? GetOrDefault<T>(string name) => values.TryGetValue(name, out var v) && v is T t ? t : default;
}

/// <summary>A statement checked against its <see cref="VerbSpec"/>, with typed values.</summary>
public sealed class BoundStatement
{
    public required StatementSyntax Syntax { get; init; }
    public required VerbSpec Spec { get; init; }
    public required BoundValues Values { get; init; }
    public IReadOnlyList<Term> Rest { get; init; } = [];
    public List<BoundStatement> Children { get; } = [];
    public bool IsAsync { get; init; }
    public TimePoint? Pin { get; init; }

    /// <summary>The <c>use</c> site this statement was expanded from, if any.</summary>
    public SourceSpan? ExpandedFrom { get; internal set; }

    /// <summary>The file the statement came from.</summary>
    public string Path { get; init; } = "";

    public SourceSpan Span => Syntax.Span;
    public string Verb => Spec.FullName;
    public string? Label => Values.GetOrDefault<StringLiteral>("as")?.Display;

    public override string ToString() => Formatting.TermPrinter.PrintStatementHead(Syntax);
}
