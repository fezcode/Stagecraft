namespace Stagecraft.Lang.Syntax;

public enum StringStyle { Normal, Raw, Triple }

public abstract record StringPart;

public sealed record TextPart(string Text) : StringPart;

public sealed record StringLiteral(IReadOnlyList<StringPart> Parts, StringStyle Style)
{
    public bool IsConstant => Parts.All(p => p is TextPart);

    public string ConstantText => string.Concat(Parts.OfType<TextPart>().Select(p => p.Text));

    public static StringLiteral Constant(string text) => new([new TextPart(text)], StringStyle.Normal);
}
