using System.Globalization;
using System.Text;
using Stagecraft.Lang.Diagnostics;

namespace Stagecraft.Lang.Syntax;

public sealed partial class Lexer
{
    Token LexString(bool leading)
    {
        if (Peek(1) == '"' && Peek(2) == '"') return LexTripleString(leading);
        var start = pos;
        pos++;
        var parts = new List<StringPart>();
        var sb = new StringBuilder();
        var terminated = false;
        while (pos < text.Length)
        {
            var c = text[pos];
            if (c == '"') { pos++; terminated = true; break; }
            if (c is '\r' or '\n') break;
            if (c == '\\') { ReadEscape(sb); continue; }
            if (TryInterpolation(sb, parts)) continue;
            sb.Append(c);
            pos++;
        }
        if (!terminated) Report(DiagnosticCodes.UnterminatedString, start, pos, "Unterminated string; add the closing `\"`");
        return StringToken(start, leading, parts, sb, StringStyle.Normal);
    }

    Token LexRawString(bool leading)
    {
        var start = pos;
        pos += 2;
        var contentStart = pos;
        while (pos < text.Length && text[pos] is not ('"' or '\r' or '\n')) pos++;
        var content = text[contentStart..pos];
        if (pos < text.Length && text[pos] == '"') pos++;
        else Report(DiagnosticCodes.UnterminatedString, start, pos, "Unterminated raw string; add the closing `\"`");
        return StringToken(start, leading, [], new StringBuilder(content), StringStyle.Raw);
    }

    Token LexTripleString(bool leading)
    {
        var start = pos;
        pos += 3;
        var close = text.IndexOf("\"\"\"", pos, StringComparison.Ordinal);
        string raw;
        if (close < 0)
        {
            raw = text[pos..];
            pos = text.Length;
            Report(DiagnosticCodes.UnterminatedString, start, start + 3, "Unterminated triple-quoted string; add `\"\"\"`");
        }
        else
        {
            raw = text[pos..close];
            pos = close + 3;
        }
        var end = pos;
        var content = Dedent(raw);
        var parts = new List<StringPart>();
        var sb = new StringBuilder();
        var span = source.SpanOf(start, end);
        for (var i = 0; i < content.Length; i++)
        {
            var c = content[i];
            if (c == '{' && i + 1 < content.Length && content[i + 1] == '{') { sb.Append('{'); i++; continue; }
            if (c == '}' && i + 1 < content.Length && content[i + 1] == '}') { sb.Append('}'); i++; continue; }
            if (c == '{' && ReadName(content, i + 1) is { } name && i + 1 + name.Length < content.Length && content[i + 1 + name.Length] == '}')
            {
                Flush(sb, parts);
                parts.Add(new InterpolationPart(name, span));
                i += name.Length + 1;
                continue;
            }
            sb.Append(c);
        }
        return StringToken(start, leading, parts, sb, StringStyle.Triple);
    }

    Token StringToken(int start, bool leading, List<StringPart> parts, StringBuilder sb, StringStyle style)
    {
        Flush(sb, parts);
        return new Token
        {
            Kind = TokenKind.String, Text = text[start..pos], Span = source.SpanOf(start, pos), LeadingSpace = leading,
            StringValue = new StringLiteral(StringLiteral.Merge(parts), style),
        };
    }

    static void Flush(StringBuilder sb, List<StringPart> parts)
    {
        if (sb.Length == 0) return;
        parts.Add(new TextPart(sb.ToString()));
        sb.Clear();
    }

    bool TryInterpolation(StringBuilder sb, List<StringPart> parts)
    {
        var c = text[pos];
        if (c == '{' && Peek(1) == '{') { sb.Append('{'); pos += 2; return true; }
        if (c == '}' && Peek(1) == '}') { sb.Append('}'); pos += 2; return true; }
        if (c != '{') return false;
        if (ReadName(text, pos + 1) is not { } name || pos + 1 + name.Length >= text.Length || text[pos + 1 + name.Length] != '}')
        {
            return false;
        }
        Flush(sb, parts);
        var start = pos;
        pos += name.Length + 2;
        parts.Add(new InterpolationPart(name, source.SpanOf(start, pos)));
        return true;
    }

    static string? ReadName(string s, int i)
    {
        if (i >= s.Length || !(char.IsAsciiLetter(s[i]) || s[i] == '_')) return null;
        var j = i + 1;
        while (j < s.Length && (char.IsAsciiLetterOrDigit(s[j]) || s[j] == '_' || (s[j] == '-' && j + 1 < s.Length && char.IsAsciiLetterOrDigit(s[j + 1])))) j++;
        return s[i..j];
    }

    void ReadEscape(StringBuilder sb)
    {
        var start = pos;
        var next = Peek(1);
        switch (next)
        {
            case '"': sb.Append('"'); pos += 2; return;
            case '\\': sb.Append('\\'); pos += 2; return;
            case 'n': sb.Append('\n'); pos += 2; return;
            case 't': sb.Append('\t'); pos += 2; return;
            case 'u' when Peek(2) == '{':
                var close = text.IndexOf('}', pos + 3);
                var hex = close > 0 ? text[(pos + 3)..close] : "";
                if (hex.Length is >= 1 and <= 6
                    && int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code)
                    && code <= 0x10FFFF && code is not (>= 0xD800 and <= 0xDFFF))
                {
                    sb.Append(char.ConvertFromUtf32(code));
                    pos = close + 1;
                    return;
                }
                break;
            case '\0' or '\r' or '\n':
                pos++;
                Report(DiagnosticCodes.InvalidEscape, start, pos, "A `\\` at the end of a string needs a character after it");
                return;
        }
        pos += 2;
        Report(DiagnosticCodes.InvalidEscape, start, pos, $"Invalid escape `\\{next}` (use \\\" \\\\ \\n \\t or \\u{{hex}})");
        sb.Append(next);
    }

    /// <summary>Triple-quoted content: drop a leading line break and a whitespace-only last line, remove common indentation.</summary>
    static string Dedent(string raw)
    {
        var lines = raw.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();
        if (lines.Count > 1 && lines[0].Length == 0) lines.RemoveAt(0);
        if (lines.Count > 1 && string.IsNullOrWhiteSpace(lines[^1])) lines.RemoveAt(lines.Count - 1);
        var indent = lines.Where(l => !string.IsNullOrWhiteSpace(l))
                          .Select(l => l.Length - l.TrimStart(' ', '\t').Length)
                          .DefaultIfEmpty(0).Min();
        return string.Join('\n', lines.Select(l => l.Length >= indent ? l[indent..] : l.TrimStart(' ', '\t')));
    }
}
