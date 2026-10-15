namespace Stagecraft.Lang.Registry;

/// <summary>A positional argument or an option of a verb.</summary>
public sealed record ArgSpec(string Name, ValueType Type)
{
    public bool Required { get; init; }

    /// <summary>Positional: keeps taking values (chords). Option: may be given several times (env). Bound as a list.</summary>
    public bool Repeat { get; init; }

    /// <summary>For <see cref="ValueType.Word"/>: the allowed words. For other types: extra words also accepted.</summary>
    public IReadOnlyList<string> Words { get; init; } = [];

    /// <summary>For <see cref="ValueType.Word"/>: a registry set the word must belong to.</summary>
    public NameSet? Names { get; init; }

    public bool AllowsWord(string word) => Words.Contains(word) || (Type == ValueType.Word && Names?.Contains(word) == true);

    public IEnumerable<string> AllWords => Names is null ? Words : Words.Concat(Names.Names.Order(StringComparer.Ordinal));
}
