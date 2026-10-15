namespace Stagecraft.Lang.Syntax;

/// <summary>The little the parser needs to know about verbs (implemented by the statement registry).</summary>
public interface ISyntaxHints
{
    /// <summary>Verbs whose arguments are key chords (<c>keys</c>, <c>hold-key</c>).</summary>
    bool IsChordVerb(string verb);

    /// <summary>Whether <paramref name="option"/> is an option of <paramref name="verb"/> (for continuation lines).</summary>
    bool IsOptionOf(string verb, string option);
}

public sealed class NoSyntaxHints : ISyntaxHints
{
    public static readonly NoSyntaxHints Instance = new();

    public bool IsChordVerb(string verb) => false;

    public bool IsOptionOf(string verb, string option) => false;
}
