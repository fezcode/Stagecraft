using System.Text;
using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Registry;
using Stagecraft.Lang.Semantics;

namespace Stagecraft.Lang.Docs;

/// <summary>Generates docs/language-reference.md from the statement registry, so the reference never drifts.</summary>
public static class LanguageReferenceWriter
{
    public static string Write(StatementRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        var sb = new StringBuilder();
        sb.AppendLine("# `.stage` language reference");
        sb.AppendLine();
        sb.AppendLine("<!-- Generated from the statement registry by Stagecraft.Lang.Docs.LanguageReferenceWriter. Do not edit by hand. -->");
        sb.AppendLine("<!-- Regenerate: $env:STAGECRAFT_UPDATE_DOCS=1; dotnet test --filter DocsTests -->");
        sb.AppendLine();
        sb.AppendLine("The design and rationale live in [spec 01](specs/2026-10-16-01-stage-language-design.md); this page lists what the");
        sb.AppendLine("implementation accepts. `stagecraft check <script>` validates a script against it.");
        sb.AppendLine();
        Lexical(sb);

        Section(sb, "File header", "Top level of the script only.", registry.Verbs.Where(v => v.Kind == StatementKind.Header));
        Section(sb, "Structure and control", "Scenes, groups, variables, defines, markers and runtime options.",
            registry.Verbs.Where(v => v.Kind is StatementKind.Structure or StatementKind.Control));
        Section(sb, "Target block", "Inside `target \"name\" { … }`.", registry.Verbs.Where(v => v.Kind == StatementKind.TargetSetting));
        Section(sb, "Live actions", "Executed by the runner: they drive the real application.", registry.Verbs.Where(v => v.Kind == StatementKind.Live));
        Section(sb, "Render directives", "Validated and logged by the runner, drawn by the renderer.", registry.Verbs.Where(v => v.Kind == StatementKind.Render));
        Section(sb, "Slide elements", "Inside `slide … { … }`. Phase 1 checks element names; arguments are kept for the slide engine.",
            registry.Verbs.Where(v => v.Kind == StatementKind.SlideElement));

        sb.AppendLine("## Options every statement accepts");
        sb.AppendLine();
        sb.AppendLine("- " + string.Join(", ", StatementRegistry.UniversalOptions.Select(OptionText)) + " — a label for logs and the timeline, and an author note.");
        sb.AppendLine("- Live actions and render directives also accept " + string.Join(", ", StatementRegistry.ActionOptions.Select(OptionText))
                      + " (target timeout; which target to address).");
        sb.AppendLine("- Any statement may end with `async` (do not block the sequence) and start with `at <duration>` or `at take <duration>`.");
        sb.AppendLine();

        sb.AppendLine("## Names");
        sb.AppendLine();
        sb.AppendLine("| Set | Names |");
        sb.AppendLine("|---|---|");
        foreach (var set in NameSets.All)
        {
            sb.AppendLine($"| {set.What} | {string.Join(" ", set.Names.Order(StringComparer.Ordinal).Select(n => $"`{n}`"))} |");
        }
        sb.AppendLine();
        sb.AppendLine("Role shorthands map to UI Automation control types: "
                      + string.Join(", ", SelectorVocabulary.RoleControlTypes.Select(kv => $"`{kv.Key}` → {string.Join("/", kv.Value)}")) + ".");
        sb.AppendLine("Attribute selectors take " + string.Join(", ", SelectorVocabulary.Attributes.Select(a => $"`{a}`")) + ".");
        sb.AppendLine();

        sb.AppendLine("## Key names");
        sb.AppendLine();
        sb.AppendLine(string.Join(" ", KeyNames.All.Where(k => k.Length > 1).Order(StringComparer.Ordinal).Select(k => $"`{k}`"))
                      + ", plus `a`–`z` and `0`–`9`. Aliases: `esc`, `del`, `control`, `windows`, `return`, and the characters"
                      + " `, . / - = ; ' [ ] \\` and `` ` ``. `ctrl+alt+delete` can never be injected.");
        sb.AppendLine();

        sb.AppendLine("## Diagnostics");
        sb.AppendLine();
        sb.AppendLine("| Code | Severity | Meaning |");
        sb.AppendLine("|---|---|---|");
        foreach (var (code, severity, title) in DiagnosticCodes.All)
        {
            sb.AppendLine($"| {code} | {Diagnostic.SeverityName(severity)} | {Cell(title)} |");
        }
        return sb.ToString().ReplaceLineEndings("\n");
    }

    static void Lexical(StringBuilder sb)
    {
        sb.AppendLine("## Lexical notes");
        sb.AppendLine();
        sb.AppendLine("- Comments: `# …` (a `#` followed by a space or punctuation), `// …`, `/* … */`. A `#` directly followed by a letter or");
        sb.AppendLine("  digit is a colour (`#7c5cff`) or a selector index (`ui:\"api\" #2`).");
        sb.AppendLine("- Statements end at the end of the line or at `;`. A line ending in `\\` continues; so does an indented line that");
        sb.AppendLine("  starts with an option of the statement above. Line breaks inside `( )` and `[ ]` are ignored.");
        sb.AppendLine("- Strings: `\"…\"` with `\\\" \\\\ \\n \\t \\u{hex}` escapes and `{name}` interpolation (`{{` `}}` for braces); `r\"…\"` raw");
        sb.AppendLine("  (no escapes, no interpolation); `\"\"\"…\"\"\"` multi-line, dedented, interpolated, no escapes.");
        sb.AppendLine("- `{name}` outside a string (no spaces inside the braces) is a variable; `{ … }` with spaces is a block.");
        sb.AppendLine("- Durations need a unit: `600ms`, `0.6s`, `1.5m`, `12f` (frames at the canvas fps). Scales `1.4x`, percentages `50%`,");
        sb.AppendLine("  angles `15deg`, lengths `12dp`/`120px`, sizes `1600x960`, points `(120, 225)`.");
        sb.AppendLine("- Key chords are written without spaces: `ctrl+shift+p`. Spell `[`, `]`, `(` and `)` keys by name (`lbracket`).");
        sb.AppendLine("- Runtime interpolation names: " + string.Join(", ", Checking.Expander.RuntimeNames.Order(StringComparer.Ordinal).Select(n => $"`{{{n}}}`")) + ".");
        sb.AppendLine();
    }

    static void Section(StringBuilder sb, string title, string intro, IEnumerable<VerbSpec> verbs)
    {
        sb.AppendLine($"## {title}");
        sb.AppendLine();
        sb.AppendLine(intro);
        sb.AppendLine();
        sb.AppendLine("| Statement | Arguments | Options | Summary |");
        sb.AppendLine("|---|---|---|---|");
        foreach (var v in verbs)
        {
            sb.AppendLine($"| `{v.FullName}` | {Cell(Arguments(v))} | {Cell(string.Join(", ", v.Options.Select(OptionText)))} | {Cell(v.Summary)} |");
        }
        sb.AppendLine();
    }

    static string Arguments(VerbSpec v)
    {
        var args = v.CustomSyntax is { } custom
            ? $"`{custom}`"
            : string.Join(" ", v.Positionals.Select(p =>
            {
                var text = StatementBinder.Placeholder(p) + (p.Repeat ? " …" : "");
                return p.Required ? $"`{text}`" : $"`[{text}]`";
            }));
        var block = v.Block switch
        {
            BlockRule.Required => " `{ … }`",
            BlockRule.Optional => " `[{ … }]`",
            _ => "",
        };
        var rest = v.AllowRest ? " `…`" : "";
        return (args + block + rest).Trim();
    }

    static string OptionText(ArgSpec o)
    {
        var placeholder = StatementBinder.Placeholder(o);
        var text = placeholder.Length == 0 ? $"`{o.Name}`" : $"`{o.Name} {placeholder}`";
        return text + (o.Required ? " (required)" : "") + (o.Repeat ? " (repeatable)" : "");
    }

    static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal);
}
