using SkiaSharp;
using Stagecraft.Slides.Animations;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Text;

namespace Stagecraft.Slides.Rendering.Layouts;

/// <summary>Marks a text node whose number counts up (<c>stat "3"</c>), re-laid out every frame.</summary>
sealed record CountUpData(string Raw, double From);

/// <summary><c>stats</c> (1–4 huge numbers with labels) and <c>end</c> (logo, URL, QR, handles).</summary>
static class StatsEndLayouts
{
    public static void Stats(SceneBuilder b)
    {
        var t = b.T;
        var c = b.Content;
        var stats = b.All("stat").Take(4).ToList();
        var hasHeader = b.First("title") is not null || b.First("kicker") is not null;
        var top = hasHeader ? SequenceLayouts.Header(b, c, centred: true) : c.Top;
        if (stats.Count == 0) return;
        if (b.Slide.ElementsOf("stat").Count() > 4) b.Warnings.Add("slide stats: showing the first 4 stats.");

        var vertical = t.IsPortrait && stats.Count > 1;
        var n = stats.Count;
        var numberScale = vertical ? 1.0f : n switch { 1 => 1.6f, 2 => 1.45f, 3 => 1.0f, _ => 0.8f };
        var area = new SKRect(c.Left, top, c.Right, c.Bottom);
        var cellW = vertical ? area.Width : area.Width / n;
        var cellH = vertical ? area.Height / n : area.Height;

        for (var i = 0; i < n; i++)
        {
            var stat = stats[i];
            var cell = vertical
                ? SKRect.Create(area.Left, area.Top + i * cellH, cellW, cellH)
                : SKRect.Create(area.Left + i * cellW, area.Top, cellW, cellH);
            var idx = new StaggerIndex(Item: i);
            var target = SceneBuilder.Target("stat", stat, "stats");
            var w = cell.Width - t.Space(6);
            var numStyle = SlideStyles.StatNumber(t, numberScale) with { Color = t.Ink };
            var numBlock = b.Measure(stat.Text, numStyle, w, role: "stat");
            var label = stat.Label ?? stat.Child("label")?.Text;
            var labelBlock = label is null ? null
                : b.Measure(label, SlideStyles.Subtitle(t, n >= 3 ? 0.78f : 0.9f) with { Align = SlideTextAlign.Center, MaxLines = 2 }, w, role: "stat label");
            var iconH = stat.Icon is null ? 0 : 56f * t.Unit;
            var items = new List<StackItem>();
            if (stat.Icon is { } icon)
            {
                items.Add(new StackItem(iconH, t.Space(3), y => b.Add(SlideNodeKind.Icon, SKRect.Create(cell.MidX - iconH / 2, y, iconH, iconH),
                    target, stat, idx, z: 15, color: t.AccentText, color2: t.Accent2, icon: icon)));
            }
            items.Add(new StackItem(numBlock.Height, t.Space(2.5f), y =>
            {
                var node = new SlideNode
                {
                    Kind = SlideNodeKind.Text,
                    Rect = SKRect.Create(cell.MidX - w / 2, y, w, numBlock.Height),
                    Target = target,
                    Index = idx,
                    Element = stat,
                    Text = stat.Text,
                    Style = numStyle,
                    Block = numBlock,
                    Color = t.Ink,
                    Color2 = t.AccentText,
                    Z = 20,
                    Data = new CountUpData(stat.Text, stat.CountFrom ?? b.Slide.Animations.FirstOrDefault(a => target.Matches(a.Target) && a.CountFrom is not null)?.CountFrom ?? 0),
                };
                b.Scene.Add(node);
            }));
            if (labelBlock is not null)
            {
                items.Add(new StackItem(labelBlock.Height, 0, y => b.TextAt("stat-label", stat, labelBlock, cell.MidX - w / 2, y, target, idx, text: label!)));
            }
            SceneBuilder.Stack(items, cell.Top, cell.Bottom, 0.45f);

            if (i > 0 && !vertical)
            {
                b.Add(SlideNodeKind.Line, SKRect.Create(cell.Left - t.Unit * 0.5f, cell.MidY - cellH * 0.22f, t.Unit, cellH * 0.44f),
                    SceneBuilder.Target("divider", null, "separator"), z: 3, color: t.Border, radius: t.Unit);
            }
        }
    }

    public static void End(SceneBuilder b)
    {
        var t = b.T;
        var c = b.Content;
        var qr = b.First("qr");
        var twoCol = qr is not null && !t.IsPortrait;
        var colW = twoCol ? c.Width * 0.58f : Math.Min(c.Width, 1400f * t.Unit);
        var x0 = twoCol ? c.Left : c.MidX - colW / 2f;
        var align = twoCol ? SlideTextAlign.Left : SlideTextAlign.Center;
        var items = new List<StackItem>();

        if (b.First("logo") is { } logo)
        {
            var h = 128f * t.Unit;
            items.Add(new StackItem(h, t.Space(5), y => b.Add(SlideNodeKind.Logo,
                twoCol ? SKRect.Create(x0, y, h * 3, h) : SKRect.Create(c.MidX - h * 1.5f, y, h * 3, h),
                SceneBuilder.Target("logo", logo), logo, z: 15, text: logo.Text, data: twoCol ? "left" : "center")));
        }
        if (b.First("kicker") is { } kicker)
        {
            var kb = b.Measure(kicker.Text, SlideStyles.Kicker(t) with { Align = align }, colW, role: "kicker");
            items.Add(new StackItem(kb.Height, t.Space(2), y => b.TextAt("kicker", kicker, kb, x0, y)));
        }
        if (b.First("title") is { } title)
        {
            var isUrl = !title.Text.Contains(' ', StringComparison.Ordinal) && title.Text.Contains('.', StringComparison.Ordinal);
            var style = SlideStyles.Title(t, isUrl ? (t.IsPortrait ? 0.75f : 1.2f) : 1.4f) with { Align = align, MaxLines = 2 };
            var block = b.Measure(title.Text, style, colW, role: "title");
            items.Add(new StackItem(block.Height, t.Space(3), y => b.TextAt("title", title, block, x0, y)));
        }
        if ((b.First("subtitle") ?? b.First("body")) is { } sub)
        {
            var block = b.Measure(sub.Text, SlideStyles.Subtitle(t, 0.9f) with { Align = align }, colW, role: "subtitle");
            items.Add(new StackItem(block.Height, t.Space(5), y => b.TextAt("subtitle", sub, block, x0, y)));
        }

        var handles = b.All("label").Concat(b.All("text")).ToList();
        if (handles.Count > 0)
        {
            var style = SlideStyles.Body(t, 0.8f) with { Color = t.Ink, MaxLines = 1 };
            var blocks = handles.Select(h => b.Measure(h.Text, style, colW, role: "handle")).ToList();
            var icon = 28f * t.Unit;
            var padX = t.Space(2.5f);
            var widths = blocks.Select(bl => padX * 2 + icon + t.Space(1.25f) + bl.MaxLineWidth).ToList();
            var gap = t.Space(1.5f);
            var rowW = widths.Sum() + gap * (widths.Count - 1);
            var h = blocks.Max(bl => bl.Height) + t.Space(2.5f);
            items.Add(new StackItem(h, 0, y =>
            {
                var x = align == SlideTextAlign.Center ? c.MidX - rowW / 2 : x0;
                for (var i = 0; i < handles.Count; i++)
                {
                    var idx = new StaggerIndex(Item: i);
                    var target = SceneBuilder.Target("chip", handles[i], "handle", "handles");
                    b.Add(SlideNodeKind.Pill, SKRect.Create(x, y, widths[i], h), target, handles[i], idx, z: 18, color: t.Ink, radius: h / 2);
                    b.Add(SlideNodeKind.Icon, SKRect.Create(x + padX, y + (h - icon) / 2, icon, icon), target, handles[i], idx, z: 19,
                        color: t.AccentText, icon: HandleIcon(handles[i]));
                    b.TextAt("handle", handles[i], blocks[i] with { BoxWidth = blocks[i].MaxLineWidth }, x + padX + icon + t.Space(1.25f),
                        y + (h - blocks[i].Height) / 2, target, idx);
                    x += widths[i] + gap;
                }
            }));
        }
        SceneBuilder.Stack(items, c.Top, c.Bottom, 0.46f);

        if (qr is not null)
        {
            var s = twoCol ? Math.Min(c.Height * 0.62f, c.Width * 0.3f) : Math.Min(c.Width * 0.5f, 360f * t.Unit);
            var rect = twoCol
                ? SKRect.Create(c.Right - s, c.MidY - s / 2 - t.Space(2), s, s)
                : SKRect.Create(c.MidX - s / 2, c.Bottom - s - t.Space(6), s, s);
            var target = SceneBuilder.Target("qr", qr);
            b.Add(SlideNodeKind.Qr, rect, target, qr, z: 15, text: qr.Text);
            var caption = qr.Label ?? "Scan to open";
            var cb = b.Measure(caption, SlideStyles.Label(t, t.Muted) with { Align = SlideTextAlign.Center }, s, role: "qr caption");
            b.TextAt("qr-caption", qr, cb, rect.Left, rect.Bottom + t.Space(2), target, text: caption);
        }
    }

    static string HandleIcon(SlideElement el)
    {
        if (el.Icon is { } icon) return icon;
        var s = el.Text.ToLowerInvariant();
        return s.StartsWith('@') ? "lucide:at-sign"
            : s.Contains("github", StringComparison.Ordinal) ? "phosphor:github-logo"
            : s.Contains("linkedin", StringComparison.Ordinal) ? "phosphor:linkedin-logo"
            : s.Contains("youtube", StringComparison.Ordinal) ? "phosphor:youtube-logo"
            : s.Contains("x.com", StringComparison.Ordinal) || s.Contains("twitter", StringComparison.Ordinal) ? "phosphor:x-logo"
            : s.Contains('@', StringComparison.Ordinal) ? "lucide:mail"
            : "lucide:link";
    }
}
