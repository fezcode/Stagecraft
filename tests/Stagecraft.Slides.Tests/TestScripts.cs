using System.Text.Json;
using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Formatting;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Stagecraft.Slides.Model;
using Stagecraft.Timeline.Events;
using Xunit;

namespace Stagecraft.Slides.Tests;

/// <summary>Checks small scripts in memory and mirrors the runner's directive logging for parse-path parity tests.</summary>
static class TestScripts
{
    public static readonly string ScriptPath = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "stagecraft-slide-tests", "demo.stage"));

    public static CheckResult Check(string body, IDictionary<string, string>? extraFiles = null)
    {
        var source = "target \"app\" { attach }\nscene \"Demo\" {\n" + body + "\n}\n";
        var files = new Dictionary<string, string> { [ScriptPath] = source };
        if (extraFiles is not null)
        {
            foreach (var (k, v) in extraFiles) files[k] = v;
        }
        var fs = new InMemoryFileSystem(files);
        var check = StageChecker.CheckFile(ScriptPath, fs);
        Assert.False(check.HasErrors, string.Join("\n", check.Diagnostics));
        return check;
    }

    public static IReadOnlyList<SlideDefinition> Slides(string body) =>
        SlideParser.ExtractSlidesFromScript(Check(body).Script, new InMemoryFileSystem(new Dictionary<string, string>()), null);

    public static SlideDefinition Slide(string body) => Slides(body).Single();

    public static IEnumerable<BoundStatement> SlideStatements(CheckResult check) =>
        check.Script.Scenes.SelectMany(s => s.Children).Where(s => s.Verb == "slide");

    /// <summary>The same JSON shape <c>DirectiveLogger</c> writes for a slide (values, rest, nested elements).</summary>
    public static DirectiveEvent ToDirective(BoundStatement stmt)
    {
        var args = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (key, val) in stmt.Values.All)
        {
            args[key] = val switch
            {
                StringLiteral s => JsonSerializer.SerializeToElement(s.Display),
                TransitionSpec t => JsonSerializer.SerializeToElement(new { name = t.Name, seconds = t.Seconds, color = t.Color }),
                bool or int or double or string => JsonSerializer.SerializeToElement(val),
                _ => JsonSerializer.SerializeToElement(val.ToString()),
            };
        }
        if (stmt.Rest.Count > 0) args["rest"] = JsonSerializer.SerializeToElement(stmt.Rest.Select(TermPrinter.Print).ToArray());
        if (stmt.Children.Count > 0) args["elements"] = JsonSerializer.SerializeToElement(Children(stmt.Children));
        return new DirectiveEvent
        {
            T = 1.0,
            Name = "slide",
            Args = args,
            Duration = stmt.Values.Has("duration") ? stmt.Values.Get<double>("duration") : 3.0,
        };
    }

    static List<Dictionary<string, object?>> Children(IReadOnlyList<BoundStatement> children) =>
        children.Select(c =>
        {
            var d = new Dictionary<string, object?> { ["verb"] = c.Verb };
            if (c.Values.GetOrDefault<StringLiteral>("text") is { } s) d["text"] = s.Display;
            if (c.Values.GetOrDefault<IReadOnlyList<StringLiteral>>("items") is { } items) d["items"] = items.Select(i => i.Display).ToArray();
            if (c.Values.GetOrDefault<IconRef>("icon") is { } icon) d["icon"] = $"{icon.Set}:{icon.Name}";
            if (c.Values.GetOrDefault<string>("element") is { } el) d["element"] = el;
            if (c.Rest.Count > 0) d["rest"] = c.Rest.Select(TermPrinter.Print).ToArray();
            if (c.Children.Count > 0) d["children"] = Children(c.Children);
            return d;
        }).ToList();
}
