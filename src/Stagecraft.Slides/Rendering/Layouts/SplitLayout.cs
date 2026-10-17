using SkiaSharp;
using Stagecraft.Slides.Animations;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Text;

namespace Stagecraft.Slides.Rendering.Layouts;

/// <summary><c>split</c>: left and right (each a label plus media or text) with an animated divider between them.</summary>
static class SplitLayout
{
    public static void Build(SceneBuilder b)
    {
        var t = b.T;
        var c = b.Content;
        var top = c.Top;
        if (b.First("title") is { } title)
        {
            if (b.First("kicker") is { } kicker)
            {
                var kb = b.Measure(kicker.Text, SlideStyles.Kicker(t), c.Width, role: "kicker");
                b.TextAt("kicker", kicker, kb, c.Left, top);
                top += kb.Height + t.Space(1.5f);
            }
            var block = b.Measure(title.Text, SlideStyles.Title(t, 0.86f) with { MaxLines = 2 }, c.Width, role: "title");
            b.TextAt("title", title, block, c.Left, top);
            top += block.Height + t.Space(5);
        }

        var stacked = t.IsPortrait;
        var gap = stacked ? t.Space(10) : t.Space(12);
        var area = new SKRect(c.Left, top, c.Right, c.Bottom);
        SKRect leftRect, rightRect;
        if (stacked)
        {
            var h = (area.Height - gap) / 2f;
            leftRect = SKRect.Create(area.Left, area.Top, area.Width, h);
            rightRect = SKRect.Create(area.Left, area.Bottom - h, area.Width, h);
        }
        else
        {
            var w = (area.Width - gap) / 2f;
            leftRect = SKRect.Create(area.Left, area.Top, w, area.Height);
            rightRect = SKRect.Create(area.Right - w, area.Top, w, area.Height);
        }

        Side(b, b.First("left"), leftRect, 0, accent: false);
        Side(b, b.First("right"), rightRect, 1, accent: true);

        var divider = b.First("divider");
        var target = SceneBuilder.Target("divider", divider);
        var badge = 64f * t.Unit;
        var stroke = 2f * t.Unit;
        if (stacked)
        {
            var y = (leftRect.Bottom + rightRect.Top) / 2f;
            b.Add(SlideNodeKind.Line, new SKRect(area.Left, y - stroke / 2, area.Right, y + stroke / 2), target, divider, z: 8,
                color: t.Accent, color2: t.Accent2, radius: stroke);
            b.Add(SlideNodeKind.IconBadge, SKRect.Create(area.MidX - badge / 2, y - badge / 2, badge, badge), target, divider, z: 9,
                color: t.Accent, color2: t.Accent2, radius: badge / 2, icon: "lucide:arrow-down");
        }
        else
        {
            var x = (leftRect.Right + rightRect.Left) / 2f;
            var lineBottom = Math.Min(area.Bottom, area.Top + t.Space(7) + leftRect.Width / 1.6f + t.Space(4));
            b.Add(SlideNodeKind.Line, new SKRect(x - stroke / 2, area.Top, x + stroke / 2, lineBottom), target, divider, z: 8,
                color: t.Accent, color2: t.Accent2, radius: stroke);
            var badgeY = (area.Top + lineBottom) / 2f;
            b.Add(SlideNodeKind.IconBadge, SKRect.Create(x - badge / 2, badgeY - badge / 2, badge, badge), target, divider, z: 9,
                color: t.Accent, color2: t.Accent2, radius: badge / 2, icon: "lucide:arrow-right");
        }
    }

    static void Side(SceneBuilder b, SlideElement? side, SKRect rect, int index, bool accent)
    {
        if (side is null) return;
        var t = b.T;
        var idx = new StaggerIndex(Item: index);
        var target = SceneBuilder.Target(side.Verb, side, "side", "card");
        var y = rect.Top;
        var label = side.Child("label")?.Text ?? side.Label;
        if (!string.IsNullOrEmpty(label))
        {
            var labelEl = side.Child("label") ?? new SlideElement { Verb = "label", Text = label };
            var style = SlideStyles.Label(t, accent ? t.AccentText : t.Muted);
            var block = b.Measure(label, style, rect.Width, role: "label");
            var padX = t.Space(2);
            var padY = t.Space(1);
            var pill = SKRect.Create(rect.Left, y, block.MaxLineWidth + padX * 2, block.Height + padY * 2);
            var labelTarget = SceneBuilder.Target("label", labelEl, side.Verb, "labels");
            b.Add(SlideNodeKind.Pill, pill, labelTarget, labelEl, idx, z: 19, color: accent ? t.Accent : t.Muted, radius: pill.Height / 2);
            b.TextAt("label", labelEl, block with { BoxWidth = block.MaxLineWidth }, pill.Left + padX, pill.Top + padY, labelTarget, idx);
            y = pill.Bottom + t.Space(3);
        }

        var body = new SKRect(rect.Left, y, rect.Right, rect.Bottom);
        var media = side.Child("media") ?? side.Child("image") ?? side.Child("video");
        if (media is not null)
        {
            FeatureLayout.AddMedia(b, media, body, index, "top");
            return;
        }

        // A text side: a card with title and body.
        b.Add(SlideNodeKind.Card, body, target, side, idx, z: 5, color: t.Surface, radius: t.Radius);
        var inner = body;
        inner.Inflate(-t.Space(5), -t.Space(5));
        var items = new List<StackItem>();
        if ((side.Child("title") ?? side.Child("text")) is { } title)
        {
            var block = b.Measure(title.Text, SlideStyles.Title(t, 0.72f), inner.Width, role: "side title");
            items.Add(new StackItem(block.Height, t.Space(2), yy => b.TextAt("side-title", title, block, inner.Left, yy, target, idx)));
        }
        if ((side.Child("body") ?? side.Child("subtitle")) is { } bodyEl)
        {
            var block = b.Measure(bodyEl.Text, SlideStyles.Body(t) with { Color = t.Muted, Align = SlideTextAlign.Left }, inner.Width, role: "side body");
            items.Add(new StackItem(block.Height, t.Space(2), yy => b.TextAt("side-body", bodyEl, block, inner.Left, yy, target, idx)));
        }
        if (side.Child("bullets") is { } bullets) SharedParts.Bullets(b, items, bullets, inner.Left, inner.Width, 0.9f);
        SceneBuilder.Stack(items, inner.Top, inner.Bottom, 0.5f);
    }
}
