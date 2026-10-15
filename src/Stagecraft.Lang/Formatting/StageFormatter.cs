using System.Text;
using Stagecraft.Lang.Syntax;

namespace Stagecraft.Lang.Formatting;

/// <summary>
/// Canonical layout: 2-space indent, one statement per line, at most one blank line, comments kept.
/// The author's term order is kept. The result uses the source's newline style and has no BOM.
/// </summary>
public static class StageFormatter
{
    const string Indent = "  ";

    public static string Format(ParseResult parsed)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        if (parsed.HasErrors) throw new InvalidOperationException("Cannot format a script with syntax errors.");
        if (parsed.Script.InnerComments.Count > 0)
        {
            var c = parsed.Script.InnerComments[0];
            throw new InvalidOperationException(
                $"Cannot format: the comment `{c.Text}` at {c.Span.Start} sits inside ( ) or [ ] and would be lost; move it to the end of the statement or onto its own line.");
        }
        var w = new Writer();
        w.Body(parsed.Script.Statements, parsed.Script.TrailingTrivia, 0);
        var text = w.ToString();
        if (text.Length > 0 && !text.EndsWith('\n')) text += "\n";
        return parsed.Script.Source.NewLine == "\n" ? text : text.Replace("\n", parsed.Script.Source.NewLine, StringComparison.Ordinal);
    }

    sealed class Writer
    {
        readonly StringBuilder sb = new();

        public override string ToString() => sb.ToString();

        public void Body(IReadOnlyList<StatementSyntax> statements, IReadOnlyList<Trivia> trailing, int depth)
        {
            var wroteAny = false;
            var pendingBlank = false;
            void Trivia(IEnumerable<Trivia> trivia)
            {
                foreach (var t in trivia)
                {
                    if (t.Kind == TriviaKind.BlankLine)
                    {
                        pendingBlank = wroteAny;
                        continue;
                    }
                    FlushBlank();
                    Line(depth, t.Text);
                    wroteAny = true;
                }
            }
            void FlushBlank()
            {
                if (pendingBlank) sb.Append('\n');
                pendingBlank = false;
            }

            foreach (var s in statements)
            {
                Trivia(s.LeadingTrivia);
                FlushBlank();
                Statement(s, depth);
                wroteAny = true;
            }
            Trivia(trailing); // blank lines before the closing brace are dropped: only flushed before content
        }

        void Line(int depth, string text)
        {
            for (var i = 0; i < depth; i++) sb.Append(Indent);
            sb.Append(text).Append('\n');
        }

        void Statement(StatementSyntax s, int depth)
        {
            for (var i = 0; i < depth; i++) sb.Append(Indent);
            if (s.Pin is { } pin) sb.Append("at ").Append(pin.FromTakeStart ? "take " : "").Append(TermPrinter.Print(pin.Time)).Append(' ');
            sb.Append(s.Verb);
            foreach (var t in s.Terms)
            {
                if (t.BreakBefore)
                {
                    sb.Append('\n');
                    for (var i = 0; i < depth; i++) sb.Append(Indent);
                    sb.Append(Indent).Append(Indent);
                }
                else if (!t.Glued)
                {
                    sb.Append(' ');
                }
                sb.Append(TermPrinter.Print(t));
            }
            if (s.IsAsync) sb.Append(" async");
            if (s.Block is { } block)
            {
                if (block.Statements.Count == 0 && block.OpenComment is null && block.TrailingTrivia.All(t => t.Kind == TriviaKind.BlankLine))
                {
                    sb.Append(" {}");
                }
                else
                {
                    sb.Append(" {");
                    if (block.OpenComment is { } open) sb.Append("  ").Append(open.Text);
                    sb.Append('\n');
                    Body(block.Statements, block.TrailingTrivia, depth + 1);
                    for (var i = 0; i < depth; i++) sb.Append(Indent);
                    sb.Append('}');
                }
            }
            if (s.TrailingComment is { } c) sb.Append("  ").Append(c.Text);
            sb.Append('\n');
        }
    }
}
