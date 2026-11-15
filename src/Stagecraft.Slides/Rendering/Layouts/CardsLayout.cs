using SkiaSharp;
using Stagecraft.Slides.Animations;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Text;

namespace Stagecraft.Slides.Rendering.Layouts;

/// <summary>
/// <c>cards</c>: keynote-style key-point cards. Two to four big cards sit in one row (stacked on portrait canvases), each
/// with an icon badge, an optional label, a large headline and one supporting line, all centred. Cards use the
/// <c>keycard</c> role, so by default they swoop in one after another; <c>animate cards …</c> still targets them.
/// Items come from <c>group { icon … title … body … label … }</c>, or from bullets written as "Title — body".
/// </summary>
static class CardsLayout
{
    public const int MaxCards = 4;

    public static void Build(SceneBuilder b)
    {
        var t = b.T;
        var c = b.Content;
        var hasHeader = b.First("title") is not null || b.First("kicker") is not null || b.First("subtitle") is not null;
        var top = hasHeader ? SequenceLayouts.Header(b, c, centred: true) : c.Top;
        var items = SequenceLayouts.Items(b, MaxCards);
        if (items.Count == 0)
        {
            b.Warnings.Add("slide cards: no cards; add `group { icon … title … body … }` blocks or bullets.");
            return;
        }

        var area = new SKRect(c.Left, top, c.Right, c.Bottom);
        var gap = t.Space(3.5f);
        var portrait = t.IsPortrait;
        var first = b.Scene.Nodes.Count;
        if (!portrait)
        {
            var w = (area.Width - gap * (items.Count - 1)) / items.Count;
            var h = Math.Min(area.Height, Math.Max(CardHeight(b, items, w), 300f * t.Unit));
            for (var i = 0; i < items.Count; i++)
            {
                Card(b, items[i], i, SKRect.Create(area.Left + i * (w + gap), area.Top, w, h), vertical: true);
            }
        }
        else
        {
            var h = (area.Height - gap * (items.Count - 1)) / items.Count;
            h = Math.Min(h, 420f * t.Unit);
            for (var i = 0; i < items.Count; i++)
            {
                Card(b, items[i], i, SKRect.Create(area.Left, area.Top + i * (h + gap), area.Width, h), vertical: false);
            }
        }
        b.CentreFrom(first, area.Top, area.Bottom, hasHeader ? 0.42f : 0.5f);
    }

    static float Pad(SceneBuilder b) => b.T.Space(5);
    static float Badge(SceneBuilder b) => 96f * b.T.Unit;
    static SlideTextStyle Headline(SceneBuilder b, SlideTextAlign align) =>
        SlideStyles.CardTitle(b.T, 1.38f) with { Weight = 700, MaxLines = 2, Align = align, Balance = true };
    static SlideTextStyle Line(SceneBuilder b, SlideTextAlign align) =>
        SlideStyles.CardBody(b.T, 1.04f) with { MaxLines = 3, Align = align };

    /// <summary>The tallest card's natural height, so every card in the row is the same size.</summary>
    static float CardHeight(SceneBuilder b, List<SequenceItem> items, float w)
    {
        var t = b.T;
        var inner = w - Pad(b) * 2;
        return items.Max(it =>
        {
            var h = Pad(b) * 2 + Badge(b) + t.Space(4);
            if (it.Label is { } label) h += b.Measure(label, SlideStyles.Label(t, t.AccentText), inner).Height + t.Space(1.5f);
            h += b.Measure(it.Title, Headline(b, SlideTextAlign.Center), inner).Height;
            if (!string.IsNullOrEmpty(it.Body)) h += t.Space(1.5f) + b.Measure(it.Body, Line(b, SlideTextAlign.Center), inner).Height;
            return h;
        });
    }

    static void Card(SceneBuilder b, SequenceItem item, int i, SKRect rect, bool vertical)
    {
        var t = b.T;
        var idx = new StaggerIndex(Item: i);
        var target = SceneBuilder.Target("keycard", item.Source, "card", "cards", "keycards", "tile");
        b.Add(SlideNodeKind.Card, rect, target, item.Source, idx, z: 5, color: t.Surface, color2: i % 2 == 0 ? t.Accent : t.Accent2,
            radius: t.Radius * 1.4f);

        var pad = Pad(b);
        var inner = rect;
        inner.Inflate(-pad, -pad);
        var badge = vertical ? Badge(b) : Math.Min(Badge(b), inner.Height);
        var iconEl = item.Source.Child("icon") ?? new SlideElement { Verb = "icon", Icon = item.Icon ?? Assets.SlideIcons.Fallback };

        float x, y, w;
        SlideTextAlign align;
        if (vertical)
        {
            SharedParts.IconBadge(b, iconEl, SKRect.Create(inner.MidX - badge / 2, inner.Top, badge, badge), target, idx);
            (x, y, w, align) = (inner.Left, inner.Top + badge + t.Space(4), inner.Width, SlideTextAlign.Center);
        }
        else
        {
            SharedParts.IconBadge(b, iconEl, SKRect.Create(inner.Left, inner.MidY - badge / 2, badge, badge), target, idx);
            var textX = inner.Left + badge + t.Space(4);
            (x, w, align) = (textX, inner.Right - textX, SlideTextAlign.Left);
            y = inner.Top;
        }

        var blocks = new List<(string Slot, SlideTextBlock Block, string Text, float Gap)>();
        if (item.Label is { } label)
        {
            blocks.Add(("card-label", b.Measure(label, SlideStyles.Label(t, t.AccentText) with { Align = align }, w, role: "card label"), label, t.Space(1.5f)));
        }
        blocks.Add(("card-title", b.Measure(item.Title, Headline(b, align), w, role: "card headline"), item.Title, t.Space(1.5f)));
        if (!string.IsNullOrEmpty(item.Body))
        {
            blocks.Add(("card-body", b.Measure(item.Body, Line(b, align), w, role: "card line"), item.Body, 0));
        }
        if (!vertical)
        {
            // Beside the badge, the text block is centred on the card's height.
            var total = blocks.Sum(bl => bl.Block.Height + bl.Gap);
            y = inner.MidY - total / 2;
        }
        foreach (var (slot, block, text, gapAfter) in blocks)
        {
            b.TextAt(slot, item.Source, block, x, y, target, idx, text: text);
            y += block.Height + gapAfter;
        }
    }
}
