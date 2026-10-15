using Stagecraft.Lang.Text;

namespace Stagecraft.Lang.Syntax;

public enum TokenKind
{
    EndOfFile, Newline, Semicolon, Comment,
    Identifier, String, Number, Duration, Scale, Percent, Angle, Dimension, Size, Hash,
    LBrace, RBrace, LParen, RParen, LBracket, RBracket,
    Comma, Colon, Dot, At, Tilde, Plus, Minus, Equals, Greater, GreaterGreater, Slash, Other, Bad,
}

public sealed class Token
{
    public required TokenKind Kind { get; init; }

    /// <summary>The exact source text of the token.</summary>
    public required string Text { get; init; }

    public required SourceSpan Span { get; init; }

    /// <summary>True when whitespace, a comment, a line start or the file start precedes the token.</summary>
    public bool LeadingSpace { get; init; }

    /// <summary>The number part of numeric tokens.</summary>
    public double Number { get; init; }

    /// <summary>ms s m f | x | % | deg | dp px — empty for plain numbers.</summary>
    public string Unit { get; init; } = "";

    public int Width { get; init; }
    public int Height { get; init; }

    public StringLiteral? StringValue { get; init; }

    public override string ToString() => $"{Kind} '{Text}'";
}
