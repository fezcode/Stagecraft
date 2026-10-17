using SkiaSharp;
using Stagecraft.Render.Text;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Text;

namespace Stagecraft.Slides.Rendering.Layouts;

/// <summary>Data for a <see cref="SlideNodeKind.Code"/> node.</summary>
sealed record CodeData(IReadOnlyList<string> Lines, string? Language, IReadOnlySet<int> Highlights, float FontSize, bool Diff, string? Caption);

/// <summary><c>code</c> (title + editor window with syntax colours, highlights and animated diff) and <c>quote</c>.</summary>
static class CodeQuoteLayouts
{
    public static void Code(SceneBuilder b)
    {
        var t = b.T;
        var c = b.Content;
        var top = SequenceLayouts.Header(b, c) - t.Space(3);
        var code = b.First("code");
        if (code is null) return;

        var lines = code.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\t", "    ", StringComparison.Ordinal).Split('\n').ToList();
        while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
        var diff = lines.Any(l => l.StartsWith("+ ", StringComparison.Ordinal) || l.StartsWith("- ", StringComparison.Ordinal)) || code.HasFlag("diff");

        var rect = new SKRect(c.Left, top, c.Right, c.Bottom);
        var chrome = 56f * t.Unit;
        var pad = t.Space(4);
        var availH = rect.Height - chrome - pad * 2;
        var gutter = 64f * t.Unit;
        var availW = rect.Width - pad * 2 - gutter;
        var size = t.CodeSize;
        var face = FontLibrary.Get(FontRole.Mono, 500);
        float longest;
        using (var font = new SKFont(face, size))
        {
            longest = lines.Count == 0 ? 0 : lines.Max(l => font.MeasureText(l));
            var fitW = longest > availW ? availW / longest : 1f;
            var fitH = lines.Count * size * 1.6f > availH ? availH / (lines.Count * size * 1.6f) : 1f;
            var fit = Math.Min(fitW, fitH);
            if (fit < 1f)
            {
                size = Math.Max(13f * t.Unit, size * fit);
                longest *= size / t.CodeSize;
                b.Warnings.Add($"slide code: code auto-shrunk to {size / t.CodeSize:P0} to fit.");
            }
        }

        var width = Math.Clamp(longest + gutter + pad * 2 + t.Space(10), Math.Min(rect.Width, 1100f * t.Unit), rect.Width);
        rect = SKRect.Create(rect.Left, rect.Top, width, rect.Height);
        var needed = chrome + pad * 2 + lines.Count * size * 1.6f;
        if (needed < rect.Height)
        {
            // Centre the window in the space under the title, at a comfortable reading width.
            var top0 = rect.Top + (rect.Height - needed) * 0.42f;
            rect = new SKRect(rect.Left, top0, rect.Right, top0 + needed);
        }
        var caption = code.Label ?? (code.CodeLanguage is { } lang ? FileNameFor(lang) : null);
        b.Add(SlideNodeKind.Code, rect, SceneBuilder.Target("code", code), code, z: 10, color: t.Surface, radius: t.Radius * 0.8f,
            data: new CodeData(lines, code.CodeLanguage, code.HighlightLines.ToHashSet(), size, diff, caption));
    }

    static string FileNameFor(string lang) => lang switch
    {
        "csharp" or "cs" or "c#" => "Program.cs",
        "js" or "javascript" => "index.js",
        "ts" or "typescript" => "index.ts",
        "python" or "py" => "main.py",
        "rust" or "rs" => "main.rs",
        "go" => "main.go",
        "json" => "config.json",
        "powershell" or "ps1" or "pwsh" => "script.ps1",
        "bash" or "sh" or "shell" => "run.sh",
        "stage" => "demo.stage",
        _ => lang,
    };

    public static void Quote(SceneBuilder b)
    {
        var t = b.T;
        var c = b.Content;
        var quote = b.First("quote") ?? b.First("title");
        if (quote is null) return;
        var colW = Math.Min(c.Width, 1440f * t.Unit);
        var x0 = c.MidX - colW / 2f;
        var scale = t.IsPortrait ? 0.72f : 1f;
        var items = new List<StackItem>();

        var markSize = 200f * t.Unit * scale;
        var markStyle = new SlideTextStyle(FontRole.Display, 800, markSize, t.Accent) { LineHeight = 0.62f, Align = SlideTextAlign.Center, MaxLines = 1 };
        var markBlock = b.Measure("“", markStyle, colW, role: "quote mark");
        items.Add(new StackItem(markBlock.Height, t.Space(3), y =>
            b.TextAt("decor", quote, markBlock, x0, y, SceneBuilder.Target("decor", null, "mark"), z: 4, text: "“")));

        var block = b.Measure(quote.Text, SlideStyles.Quote(t, scale) with { Align = SlideTextAlign.Center }, colW, c.Height * 0.55f, "quote");
        items.Add(new StackItem(block.Height, t.Space(6), y => b.TextAt("quote", quote, block, x0, y)));

        if (b.First("author") is { } author)
        {
            var (name, role) = SplitAuthor(author);
            var avatar = 88f * t.Unit;
            var nameBlock = b.Measure(name, SlideStyles.CardTitle(t, 0.9f), colW / 2, role: "author");
            var roleBlock = role is null ? null : b.Measure(role, SlideStyles.CardBody(t, 0.9f) with { MaxLines = 1 }, colW / 2, role: "author role");
            var textW = Math.Max(nameBlock.MaxLineWidth, roleBlock?.MaxLineWidth ?? 0);
            var rowW = avatar + t.Space(2.5f) + textW;
            var textH = nameBlock.Height + (roleBlock?.Height ?? 0);
            items.Add(new StackItem(Math.Max(avatar, textH), 0, y =>
            {
                var x = c.MidX - rowW / 2f;
                var target = SceneBuilder.Target("author", author);
                var image = b.First("image");
                b.Add(SlideNodeKind.Avatar, SKRect.Create(x, y + (Math.Max(avatar, textH) - avatar) / 2, avatar, avatar), target, author,
                    z: 15, color: t.Accent, color2: t.Accent2, radius: avatar / 2, text: Initials(name), data: image);
                var tx = x + avatar + t.Space(2.5f);
                var ty = y + (Math.Max(avatar, textH) - textH) / 2;
                b.TextAt("author", author, nameBlock with { BoxWidth = textW }, tx, ty, target, text: name);
                if (roleBlock is not null) b.TextAt("author", author, roleBlock with { BoxWidth = textW }, tx, ty + nameBlock.Height, target, text: role!);
            }));
        }
        SceneBuilder.Stack(items, c.Top, c.Bottom, 0.45f);
    }

    static (string Name, string? Role) SplitAuthor(SlideElement author)
    {
        if (author.Label is { } label) return (author.Text, label);
        foreach (var sep in new[] { " — ", " – ", ", " })
        {
            var at = author.Text.IndexOf(sep, StringComparison.Ordinal);
            if (at > 0) return (author.Text[..at], author.Text[(at + sep.Length)..]);
        }
        return (author.Text, null);
    }

    static string Initials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var s = string.Concat(parts.Take(2).Select(p => char.ToUpperInvariant(p[0])));
        return s.Length == 0 ? "?" : s;
    }
}
