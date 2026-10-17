using System.Globalization;
using System.Text.Json;
using Stagecraft.Cli.Output;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Formatting;
using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Syntax;

namespace Stagecraft.Cli.Commands;

static class PlanCommand
{
    public static int Run(CommandArgs args, TextWriter stdout, TextWriter stderr, IScriptFiles files)
    {
        var result = StageChecker.CheckFile(args.Script, files);
        if (result.HasErrors)
        {
            DiagnosticPrinter.Print(result.Diagnostics, result.Parsed.Script.Source, stdout);
            return ExitCodes.ScriptError;
        }
        var plan = Planner.Build(result);
        var diagnostics = result.Diagnostics.Concat(plan.Diagnostics).ToList();
        if (args.Has("--json"))
        {
            WriteJson(plan, stdout);
            return ExitCodes.Ok;
        }
        if (diagnostics.Count > 0) DiagnosticPrinter.Print(diagnostics, result.Parsed.Script.Source, stdout);
        if (plan.Script.Header.Title is { } title) stdout.WriteLine(title);
        foreach (var scene in plan.Root.Children) WriteNode(scene, 0, stdout);
        stdout.WriteLine($"total: {Seconds(plan.Duration)} s");
        return ExitCodes.Ok;
    }

    static void WriteNode(PlanNode node, int depth, TextWriter stdout)
    {
        var text = Text(node);
        var flags = (node.Async ? " (async)" : "") + (node.Repeat > 1 ? $" (×{node.Repeat})" : "");
        stdout.WriteLine($"{new string(' ', depth * 2)}{Range(node)}  {node.Id}  {text}{flags}");
        foreach (var child in node.Children) WriteNode(child, depth + 1, stdout);
    }

    static string Text(PlanNode node)
    {
        if (node.Statement is not { } s) return "";
        if (s.Verb == "sequence" && s.ExpandedFrom is { } from) return $"sequence  (expanded from `use` at line {from.Start.Line})";
        return TermPrinter.PrintStatementHead(s.Syntax);
    }

    static string Range(PlanNode node)
    {
        var exact = node.Start.IsExact && node.End.IsExact;
        return $"{(exact ? "" : "~")}{F2(node.Start.Lo)}–{F2(node.End.Hi)}s";
    }

    static string F2(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);

    static string F1(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);

    static string Seconds(Estimate e) => e.IsExact ? F1(e.Lo) : $"{F1(e.Lo)}–{F1(e.Hi)}";

    static void WriteJson(Plan plan, TextWriter stdout)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteString("title", plan.Script.Header.Title);
            WriteEstimate(w, "duration", plan.Duration);
            w.WriteStartArray("nodes");
            foreach (var scene in plan.Root.Children) WriteNodeJson(w, scene, 0);
            w.WriteEndArray();
            w.WriteEndObject();
        }
        stdout.WriteLine(System.Text.Encoding.UTF8.GetString(stream.ToArray()));
    }

    internal static void WriteNodeJson(Utf8JsonWriter w, PlanNode node, int depth)
    {
        w.WriteStartObject();
        w.WriteString("id", node.Id);
        w.WriteString("kind", node.Kind.ToString().ToLowerInvariant());
        w.WriteString("verb", node.Statement?.Verb);
        w.WriteString("label", node.Statement?.Label);
        w.WriteString("text", Text(node));
        w.WriteNumber("line", node.Statement?.Span.Start.Line ?? 0);
        WriteEstimate(w, "start", node.Start);
        WriteEstimate(w, "end", node.End);
        w.WriteBoolean("async", node.Async);
        w.WriteBoolean("hidden", node.Hidden);
        w.WriteNumber("repeat", node.Repeat);
        w.WriteNumber("depth", depth);
        w.WriteEndObject();
        foreach (var child in node.Children) WriteNodeJson(w, child, depth + 1);
    }

    internal static void WriteEstimate(Utf8JsonWriter w, string name, Estimate e)
    {
        w.WriteStartObject(name);
        w.WriteNumber("lo", Math.Round(e.Lo, 4));
        w.WriteNumber("hi", Math.Round(e.Hi, 4));
        w.WriteEndObject();
    }
}
