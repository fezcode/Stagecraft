using SkiaSharp;
using Stagecraft.Slides.Animations;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Text;

namespace Stagecraft.Slides.Rendering.Layouts;

/// <summary>
/// Free placement (<c>at (x%, y%) size (w%, h%) align … rotate … z …</c>) for elements on any layout, and the
/// <c>blank</c> layout, where unplaced elements stack in the centre.
/// </summary>
static class FreeLayout
{
    public static void Blank(SceneBuilder b)
    {
        var t = b.T;
        var c = b.Content;
        var items = new List<StackItem>();
        var i = 0;
        foreach (var el in b.Slide.Elements.Where(e => e.Placement?.HasPosition != true))
        {
            var index = i++;
            var h = DefaultHeight(b, el, c.Width);
            items.Add(new StackItem(h, t.Space(3), y => Place(b, el, SKRect.Create(c.Left, y, c.Width, h), index, centred: true)));
        }
        SceneBuilder.Stack(items, c.Top, c.Bottom, 0.47f);
    }

    /// <summary>Places every element that has an explicit position (on any layout).</summary>
    public static void PlaceFree(SceneBuilder b)
    {
        var i = 0;
        foreach (var el in b.Slide.Elements.Where(e => e.Placement?.HasPosition == true))
        {
            var p = el.Placement!;
            var rect = b.PlacedRect(p, b.Bounds.Width * 0.4f, DefaultHeight(b, el, b.Bounds.Width * 0.4f));
            Place(b, el, rect, i++, centred: p.Align is "center" or "top" or "bottom");
        }
    }

    static float DefaultHeight(SceneBuilder b, SlideElement el, float width)
    {
        var t = b.T;
        return el.Verb switch
        {
            "shape" => 160f * t.Unit,
            "image" or "media" or "video" => Math.Min(width * 9f / 16f, b.Content.Height * 0.6f),
            "icon" or "logo" => 120f * t.Unit,
            "qr" => 280f * t.Unit,
            "chip" => ChipPainter.Measure(el, t).Height,
            "group" => 260f * t.Unit,
            "stat" => 200f * t.Unit,
            _ => b.Measure(el.Text, StyleFor(b, el, true), width).Height,
        };
    }

    static SlideTextStyle StyleFor(SceneBuilder b, SlideElement el, bool centred)
    {
        var t = b.T;
        var style = el.SizeRole is not null ? SlideStyles.ForRole(t, el.SizeRole) : el.Verb switch
        {
            "title" => SlideStyles.Display(t, 0.8f),
            "kicker" => SlideStyles.Kicker(t),
            "subtitle" or "author" => SlideStyles.Subtitle(t),
            "quote" => SlideStyles.Quote(t),
            _ => SlideStyles.Body(t),
        };
        if (el.Color is { } color) style = style with { Color = t.Resolve(color, style.Color) };
        var align = el.Placement?.Align switch
        {
            { } a when a.Contains("left", StringComparison.Ordinal) => SlideTextAlign.Left,
            { } a when a.Contains("right", StringComparison.Ordinal) => SlideTextAlign.Right,
            _ => centred ? SlideTextAlign.Center : SlideTextAlign.Left,
        };
        return style with { Align = align };
    }

    static void Place(SceneBuilder b, SlideElement el, SKRect rect, int index, bool centred)
    {
        var t = b.T;
        var z = 20 + (el.Placement?.Z ?? 0);
        var idx = new StaggerIndex(Item: index);
        var target = SceneBuilder.Target(el.Verb == "text" ? "body" : el.Verb, el);
        switch (el.Verb)
        {
            case "shape":
                b.Add(SlideNodeKind.Shape, rect, target, el, idx, z, t.Resolve(el.FillColor, el.StrokeColor is null ? t.Accent : SKColors.Transparent),
                    t.Resolve(el.StrokeColor, SKColors.Transparent), radius: t.RadiusSmall, data: el, stroke: el.StrokeWidth * t.Unit);
                return;
            case "image" or "media" or "video":
                FeatureLayout.AddMedia(b, el, rect, index);
                return;
            case "icon":
            {
                var s = Math.Min(rect.Width, rect.Height);
                b.Add(SlideNodeKind.Icon, SKRect.Create(rect.MidX - s / 2, rect.MidY - s / 2, s, s), target, el, idx, z,
                    t.Resolve(el.Color, t.AccentText), t.Accent2, icon: el.Icon ?? Assets.SlideIcons.Fallback);
                return;
            }
            case "logo":
                b.Add(SlideNodeKind.Logo, rect, target, el, idx, z, text: el.Text);
                return;
            case "qr":
            {
                var s = Math.Min(rect.Width, rect.Height);
                b.Add(SlideNodeKind.Qr, SKRect.Create(rect.MidX - s / 2, rect.MidY - s / 2, s, s), target, el, idx, z, text: el.Text);
                return;
            }
            case "chip":
            {
                var size = ChipPainter.Measure(el, t);
                var x = centred ? rect.MidX - size.Width / 2 : rect.Left;
                b.Add(SlideNodeKind.Chip, SKRect.Create(x, rect.MidY - size.Height / 2, size.Width, size.Height), target, el, idx, z, data: el);
                return;
            }
            case "group":
                Group(b, el, rect, idx, z);
                return;
            case "stat":
            {
                var style = SlideStyles.StatNumber(t, 0.8f);
                var block = b.Measure(el.Text, style, rect.Width, role: "stat");
                b.Scene.Add(new SlideNode
                {
                    Kind = SlideNodeKind.Text, Rect = SKRect.Create(rect.Left, rect.Top, rect.Width, block.Height), Target = SceneBuilder.Target("stat", el, "stats"),
                    Index = idx, Element = el, Text = el.Text, Style = style, Block = block, Color = t.Ink, Color2 = t.AccentText, Z = z,
                    Data = new CountUpData(el.Text, el.CountFrom ?? 0),
                });
                return;
            }
            default:
            {
                if (string.IsNullOrEmpty(el.Text)) return;
                var block = b.Measure(el.Text, StyleFor(b, el, centred), rect.Width, float.PositiveInfinity, el.Verb);
                var y = el.Placement?.HasPosition == true ? rect.MidY - block.Height / 2 : rect.Top;
                if (el.Placement?.Align.Contains("top", StringComparison.Ordinal) == true) y = rect.Top;
                b.TextAt(el.Verb, el, block, rect.Left, y, target, idx, z);
                return;
            }
        }
    }

    /// <summary>A group: a card with its children (icon, title, body…) stacked inside.</summary>
    static void Group(SceneBuilder b, SlideElement group, SKRect rect, StaggerIndex idx, int z)
    {
        var t = b.T;
        var target = SceneBuilder.Target("card", group, "group");
        if (!group.HasFlag("none")) b.Add(SlideNodeKind.Card, rect, target, group, idx, z - 1, t.Surface, radius: t.Radius);
        var inner = rect;
        inner.Inflate(-t.Space(4), -t.Space(4));
        var items = new List<StackItem>();
        foreach (var child in group.Children)
        {
            switch (child.Verb)
            {
                case "icon":
                {
                    var s = 64f * t.Unit;
                    items.Add(new StackItem(s, t.Space(2.5f), y => SharedParts.IconBadge(b, child, SKRect.Create(inner.Left, y, s, s), target, idx)));
                    break;
                }
                case "title" or "kicker" or "body" or "subtitle" or "text" or "label":
                {
                    var style = child.Verb switch
                    {
                        "title" => SlideStyles.CardTitle(t),
                        "kicker" or "label" => SlideStyles.Label(t, t.AccentText),
                        _ => SlideStyles.CardBody(t),
                    };
                    var block = b.Measure(child.Text, style, inner.Width, role: "group " + child.Verb);
                    items.Add(new StackItem(block.Height, t.Space(1.25f), y => b.TextAt("card-" + child.Verb, child, block, inner.Left, y, target, idx, z + 1)));
                    break;
                }
                case "bullets":
                    SharedParts.Bullets(b, items, child, inner.Left, inner.Width, 0.85f);
                    break;
            }
        }
        SceneBuilder.Stack(items, inner.Top, inner.Bottom, 0.5f);
    }
}
