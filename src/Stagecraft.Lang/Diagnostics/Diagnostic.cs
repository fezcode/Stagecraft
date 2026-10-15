using Stagecraft.Lang.Text;

namespace Stagecraft.Lang.Diagnostics;

public enum Severity { Error, Warning, Info }

/// <summary>A suggested fix: replace <see cref="Span"/> with <see cref="NewText"/>.</summary>
public sealed record TextEdit(SourceSpan Span, string NewText);

public sealed record Diagnostic(string Code, Severity Severity, string Message, SourceSpan Span, string Path)
{
    public IReadOnlyList<TextEdit> Fixes { get; init; } = [];
    public IReadOnlyList<SourceSpan> Related { get; init; } = [];

    public static string SeverityName(Severity severity) => severity switch
    {
        Severity.Error => "error",
        Severity.Warning => "warning",
        _ => "info",
    };

    /// <summary><c>path:line:col  error STG0101  message</c></summary>
    public string Format() =>
        $"{Path}:{Span.Start.Line}:{Span.Start.Column}  {SeverityName(Severity)} {Code}  {Message}";
}
