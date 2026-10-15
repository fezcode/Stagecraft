using Stagecraft.Lang.Syntax;

namespace Stagecraft.Lang.Registry;

/// <summary>All verbs of the language. Adding a verb = adding a catalog entry (+ an executor or renderer).</summary>
public sealed class StatementRegistry : ISyntaxHints
{
    readonly ILookup<string, VerbSpec> byName;

    public StatementRegistry(IEnumerable<VerbSpec> verbs)
    {
        Verbs = [.. verbs];
        byName = Verbs.ToLookup(v => v.Name, StringComparer.Ordinal);
    }

    public static StatementRegistry Default { get; } = new(Catalog.All());

    /// <summary>Options every statement accepts.</summary>
    public static IReadOnlyList<ArgSpec> UniversalOptions { get; } =
    [
        new("as", ValueType.String),
        new("note", ValueType.String),
    ];

    /// <summary>Options every live action and render directive accepts.</summary>
    public static IReadOnlyList<ArgSpec> ActionOptions { get; } =
    [
        new("timeout", ValueType.Duration),
        new("in", ValueType.String),
    ];

    public IReadOnlyList<VerbSpec> Verbs { get; }

    public IEnumerable<VerbSpec> ByName(string verb) => byName[verb];

    public IEnumerable<string> AllNames => Verbs.Select(v => v.Name).Distinct(StringComparer.Ordinal);

    /// <summary>
    /// Finds the spec for <paramref name="verb"/> in <paramref name="ctx"/>. A matching sub-verb wins (and its word is
    /// consumed), then a default sub-verb, then the plain verb.
    /// </summary>
    public VerbSpec? Lookup(string verb, string? firstWord, Ctx ctx, out bool consumedSubVerb)
    {
        consumedSubVerb = false;
        var candidates = byName[verb].Where(v => (v.Contexts & ctx) != 0).ToList();
        if (firstWord is not null && candidates.FirstOrDefault(v => v.SubVerb == firstWord) is { } sub)
        {
            consumedSubVerb = true;
            return sub;
        }
        return candidates.FirstOrDefault(v => v.DefaultSubVerb) ?? candidates.FirstOrDefault(v => v.SubVerb is null);
    }

    public bool IsChordVerb(string verb) => byName[verb].Any(v => v.Chords);

    public bool IsOptionOf(string verb, string option) =>
        byName[verb].Any(v => v.Option(option) is not null)
        || (byName[verb].Any() && UniversalOptions.Any(o => o.Name == option));

    public static IReadOnlyList<ArgSpec> OptionsFor(VerbSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var extra = spec.Kind is StatementKind.Live or StatementKind.Render ? UniversalOptions.Concat(ActionOptions) : UniversalOptions;
        return [.. spec.Options, .. extra.Where(e => spec.Option(e.Name) is null)];
    }
}
