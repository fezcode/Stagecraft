using System.Globalization;
using SkiaSharp;
using Stagecraft.Slides.Animations;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Text;

namespace Stagecraft.Slides.Rendering.Layouts;

/// <summary>One step, milestone or tile: from a <c>group { icon … title … body … label … }</c>, a bullet, or a stat/label.</summary>
sealed record SequenceItem(SlideElement Source, string Title, string? Body, string? Icon, string? Label);

/// <summary><c>steps</c> (numbered, connector line), <c>timeline</c> (line and milestones) and <c>grid</c> (feature tiles).</summary>
static class SequenceLayouts
{
    public static List<SequenceItem> Items(SceneBuilder b, int max)
    {
        var list = new List<SequenceItem>();
        foreach (var g in b.All("group"))
        {
            var title = g.Child("title")?.Text ?? g.Child("text")?.Text ?? g.Child("stat")?.Text ?? g.Text;
            list.Add(new SequenceItem(g, title, g.Child("body")?.Text ?? g.Child("subtitle")?.Text,
                g.Child("icon")?.Icon ?? g.Icon, g.Child("label")?.Text ?? g.Child("kicker")?.Text ?? g.Label));
        }
        if (list.Count == 0 && b.First("bullets") is { } bullets)
        {
            list.AddRange(bullets.Items.Select(i => SplitTitleBody(bullets, i)));
        }
        if (list.Count == 0)
        {
            list.AddRange(b.Slide.Elements.Where(e => e.Verb is "stat" or "label" or "text" && e.Placement?.HasPosition != true)
                .Select(e => new SequenceItem(e, e.Text, e.Label, e.Icon, null)));
        }
        if (list.Count > max)
        {
            b.Warnings.Add($"slide {b.Slide.Layout}: {list.Count} items, showing the first {max}.");
            list = list.Take(max).ToList();
        }
        return list;
    }

    /// <summary>A bullet "Title — body" (or "Title: body") becomes a titled item.</summary>
    static SequenceItem SplitTitleBody(SlideElement src, string text)
    {
        foreach (var sep in new[] { " — ", " – ", ": " })
        {
            var at = text.IndexOf(sep, StringComparison.Ordinal);
            if (at > 0) return new SequenceItem(src, text[..at], text[(at + sep.Length)..], null, null);
        }
        return new SequenceItem(src, text, null, null, null);
    }

    /// <summary>Kicker + title at the top-left; returns the y below them.</summary>
    public static float Header(SceneBuilder b, SKRect c, bool centred = false)
    {
        var t = b.T;
        var y = c.Top;
        var align = centred ? SlideTextAlign.Center : SlideTextAlign.Left;
        if (b.First("kicker") is { } kicker)
        {
            var kb = b.Measure(kicker.Text, SlideStyles.Kicker(t) with { Align = align }, c.Width, role: "kicker");
            b.TextAt("kicker", kicker, kb, c.Left, y);
            y += kb.Height + t.Space(1.5f);
        }
        if (b.First("title") is { } title)
        {
            var block = b.Measure(title.Text, SlideStyles.Title(t, 0.92f) with { MaxLines = 2, Align = align }, c.Width, role: "title");
            b.TextAt("title", title, block, c.Left, y);
            y += block.Height + t.Space(2);
        }
        if (b.First("subtitle") is { } sub)
        {
            var block = b.Measure(sub.Text, SlideStyles.Subtitle(t, 0.82f) with { MaxLines = 2, Align = align, Balance = false }, c.Width, role: "subtitle");
            b.TextAt("subtitle", sub, block, c.Left, y);
            y += block.Height;
        }
        return y + t.Space(7);
    }

    public static void Steps(SceneBuilder b)
    {
        var t = b.T;
        var c = b.Content;
        var top = Header(b, c);
        var items = Items(b, 5);
        if (items.Count == 0) return;
        var badge = 96f * t.Unit;
        var vertical = t.IsPortrait;
        var area = new SKRect(c.Left, top, c.Right, c.Bottom);
        var connector = SceneBuilder.Target("connector", null, "line");
        var first = b.Scene.Nodes.Count;

        if (!vertical)
        {
            var gap = t.Space(5);
            var colW = (area.Width - gap * (items.Count - 1)) / items.Count;
            var by = area.Top;
            if (items.Count > 1)
            {
                b.Add(SlideNodeKind.Line, new SKRect(area.Left + badge / 2, by + badge / 2 - t.Unit, area.Left + (colW + gap) * (items.Count - 1) + badge / 2, by + badge / 2 + t.Unit),
                    connector, z: 6, color: t.BorderStrong, color2: t.Accent, radius: t.Unit);
            }
            for (var i = 0; i < items.Count; i++)
            {
                var x = area.Left + i * (colW + gap);
                StepColumn(b, items[i], i, x, by, colW, badge);
            }
        }
        else
        {
            var rowH = area.Height / items.Count;
            if (items.Count > 1)
            {
                b.Add(SlideNodeKind.Line, new SKRect(area.Left + badge / 2 - t.Unit, area.Top + badge / 2, area.Left + badge / 2 + t.Unit, area.Top + rowH * (items.Count - 1) + badge / 2),
                    connector, z: 6, color: t.BorderStrong, color2: t.Accent, radius: t.Unit);
            }
            for (var i = 0; i < items.Count; i++)
            {
                var y = area.Top + i * rowH;
                AddBadge(b, items[i], i, SKRect.Create(area.Left, y, badge, badge));
                TextColumn(b, items[i], i, area.Left + badge + t.Space(3), y + t.Space(0.5f), area.Width - badge - t.Space(3), rowH - t.Space(2), step: true);
            }
        }
        b.CentreFrom(first, area.Top, area.Bottom, 0.42f);
    }

    static void StepColumn(SceneBuilder b, SequenceItem item, int i, float x, float y, float w, float badge)
    {
        AddBadge(b, item, i, SKRect.Create(x, y, badge, badge));
        TextColumn(b, item, i, x, y + badge + b.T.Space(4), w, b.Content.Bottom - y - badge, step: true);
    }

    static void AddBadge(SceneBuilder b, SequenceItem item, int i, SKRect rect)
    {
        var target = SceneBuilder.Target("card", item.Source, "step", "steps", "badge");
        b.Add(SlideNodeKind.NumberBadge, rect, target, item.Source, new StaggerIndex(Item: i), z: 14, color: b.T.Accent, color2: b.T.Accent2,
            radius: rect.Height / 2, icon: item.Icon, text: (i + 1).ToString(CultureInfo.InvariantCulture));
    }

    static void TextColumn(SceneBuilder b, SequenceItem item, int i, float x, float y, float w, float h, bool step)
    {
        var t = b.T;
        var idx = new StaggerIndex(Item: i);
        var target = SceneBuilder.Target("card", item.Source, step ? "step" : "tile", step ? "steps" : "tiles");
        var label = item.Label ?? (step ? $"Step {i + 1:00}" : null);
        if (label is not null)
        {
            var lb = b.Measure(label, SlideStyles.Label(t, t.AccentText), w, role: "label");
            b.TextAt("card-label", item.Source, lb, x, y, target, idx, text: label);
            y += lb.Height + t.Space(1.5f);
        }
        var tb = b.Measure(item.Title, SlideStyles.CardTitle(t), w, role: "item title");
        b.TextAt("card-title", item.Source, tb, x, y, target, idx, text: item.Title);
        y += tb.Height + t.Space(1.25f);
        if (!string.IsNullOrEmpty(item.Body))
        {
            var bb = b.Measure(item.Body, SlideStyles.CardBody(t), w, role: "item body");
            b.TextAt("card-body", item.Source, bb, x, y, target, idx, text: item.Body);
        }
    }

    public static void Timeline(SceneBuilder b)
    {
        var t = b.T;
        var c = b.Content;
        var top = Header(b, c);
        var items = Items(b, 6);
        if (items.Count == 0) return;
        var line = SceneBuilder.Target("connector", null, "line", "timeline");
        var dot = 30f * t.Unit;
        var first = b.Scene.Nodes.Count;

        if (!t.IsPortrait)
        {
            var area = new SKRect(c.Left, top, c.Right, c.Bottom);
            var ly = area.Top + t.Space(8);
            b.Add(SlideNodeKind.Line, new SKRect(area.Left, ly - t.Unit, area.Right, ly + t.Unit), line, z: 6, color: t.BorderStrong, color2: t.Accent, radius: t.Unit);
            var colW = area.Width / items.Count;
            for (var i = 0; i < items.Count; i++)
            {
                var cx = area.Left + colW * i + t.Space(1) + dot / 2;
                var idx = new StaggerIndex(Item: i);
                var target = SceneBuilder.Target("card", items[i].Source, "milestone", "milestones");
                b.Add(SlideNodeKind.Dot, SKRect.Create(cx - dot / 2, ly - dot / 2, dot, dot), target, items[i].Source, idx, z: 14, color: t.Accent, color2: t.Accent2);
                var textX = cx - dot / 2;
                var w = colW - t.Space(4);
                if (items[i].Label is { } label)
                {
                    var lb = b.Measure(label, SlideStyles.Label(t, t.AccentText), w, role: "milestone label");
                    b.TextAt("card-label", items[i].Source, lb, textX, ly - dot - lb.Height - t.Space(1), target, idx, text: label);
                }
                TextColumnNoLabel(b, items[i], idx, target, textX, ly + dot + t.Space(2), w, area.Bottom - ly);
            }
        }
        else
        {
            var lx = c.Left + dot / 2;
            var rowH = (c.Bottom - top) / items.Count;
            b.Add(SlideNodeKind.Line, new SKRect(lx - t.Unit, top, lx + t.Unit, c.Bottom - rowH / 2), line, z: 6, color: t.BorderStrong, color2: t.Accent, radius: t.Unit);
            for (var i = 0; i < items.Count; i++)
            {
                var y = top + i * rowH;
                var idx = new StaggerIndex(Item: i);
                var target = SceneBuilder.Target("card", items[i].Source, "milestone", "milestones");
                b.Add(SlideNodeKind.Dot, SKRect.Create(c.Left, y, dot, dot), target, items[i].Source, idx, z: 14, color: t.Accent, color2: t.Accent2);
                var x = c.Left + dot + t.Space(3);
                var w = c.Width - dot - t.Space(3);
                var ty = y;
                if (items[i].Label is { } label)
                {
                    var lb = b.Measure(label, SlideStyles.Label(t, t.AccentText), w, role: "milestone label");
                    b.TextAt("card-label", items[i].Source, lb, x, ty, target, idx, text: label);
                    ty += lb.Height + t.Space(1);
                }
                TextColumnNoLabel(b, items[i], idx, target, x, ty, w, rowH);
            }
        }
        b.CentreFrom(first, top, c.Bottom, 0.42f);
    }

    static void TextColumnNoLabel(SceneBuilder b, SequenceItem item, StaggerIndex idx, AnimationTarget target, float x, float y, float w, float h)
    {
        var t = b.T;
        var tb = b.Measure(item.Title, SlideStyles.CardTitle(t, 1.1f), w, role: "item title");
        b.TextAt("card-title", item.Source, tb, x, y, target, idx, text: item.Title);
        if (!string.IsNullOrEmpty(item.Body))
        {
            var bb = b.Measure(item.Body, SlideStyles.CardBody(t, 0.95f) with { MaxLines = 3 }, w, Math.Max(10, h - tb.Height), role: "item body");
            b.TextAt("card-body", item.Source, bb, x, y + tb.Height + t.Space(1), target, idx, text: item.Body);
        }
    }

    public static void Grid(SceneBuilder b)
    {
        var t = b.T;
        var c = b.Content;
        var top = Header(b, c);
        var items = Items(b, 6);
        if (items.Count == 0) return;
        var cols = t.IsPortrait ? (items.Count <= 3 ? 1 : 2) : items.Count switch { 1 => 1, 2 or 4 => 2, _ => 3 };
        var rows = (int)Math.Ceiling(items.Count / (double)cols);
        var gap = t.Space(3);
        var area = new SKRect(c.Left, top, c.Right, c.Bottom);
        var w = (area.Width - gap * (cols - 1)) / cols;
        var pad0 = t.Space(4.5f);
        var badge0 = 72f * t.Unit;
        var needed = items.Max(it => pad0 * 2 + badge0 + t.Space(3)
            + b.Measure(it.Title, SlideStyles.CardTitle(t), w - pad0 * 2).Height + t.Space(1)
            + (string.IsNullOrEmpty(it.Body) ? 0 : b.Measure(it.Body, SlideStyles.CardBody(t), w - pad0 * 2).Height));
        var h = Math.Min((area.Height - gap * (rows - 1)) / rows, Math.Max(needed, 240f * t.Unit));
        var first = b.Scene.Nodes.Count;
        for (var i = 0; i < items.Count; i++)
        {
            var r = i / cols;
            var col = i % cols;
            var rect = SKRect.Create(area.Left + col * (w + gap), area.Top + r * (h + gap), w, h);
            var idx = new StaggerIndex(Item: i);
            var target = SceneBuilder.Target("card", items[i].Source, "tile", "tiles");
            b.Add(SlideNodeKind.Card, rect, target, items[i].Source, idx, z: 5, color: t.Surface, color2: t.Accent, radius: t.Radius);
            var pad = t.Space(4.5f);
            var inner = rect;
            inner.Inflate(-pad, -pad);
            var y = inner.Top;
            var badge = badge0;
            var iconEl = items[i].Source.Child("icon") ?? new SlideElement { Verb = "icon", Icon = items[i].Icon ?? Assets.SlideIcons.Fallback };
            SharedParts.IconBadge(b, iconEl, SKRect.Create(inner.Left, y, badge, badge), target, idx);
            y += badge + t.Space(3);
            var tb = b.Measure(items[i].Title, SlideStyles.CardTitle(t), inner.Width, role: "tile title");
            b.TextAt("card-title", items[i].Source, tb, inner.Left, y, target, idx, text: items[i].Title);
            y += tb.Height + t.Space(1);
            if (!string.IsNullOrEmpty(items[i].Body))
            {
                var bb = b.Measure(items[i].Body!, SlideStyles.CardBody(t), inner.Width, Math.Max(10, inner.Bottom - y), role: "tile body");
                b.TextAt("card-body", items[i].Source, bb, inner.Left, y, target, idx, text: items[i].Body);
            }
        }
        b.CentreFrom(first, area.Top, area.Bottom, 0.4f);
    }
}
