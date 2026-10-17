using System.Text.Json;
using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Formatting;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Slides.Model;

/// <summary>
/// Parses <see cref="SlideDefinition"/>s from bound <c>.stage</c> statements or from logged <see cref="DirectiveEvent"/>s.
/// Both paths reduce to the same <see cref="RawSlideNode"/> tree, so a slide reads identically in the CLI, the Studio
/// and a rendered take.
/// </summary>
public static class SlideParser
{
    /// <summary>All slides of a script in order, including <c>deck "file"</c> imports (resolved relative to the script).</summary>
    public static IReadOnlyList<SlideDefinition> ExtractSlidesFromScript(BoundScript script) =>
        ExtractSlidesFromScript(script, new PhysicalFileSystem(), null);

    public static IReadOnlyList<SlideDefinition> ExtractSlidesFromScript(BoundScript script, IFileSystem files, List<string>? warnings)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(files);
        var list = new List<SlideDefinition>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { SafeFullPath(script.Path) };
        foreach (var scene in script.Scenes)
        {
            Collect(scene.Children, BaseDirectoryOf(script.Path), files, warnings, visited, list);
        }
        return list;
    }

    static void Collect(
        IReadOnlyList<BoundStatement> statements,
        string? baseDir,
        IFileSystem files,
        List<string>? warnings,
        HashSet<string> visited,
        List<SlideDefinition> output)
    {
        foreach (var s in statements)
        {
            if (s.Verb == "slide")
            {
                output.Add(FromBoundStatement(s) with { BaseDirectory = baseDir });
            }
            else if (s.Verb == "deck")
            {
                ImportDeck(s, baseDir, files, warnings, visited, output);
            }
            else if (s.Children.Count > 0)
            {
                Collect(s.Children, baseDir, files, warnings, visited, output);
            }
        }
    }

    static void ImportDeck(
        BoundStatement s,
        string? baseDir,
        IFileSystem files,
        List<string>? warnings,
        HashSet<string> visited,
        List<SlideDefinition> output)
    {
        var rel = s.Values.GetOrDefault<StringLiteral>("path")?.Display;
        if (string.IsNullOrWhiteSpace(rel)) return;
        var full = SafeFullPath(Path.IsPathRooted(rel) || baseDir is null ? rel : Path.Combine(baseDir, rel));
        if (!visited.Add(full))
        {
            warnings?.Add($"deck \"{rel}\": already imported (cycle?), skipped.");
            return;
        }
        if (!files.FileExists(full))
        {
            warnings?.Add($"deck \"{rel}\": file not found ({full}).");
            return;
        }
        var check = StageChecker.CheckFile(full, files);
        foreach (var d in check.Diagnostics.Where(d => d.Severity == Lang.Diagnostics.Severity.Error))
        {
            warnings?.Add($"deck \"{rel}\": {d}");
        }
        foreach (var scene in check.Script.Scenes)
        {
            Collect(scene.Children, BaseDirectoryOf(full), files, warnings, visited, output);
        }
    }

    static string SafeFullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (ArgumentException)
        {
            return path;
        }
    }

    static string? BaseDirectoryOf(string scriptPath) =>
        string.IsNullOrEmpty(scriptPath) ? null : Path.GetDirectoryName(SafeFullPath(scriptPath));

    public static SlideDefinition FromBoundStatement(BoundStatement stmt)
    {
        ArgumentNullException.ThrowIfNull(stmt);
        var v = stmt.Values;
        var trans = v.GetOrDefault<TransitionSpec>("transition");
        var header = new SlideHeader(
            Layout: v.GetOrDefault<string>("layout") ?? "hero",
            Title: v.GetOrDefault<StringLiteral>("title")?.Display,
            Duration: v.Has("duration") ? v.Get<double>("duration") : null,
            Over: v.GetOrDefault<bool>("over"),
            Transition: trans?.Name,
            TransitionSeconds: trans?.Seconds,
            Position: v.GetOrDefault<string>("position"),
            Height: v.Has("height") ? v.Get<double>("height") : null,
            Width: v.Has("width") ? v.Get<double>("width") : null,
            Rest: stmt.Rest.Select(TermPrinter.Print).ToList());
        return Build(header, stmt.Children.Select(ToRaw).ToList());
    }

    static RawSlideNode ToRaw(BoundStatement child)
    {
        var icon = child.Values.GetOrDefault<IconRef>("icon");
        return new RawSlideNode(
            child.Verb,
            child.Values.GetOrDefault<StringLiteral>("text")?.Display,
            child.Values.GetOrDefault<IReadOnlyList<StringLiteral>>("items")?.Select(s => s.Display).ToList(),
            icon is null ? null : $"{icon.Set}:{icon.Name}",
            child.Values.GetOrDefault<string>("element"),
            child.Rest.Select(TermPrinter.Print).ToList(),
            child.Children.Select(ToRaw).ToList());
    }

    public static SlideDefinition FromDirectiveEvent(DirectiveEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        var args = evt.Args;
        string? transName = null;
        double? transSeconds = null;
        if (args.TryGetValue("transition", out var tr))
        {
            if (tr.ValueKind == JsonValueKind.String) transName = tr.GetString();
            else if (tr.ValueKind == JsonValueKind.Object)
            {
                if (tr.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String) transName = n.GetString();
                if (tr.TryGetProperty("seconds", out var s) && s.ValueKind == JsonValueKind.Number) transSeconds = s.GetDouble();
            }
        }

        var nodes = new List<RawSlideNode>();
        if (args.TryGetValue("elements", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            nodes.AddRange(arr.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).Select(ToRaw));
        }
        else
        {
            // Synthetic events (Studio preview, tests) carry elements as flat args.
            foreach (var slot in new[] { "kicker", "title", "subtitle", "body", "quote", "author", "code", "qr", "logo", "stat" })
            {
                if (Str(args, slot) is { } text) nodes.Add(new RawSlideNode(slot, text, null, null, null, [], []));
            }
            if (args.TryGetValue("bullets", out var b) && b.ValueKind == JsonValueKind.Array)
            {
                nodes.Add(new RawSlideNode("bullets", null, StrArray(b), null, null, [], []));
            }
        }

        var header = new SlideHeader(
            Layout: Str(args, "layout") ?? "hero",
            Title: Str(args, "title"),
            Duration: evt.Duration,
            Over: args.TryGetValue("over", out var ov) && ov.ValueKind == JsonValueKind.True,
            Transition: transName,
            TransitionSeconds: transSeconds,
            Position: Str(args, "position"),
            Height: Num(args, "height"),
            Width: Num(args, "width"),
            Rest: args.TryGetValue("rest", out var r) && r.ValueKind == JsonValueKind.Array ? StrArray(r) : []);
        return Build(header, nodes) with { BaseDirectory = Str(args, "baseDirectory") };
    }

    static RawSlideNode ToRaw(JsonElement node)
    {
        var children = node.TryGetProperty("children", out var ch) && ch.ValueKind == JsonValueKind.Array
            ? ch.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).Select(ToRaw).ToList()
            : [];
        return new RawSlideNode(
            Prop(node, "verb") ?? "text",
            Prop(node, "text"),
            node.TryGetProperty("items", out var it) && it.ValueKind == JsonValueKind.Array ? StrArray(it) : null,
            Prop(node, "icon"),
            Prop(node, "element"),
            node.TryGetProperty("rest", out var r) && r.ValueKind == JsonValueKind.Array ? StrArray(r) : [],
            children);
    }

    sealed record SlideHeader(
        string Layout,
        string? Title,
        double? Duration,
        bool Over,
        string? Transition,
        double? TransitionSeconds,
        string? Position,
        double? Height,
        double? Width,
        IReadOnlyList<string> Rest);

    static SlideDefinition Build(SlideHeader h, IReadOnlyList<RawSlideNode> nodes)
    {
        var body = new SlideBodyBuilder();
        foreach (var node in nodes)
        {
            SlideElementParser.Add(node, body);
        }

        // `slide <layout> "Title"` shorthand: the title positional becomes the title element unless the body has one.
        if (!string.IsNullOrWhiteSpace(h.Title) && body.Elements.All(e => e.Verb != "title"))
        {
            body.Elements.Insert(0, new SlideElement { Verb = "title", Text = h.Title });
        }

        var morph = string.Equals(h.Transition, "morph", StringComparison.OrdinalIgnoreCase) ||
                    h.Rest.Any(t => string.Equals(t, "morph", StringComparison.OrdinalIgnoreCase));
        var layout = h.Layout.ToLowerInvariant();
        return new SlideDefinition
        {
            Layout = layout,
            Id = body.SlideId,
            DurationSeconds = Math.Max(0.5, h.Duration ?? 3.0),
            TransitionKind = h.Transition,
            TransitionDurationSeconds = h.TransitionSeconds ?? (morph ? 0.7 : 0.4),
            IsOverlay = h.Over,
            OverlayPosition = (h.Position ?? "bottom").ToLowerInvariant(),
            OverlayHeightPercent = Math.Clamp(h.Height ?? 34.0, 10.0, 100.0),
            OverlayWidthPercent = h.Width is { } w ? Math.Clamp(w, 10.0, 100.0) : null,
            MorphFromPrevious = morph,
            Background = body.Background ?? new SlideBackgroundSpec(),
            Elements = body.Elements,
            Animations = body.Animations,
            Warnings = body.Warnings,
        };
    }

    static string? Str(IReadOnlyDictionary<string, JsonElement> args, string key) =>
        args.TryGetValue(key, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    static double? Num(IReadOnlyDictionary<string, JsonElement> args, string key) =>
        args.TryGetValue(key, out var el) && el.ValueKind == JsonValueKind.Number ? el.GetDouble() : null;

    static string? Prop(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    static List<string> StrArray(JsonElement arr) =>
        arr.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString() ?? "").ToList();
}
