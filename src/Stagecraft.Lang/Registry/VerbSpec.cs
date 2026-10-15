using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Syntax;

namespace Stagecraft.Lang.Registry;

public enum BlockRule { None, Optional, Required }

public delegate Estimate EstimateFn(BoundStatement statement, EstimateContext context);

/// <summary>Binds a statement whose syntax does not fit positionals + options (let, marker, role, …).</summary>
public delegate BoundValues? CustomBindFn(StatementSyntax statement, TermCursor terms, BindContext context);

/// <summary>Everything the binder, validator, planner and docs know about one verb (or sub-verb).</summary>
public sealed record VerbSpec(string Name, StatementKind Kind, Ctx Contexts)
{
    /// <summary>e.g. Name "zoom", SubVerb "to" → <c>zoom to …</c>.</summary>
    public string? SubVerb { get; init; }

    /// <summary>The verb alone means this sub-verb (<c>zoom &lt;rect&gt;</c> = <c>zoom to &lt;rect&gt;</c>).</summary>
    public bool DefaultSubVerb { get; init; }

    public IReadOnlyList<ArgSpec> Positionals { get; init; } = [];
    public IReadOnlyList<ArgSpec> Options { get; init; } = [];
    public BlockRule Block { get; init; }
    public Ctx BlockContext { get; init; } = Ctx.Action;

    /// <summary>Extra terms are kept in <see cref="BoundStatement.Rest"/> instead of being errors.</summary>
    public bool AllowRest { get; init; }

    /// <summary>Arguments are key chords (parser hint).</summary>
    public bool Chords { get; init; }

    /// <summary>Occupies its duration in a sequence (false for lifetime directives such as redact).</summary>
    public bool Blocks { get; init; } = true;

    /// <summary>Moves or presses the pointer (two at once in a <c>together</c> is an error).</summary>
    public bool UsesPointer { get; init; }

    public CustomBindFn? CustomBind { get; init; }

    /// <summary>Human-readable argument syntax for custom-bound verbs (docs).</summary>
    public string? CustomSyntax { get; init; }

    public EstimateFn Estimate { get; init; } = Estimates.Zero;

    public string Summary { get; init; } = "";

    public string FullName => SubVerb is null ? Name : $"{Name} {SubVerb}";

    public ArgSpec? Option(string name) => Options.FirstOrDefault(o => o.Name == name);
}
