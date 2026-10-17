using System.Text.RegularExpressions;

namespace Stagecraft.Slides.Rendering;

public enum CodeTokenKind
{
    Plain,
    Keyword,
    String,
    Number,
    Comment,
    Function,
    Type,
    Punctuation,
}

public readonly record struct CodeToken(string Text, CodeTokenKind Kind);

/// <summary>
/// A small line tokenizer for slide code (spec 04 §3 <c>code</c>): keywords, strings, numbers, comments, calls and types
/// for C#, JavaScript/TypeScript, Python, Rust, Go, JSON, PowerShell, shell and <c>.stage</c>. Good enough to colour a
/// snippet, not a parser.
/// </summary>
public static partial class SyntaxHighlighter
{
    static readonly Dictionary<string, HashSet<string>> Keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["csharp"] = Set("abstract as async await base bool break case catch class const continue default delegate do double else enum event false finally float for foreach get if in init int interface internal is let long namespace new null object out override private protected public readonly record ref return sealed set static string struct switch this throw true try typeof using var void when where while with yield"),
        ["js"] = Set("async await break case catch class const continue default delete do else export extends false finally for from function if import in instanceof let new null of return static super switch this throw true try typeof undefined var void while yield interface type enum implements readonly as"),
        ["python"] = Set("and as assert async await break class continue def del elif else except False finally for from global if import in is lambda None nonlocal not or pass raise return True try while with yield self"),
        ["rust"] = Set("as async await break const continue crate else enum extern false fn for if impl in let loop match mod move mut pub ref return self Self static struct super trait true type unsafe use where while"),
        ["go"] = Set("break case chan const continue default defer else fallthrough for func go goto if import interface map package range return select struct switch type var true false nil"),
        ["json"] = Set("true false null"),
        ["shell"] = Set("if then else elif fi for in do done while case esac function return export local echo param foreach switch true false"),
        ["stage"] = Set("scene slide target launch window place ready capture click drag move hover type keys wait together sequence caption callout zoom follow highlight theme title subtitle kicker bullets icon chip media animate background use define run"),
    };

    static HashSet<string> Set(string words) => new(words.Split(' '), StringComparer.Ordinal);

    static string Family(string? lang) => (lang ?? "").ToLowerInvariant() switch
    {
        "c#" or "cs" or "csharp" or "java" or "kotlin" or "swift" or "c" or "cpp" or "c++" => "csharp",
        "js" or "javascript" or "ts" or "typescript" or "tsx" or "jsx" => "js",
        "py" or "python" => "python",
        "rs" or "rust" => "rust",
        "go" or "golang" => "go",
        "json" or "jsonc" => "json",
        "sh" or "bash" or "zsh" or "shell" or "ps1" or "powershell" or "pwsh" => "shell",
        "stage" => "stage",
        _ => "csharp",
    };

    [GeneratedRegex("""
        (?<comment>//.*$|\#.*$|--\s.*$)
        |(?<string>@?"(?:[^"\\]|\\.)*"?|'(?:[^'\\]|\\.)*'?|`(?:[^`\\]|\\.)*`?)
        |(?<number>\b(?:0x[0-9a-fA-F_]+|\d[\d_]*(?:\.\d+)?(?:[eE][+-]?\d+)?)(?:ms|s|px|x|%|[fFdDmMuUlL])?\b)
        |(?<word>[A-Za-z_$][\w$-]*)
        |(?<space>\s+)
        |(?<punct>.)
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.Multiline)]
    private static partial Regex TokenRegex();

    public static IReadOnlyList<CodeToken> Tokenize(string line, string? language)
    {
        ArgumentNullException.ThrowIfNull(line);
        var family = Family(language);
        var keywords = Keywords[family];
        var hashComments = family is "python" or "shell" or "stage";
        var tokens = new List<CodeToken>();
        var matches = TokenRegex().Matches(line);
        for (var i = 0; i < matches.Count; i++)
        {
            var m = matches[i];
            var text = m.Value;
            CodeTokenKind kind;
            if (m.Groups["comment"].Success)
            {
                var isComment = text.StartsWith("//", StringComparison.Ordinal) && family != "python" && family != "shell"
                                || text.StartsWith('#') && hashComments
                                || text.StartsWith("--", StringComparison.Ordinal) && family == "stage";
                if (!isComment)
                {
                    // Not a comment in this language: tokenize the rest as plain punctuation + words.
                    tokens.Add(new CodeToken(text[..1], CodeTokenKind.Punctuation));
                    tokens.AddRange(Tokenize(text[1..], language));
                    continue;
                }
                kind = CodeTokenKind.Comment;
            }
            else if (m.Groups["string"].Success) kind = family == "json" && Next(matches, i) == ":" ? CodeTokenKind.Function : CodeTokenKind.String;
            else if (m.Groups["number"].Success) kind = CodeTokenKind.Number;
            else if (m.Groups["word"].Success)
            {
                kind = keywords.Contains(text) ? CodeTokenKind.Keyword
                    : Next(matches, i) == "(" ? CodeTokenKind.Function
                    : char.IsUpper(text[0]) && family is "csharp" or "js" or "rust" or "go" ? CodeTokenKind.Type
                    : family == "shell" && text.StartsWith('-') ? CodeTokenKind.Keyword
                    : CodeTokenKind.Plain;
            }
            else if (m.Groups["space"].Success) kind = CodeTokenKind.Plain;
            else kind = CodeTokenKind.Punctuation;
            tokens.Add(new CodeToken(text, kind));
        }
        return tokens;
    }

    static string? Next(MatchCollection matches, int i)
    {
        for (var j = i + 1; j < matches.Count; j++)
        {
            if (!matches[j].Groups["space"].Success) return matches[j].Value;
        }
        return null;
    }
}
