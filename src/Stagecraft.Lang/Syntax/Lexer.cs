using System.Globalization;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Text;

namespace Stagecraft.Lang.Syntax;

/// <summary>
/// Hand-written lexer for the .stage language (spec 01 §2). Never throws on bad input: problems become
/// diagnostics and <see cref="TokenKind.Bad"/> tokens. Newlines inside ( ) and [ ] are not emitted.
/// </summary>
public sealed partial class Lexer(SourceText source, DiagnosticBag diagnostics)
{
    readonly string text = source.Text;
    int pos;
    int depth;

    public IReadOnlyList<Token> Lex()
    {
        var tokens = new List<Token>();
        var leading = true;
        while (true)
        {
            if (pos >= text.Length)
            {
                tokens.Add(Make(TokenKind.EndOfFile, pos, pos, leading));
                return tokens;
            }
            var c = text[pos];
            if (c is ' ' or '\t')
            {
                pos++;
                leading = true;
                continue;
            }
            if (c == '\\' && IsContinuation())
            {
                SkipContinuation();
                leading = true;
                continue;
            }
            if (c is '\r' or '\n')
            {
                var start = pos;
                pos += c == '\r' && Peek(1) == '\n' ? 2 : 1;
                if (depth == 0) tokens.Add(Make(TokenKind.Newline, start, pos, leading));
                leading = true;
                continue;
            }
            if (TryComment(leading) is { } comment)
            {
                tokens.Add(comment);
                leading = true;
                continue;
            }
            var token = c switch
            {
                '"' => LexString(leading),
                'r' when Peek(1) == '"' => LexRawString(leading),
                _ when char.IsAsciiLetter(c) || c == '_' => LexIdentifier(leading),
                _ when char.IsAsciiDigit(c) || (c == '.' && char.IsAsciiDigit(Peek(1)) && DotCanStartNumber()) => LexNumber(leading),
                '#' => LexHash(leading),
                _ => LexPunctuation(leading),
            };
            tokens.Add(token);
            leading = false;
        }
    }

    char Peek(int n) => pos + n < text.Length ? text[pos + n] : '\0';

    Token Make(TokenKind kind, int start, int end, bool leading) => new()
    {
        Kind = kind,
        Text = text[start..end],
        Span = source.SpanOf(start, end),
        LeadingSpace = leading,
    };

    void Report(string code, int start, int end, string message) =>
        diagnostics.Error(code, source.SpanOf(start, end), message);

    bool IsContinuation()
    {
        var i = pos + 1;
        while (i < text.Length && text[i] is ' ' or '\t') i++;
        return i >= text.Length || text[i] is '\r' or '\n';
    }

    void SkipContinuation()
    {
        pos++;
        while (pos < text.Length && text[pos] is ' ' or '\t') pos++;
        if (pos < text.Length && text[pos] == '\r') pos++;
        if (pos < text.Length && text[pos] == '\n') pos++;
    }

    bool DotCanStartNumber()
    {
        if (pos == 0) return true;
        var prev = text[pos - 1];
        return prev is ' ' or '\t' or '(' or ',' or '[' or '\n' or '\r';
    }

    Token? TryComment(bool leading)
    {
        var c = text[pos];
        var start = pos;
        if (c == '/' && Peek(1) == '/')
        {
            SkipToLineEnd();
            return Make(TokenKind.Comment, start, pos, leading);
        }
        if (c == '#' && !char.IsAsciiLetterOrDigit(Peek(1)))
        {
            SkipToLineEnd();
            return Make(TokenKind.Comment, start, pos, leading);
        }
        if (c == '/' && Peek(1) == '*')
        {
            var close = text.IndexOf("*/", pos + 2, StringComparison.Ordinal);
            if (close < 0)
            {
                pos = text.Length;
                Report(DiagnosticCodes.UnterminatedComment, start, start + 2, "Unterminated block comment; add `*/`");
            }
            else
            {
                pos = close + 2;
            }
            return Make(TokenKind.Comment, start, pos, leading);
        }
        return null;
    }

    void SkipToLineEnd()
    {
        while (pos < text.Length && text[pos] is not ('\r' or '\n')) pos++;
    }

    Token LexIdentifier(bool leading)
    {
        var start = pos;
        pos++;
        while (pos < text.Length)
        {
            var c = text[pos];
            if (char.IsAsciiLetterOrDigit(c) || c == '_') pos++;
            else if (c == '-' && (char.IsAsciiLetterOrDigit(Peek(1)) || Peek(1) == '_')) pos++;
            else break;
        }
        return Make(TokenKind.Identifier, start, pos, leading);
    }

    Token LexHash(bool leading)
    {
        var start = pos;
        pos++;
        while (pos < text.Length && char.IsAsciiLetterOrDigit(text[pos])) pos++;
        return Make(TokenKind.Hash, start, pos, leading);
    }

    double ReadDigits()
    {
        var start = pos;
        while (pos < text.Length && (char.IsAsciiDigit(text[pos]) || text[pos] == '_')) pos++;
        if (pos < text.Length && text[pos] == '.' && char.IsAsciiDigit(Peek(1)))
        {
            pos++;
            while (pos < text.Length && char.IsAsciiDigit(text[pos])) pos++;
        }
        var digits = text[start..pos].Replace("_", "", StringComparison.Ordinal);
        if (digits.StartsWith('.')) digits = "0" + digits;
        return double.Parse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
    }

    Token LexNumber(bool leading)
    {
        var start = pos;
        var value = ReadDigits();
        if (pos < text.Length && text[pos] == 'x' && char.IsAsciiDigit(Peek(1)))
        {
            pos++;
            var height = ReadDigits();
            if (value != Math.Floor(value) || text[start..pos].Contains('.', StringComparison.Ordinal))
            {
                Report(DiagnosticCodes.UnknownUnit, start, pos, "A size needs whole numbers, like `1600x960`");
                return Make(TokenKind.Bad, start, pos, leading);
            }
            return new Token
            {
                Kind = TokenKind.Size, Text = text[start..pos], Span = source.SpanOf(start, pos), LeadingSpace = leading,
                Width = (int)value, Height = (int)height, Number = value, Unit = "x",
            };
        }
        var unitStart = pos;
        while (pos < text.Length && (char.IsAsciiLetter(text[pos]) || text[pos] == '%')) pos++;
        var unit = text[unitStart..pos];
        var kind = unit switch
        {
            "" => TokenKind.Number,
            "ms" or "s" or "m" or "f" => TokenKind.Duration,
            "x" => TokenKind.Scale,
            "%" => TokenKind.Percent,
            "deg" => TokenKind.Angle,
            "dp" or "px" => TokenKind.Dimension,
            _ => TokenKind.Bad,
        };
        if (kind == TokenKind.Bad)
        {
            Report(DiagnosticCodes.UnknownUnit, unitStart, pos, $"Unknown unit `{unit}` (use ms, s, m, f, x, %, deg, dp or px)");
        }
        return new Token
        {
            Kind = kind, Text = text[start..pos], Span = source.SpanOf(start, pos), LeadingSpace = leading,
            Number = value, Unit = kind == TokenKind.Bad ? "" : unit,
        };
    }

    Token LexPunctuation(bool leading)
    {
        var start = pos;
        var c = text[pos];
        if (c == '>' && Peek(1) == '>')
        {
            pos += 2;
            return Make(TokenKind.GreaterGreater, start, pos, leading);
        }
        pos++;
        var kind = c switch
        {
            '{' => TokenKind.LBrace,
            '}' => TokenKind.RBrace,
            '(' => TokenKind.LParen,
            ')' => TokenKind.RParen,
            '[' => TokenKind.LBracket,
            ']' => TokenKind.RBracket,
            ',' => TokenKind.Comma,
            ':' => TokenKind.Colon,
            '.' => TokenKind.Dot,
            '@' => TokenKind.At,
            '~' => TokenKind.Tilde,
            '+' => TokenKind.Plus,
            '-' => TokenKind.Minus,
            '=' => TokenKind.Equals,
            '>' => TokenKind.Greater,
            '/' => TokenKind.Slash,
            ';' => TokenKind.Semicolon,
            '\'' or '`' or '\\' or '*' or '!' or '?' or '&' or '|' or '$' or '^' or '<' => TokenKind.Other,
            _ => TokenKind.Bad,
        };
        // Braces delimit statements, so an unclosed ( or [ cannot swallow the rest of the file.
        if (kind is TokenKind.LBrace or TokenKind.RBrace) depth = 0;
        else if (kind is TokenKind.LParen or TokenKind.LBracket) depth++;
        else if (kind is TokenKind.RParen or TokenKind.RBracket && depth > 0) depth--;
        if (kind == TokenKind.Bad)
        {
            // Keep surrogate pairs together so one stray emoji is one diagnostic.
            if (char.IsHighSurrogate(c) && pos < text.Length && char.IsLowSurrogate(text[pos])) pos++;
            var shown = char.IsControl(c) ? $"U+{(int)c:X4}" : text[start..pos];
            Report(DiagnosticCodes.UnexpectedCharacter, start, pos, $"Unexpected character `{shown}`");
        }
        return Make(kind, start, pos, leading);
    }
}
