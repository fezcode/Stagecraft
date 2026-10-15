namespace Stagecraft.Lang.Syntax;

public sealed partial class Lexer
{
    Token LexString(bool leading) => LexPlainString(leading, pos, pos + 1, StringStyle.Normal);

    Token LexRawString(bool leading) => LexPlainString(leading, pos, pos + 2, StringStyle.Raw);

    Token LexPlainString(bool leading, int start, int contentStart, StringStyle style)
    {
        pos = contentStart;
        while (pos < text.Length && text[pos] != '"') pos++;
        var content = text[contentStart..pos];
        if (pos < text.Length) pos++;
        return new Token
        {
            Kind = TokenKind.String, Text = text[start..pos], Span = source.SpanOf(start, pos), LeadingSpace = leading,
            StringValue = new StringLiteral([new TextPart(content)], style),
        };
    }
}
