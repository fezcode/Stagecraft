using Stagecraft.Cli.Output;
using Stagecraft.Lang.Formatting;
using Stagecraft.Lang.Syntax;

namespace Stagecraft.Cli.Commands;

static class FmtCommand
{
    public static int Run(CommandArgs args, TextWriter stdout, TextWriter stderr, IScriptFiles files)
    {
        var parsed = StageParser.Parse(files.ReadAllText(args.Script), args.Script);
        if (parsed.HasErrors)
        {
            DiagnosticPrinter.Print(parsed.Diagnostics, parsed.Script.Source, stdout);
            stderr.WriteLine($"stagecraft fmt: {args.Script} was not changed; fix the syntax errors first.");
            return ExitCodes.ScriptError;
        }
        var source = parsed.Script.Source;
        if (parsed.Script.InnerComments.Count > 0)
        {
            var c = parsed.Script.InnerComments[0];
            stderr.WriteLine($"stagecraft fmt: {args.Script} was not changed: the comment `{c.Text}` at {c.Span.Start} sits inside ( ) or [ ] "
                             + "and would be lost; move it to the end of the statement or onto its own line.");
            return ExitCodes.ScriptError;
        }
        var formatted = StageFormatter.Format(parsed);
        if (formatted == source.Text)
        {
            stdout.WriteLine($"already formatted: {args.Script}");
            return ExitCodes.Ok;
        }
        if (args.Has("--check"))
        {
            stdout.WriteLine($"would reformat {args.Script}");
            return ExitCodes.ScriptError;
        }
        files.WriteAllText(args.Script, formatted, source.HasBom);
        stdout.WriteLine($"formatted {args.Script}");
        return ExitCodes.Ok;
    }
}
