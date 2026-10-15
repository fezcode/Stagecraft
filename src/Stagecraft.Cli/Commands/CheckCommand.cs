using System.Text.Json;
using Stagecraft.Cli.Output;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Diagnostics;

namespace Stagecraft.Cli.Commands;

static class CheckCommand
{
    public static int Run(CommandArgs args, TextWriter stdout, TextWriter stderr, IScriptFiles files)
    {
        var result = StageChecker.CheckFile(args.Script, files);
        if (args.Has("--json")) WriteJson(args.Script, result.Diagnostics, stdout);
        else DiagnosticPrinter.Print(result.Diagnostics, result.Parsed.Script.Source, stdout);
        return result.HasErrors ? ExitCodes.ScriptError : ExitCodes.Ok;
    }

    static void WriteJson(string file, IReadOnlyList<Diagnostic> diagnostics, TextWriter stdout)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteString("file", file);
            w.WriteStartArray("diagnostics");
            foreach (var d in diagnostics) DiagnosticPrinter.WriteJson(w, d);
            w.WriteEndArray();
            w.WriteNumber("errors", diagnostics.Count(d => d.Severity == Severity.Error));
            w.WriteNumber("warnings", diagnostics.Count(d => d.Severity == Severity.Warning));
            w.WriteEndObject();
        }
        stdout.WriteLine(System.Text.Encoding.UTF8.GetString(stream.ToArray()));
    }
}
