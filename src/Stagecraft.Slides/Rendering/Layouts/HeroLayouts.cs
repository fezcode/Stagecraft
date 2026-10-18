using SkiaSharp;
using Stagecraft.Slides.Animations;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Text;

namespace Stagecraft.Slides.Rendering.Layouts;

/// <summary><c>hero</c> (centred launch title) and <c>title</c> (left-aligned section card).</summary>
static class HeroLayouts
{
    public static void Hero(SceneBuilder b)
    {
        var t = b.T;
        var c = b.Content;
        var scale = t.IsPortrait ? 0.8f : t.IsSquare ? 0.86f : 1f;
        var colW = Math.Min(c.Width, 1600f * t.Unit);
        var x0 = c.MidX - colW / 2f;
        var items = new List<StackItem>();

        if (b.First("logo") is { } logo)
        {
            var h = 96f * t.Unit;
            items.Add(new StackItem(h, t.Space(5), y => b.Add(SlideNodeKind.Logo, SKRect.Create(c.MidX - h * 2, y, h * 4, h),
                SceneBuilder.Target("logo", logo), logo, text: logo.Text)));
        }
        else if (b.First("icon") is { } icon)
        {
            var h = 104f * t.Unit;
            items.Add(new StackItem(h, t.Space(5), y => SharedParts.IconBadge(b, icon, SKRect.Create(c.MidX - h / 2, y, h, h))));
        }

        if (b.First("kicker") is { } kicker)
        {
            var pill = b.KickerPill(kicker, colW);
            items.Add(new StackItem(pill.Height, t.Space(4.5f), y => pill.Place(c.MidX - pill.Width / 2f, y)));
        }

        if (b.First("title") is { } title)
        {
            var block = b.Measure(title.Text, SlideStyles.Display(t, scale), colW, c.Height * 0.62f, "title");
            items.Add(new StackItem(block.Height, t.Space(4), y => b.TextAt("title", title, block, x0, y)));
        }

        if ((b.First("subtitle") ?? b.First("body")) is { } sub)
        {
            var w = Math.Min(colW, 1120f * t.Unit);
            var block = b.Measure(sub.Text, SlideStyles.Subtitle(t, scale > 0.9f ? 1f : 0.9f) with { Align = SlideTextAlign.Center }, w, role: "subtitle");
            items.Add(new StackItem(block.Height, t.Space(6), y => b.TextAt("subtitle", sub, block, c.MidX - w / 2f, y)));
        }

        SharedParts.ChipRow(b, items, c, centred: true);
        SceneBuilder.Stack(items, c.Top, c.Bottom, 0.46f);
    }

    public static void Title(SceneBuilder b)
    {
        var t = b.T;
        var c = b.Content;
        var scale = t.IsPortrait ? 0.62f : t.IsSquare ? 0.75f : 0.88f;
        var colW = Math.Min(c.Width, 1500f * t.Unit);
        var items = new List<StackItem>
        {
            new(6f * t.Unit, t.Space(4), y => b.Add(SlideNodeKind.Line, SKRect.Create(c.Left, y, 88f * t.Unit, 6f * t.Unit),
                SceneBuilder.Target("divider", null, "rule"), color: t.Accent, color2: t.Accent2, radius: 3f * t.Unit)),
        };

        if (b.First("kicker") is { } kicker)
        {
            var block = b.Measure(kicker.Text, SlideStyles.Kicker(t), colW, role: "kicker");
            items.Add(new StackItem(block.Height, t.Space(3), y => b.TextAt("kicker", kicker, block, c.Left, y)));
        }

        if (b.First("title") is { } title)
        {
            var style = SlideStyles.Display(t, scale) with { Align = SlideTextAlign.Left };
            var block = b.Measure(title.Text, style, colW, c.Height * 0.6f, "title");
            items.Add(new StackItem(block.Height, t.Space(4), y => b.TextAt("title", title, block, c.Left, y)));
        }

        if ((b.First("subtitle") ?? b.First("body")) is { } sub)
        {
            var w = Math.Min(colW, 1000f * t.Unit);
            var block = b.Measure(sub.Text, SlideStyles.Subtitle(t), w, role: "subtitle");
            items.Add(new StackItem(block.Height, t.Space(6), y => b.TextAt("subtitle", sub, block, c.Left, y)));
        }

        SharedParts.ChipRow(b, items, c, centred: false);
        SceneBuilder.Stack(items, c.Top, c.Bottom, 0.55f);
    }
}

/// <summary>Parts several layouts share: icon badges, chip rows, bullet lists, media frames.</summary>
static class SharedParts
{
    /// <summary>A rounded-square badge with a soft accent fill, hairline border and a gradient-tinted icon.</summary>
    public static void IconBadge(SceneBuilder b, SlideElement icon, SKRect rect, AnimationTarget? target = null, StaggerIndex index = default)
    {
        var tgt = target ?? SceneBuilder.Target("icon", icon);
        b.Add(SlideNodeKind.IconBadge, rect, tgt, icon, index, z: 15, color: b.T.Accent, color2: b.T.Accent2,
            radius: rect.Height * 0.28f, icon: icon.Icon ?? Assets.SlideIcons.Fallback);
    }

    /// <summary>Adds a row of key-chord chips (every <c>chip</c> element) to a stack.</summary>
    public static void ChipRow(SceneBuilder b, List<StackItem> items, SKRect content, bool centred, float? left = null, float? maxWidth = null)
    {
        var chips = b.All("chip").ToList();
        if (chips.Count == 0) return;
        var t = b.T;
        var measured = chips.Select(ch => (ch, size: ChipPainter.Measure(ch, t))).ToList();
        var gap = t.Space(2);
        var total = measured.Sum(m => m.size.Width) + gap * (measured.Count - 1);
        var h = measured.Max(m => m.size.Height);
        var x0 = centred ? content.MidX - total / 2f : left ?? content.Left;
        if (maxWidth is { } mw && total > mw) b.Warnings.Add($"slide {b.Slide.Layout}: chips are wider than their column.");
        items.Add(new StackItem(h, t.Space(4), y =>
        {
            var x = x0;
            for (var i = 0; i < measured.Count; i++)
            {
                var (ch, size) = measured[i];
                b.Add(SlideNodeKind.Chip, SKRect.Create(x, y, size.Width, size.Height), SceneBuilder.Target("chip", ch), ch,
                    new StaggerIndex(Item: i), z: 20, data: ch);
                x += size.Width + gap;
            }
        }));
    }

    /// <summary>A bullet list: accent check marks and wrapped body text, staggered as items.</summary>
    public static void Bullets(SceneBuilder b, List<StackItem> items, SlideElement bullets, float x, float width, float scale = 1f)
    {
        var t = b.T;
        var style = SlideStyles.Body(t, scale) with { Color = SlideTheme_Ink(b) };
        var marker = style.Size * 1.05f;
        var indent = marker + t.Space(2);
        for (var i = 0; i < bullets.Items.Count; i++)
        {
            var index = new StaggerIndex(Item: i);
            var item = bullets.Items[i];
            var block = b.Measure(item, style with { MaxLines = 3 }, width - indent, role: "bullet");
            var target = SceneBuilder.Target("bullet", bullets, "bullets");
            var last = i == bullets.Items.Count - 1;
            items.Add(new StackItem(block.Height, last ? t.Space(5) : t.Space(2), y =>
            {
                var firstLineMid = y + block.Lines[0].Baseline - style.Size * 0.36f;
                b.Add(SlideNodeKind.Icon, SKRect.Create(x, firstLineMid - marker / 2f, marker, marker), target, bullets, index,
                    color: t.AccentText, color2: t.Accent2, icon: "lucide:circle-check");
                b.TextAt("bullet", bullets, block, x + indent, y, target, index, text: item);
            }));
        }
    }

    static SkiaSharp.SKColor SlideTheme_Ink(SceneBuilder b) => Theming.SlideTheme.Mix(b.T.Ink, b.T.Muted, 0.18f);
}
