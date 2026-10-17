using SkiaSharp;
using Stagecraft.Slides.Model;

namespace Stagecraft.Slides.Rendering.Layouts;

/// <summary><c>feature</c>: icon, title, bullets/body, chips, media on the right (or below on tall canvases).</summary>
static class FeatureLayout
{
    public static SlideElement? MediaOf(SceneBuilder b) =>
        b.All("media").FirstOrDefault() ?? b.All("image").FirstOrDefault() ?? b.All("video").FirstOrDefault();

    public static void Build(SceneBuilder b)
    {
        if (b.Slide.IsOverlay)
        {
            Overlay(b);
            return;
        }

        var t = b.T;
        var c = b.Content;
        var media = MediaOf(b);
        var tall = t.IsPortrait || t.IsSquare;

        float colX = c.Left, colW;
        SKRect? mediaRect = null;
        if (media is not null && !tall)
        {
            colW = c.Width * 0.42f;
            var mx = c.Left + c.Width * 0.48f;
            mediaRect = new SKRect(mx, c.Top, c.Right, c.Bottom);
        }
        else
        {
            colW = media is null ? Math.Min(c.Width * (tall ? 1f : 0.6f), 1120f * t.Unit) : c.Width;
        }

        var items = Column(b, colX, colW, tall ? 0.82f : 1f);
        if (media is not null && tall)
        {
            var h = c.Height * 0.36f;
            items.Add(new StackItem(h, 0, y => AddMedia(b, media, SKRect.Create(c.Left, y, c.Width, h))));
        }
        SceneBuilder.Stack(items, c.Top, c.Bottom, 0.5f);

        if (mediaRect is { } mr)
        {
            AddMedia(b, media!, mr);
        }
        else if (media is null && !tall && b.First("icon") is { } icon)
        {
            // A large, faint echo of the feature icon gives the empty half of the canvas a designed weight.
            var s = Math.Min(c.Height * 0.86f, c.Width * 0.34f);
            var rect = SKRect.Create(c.Right - s, c.MidY - s / 2f, s, s);
            b.Add(SlideNodeKind.Glyph, rect, SceneBuilder.Target("decor", icon, "icon"), icon, z: 2, color: t.Accent, color2: t.Accent2,
                icon: icon.Icon ?? Assets.SlideIcons.Fallback);
        }
    }

    static List<StackItem> Column(SceneBuilder b, float x, float w, float scale)
    {
        var t = b.T;
        var items = new List<StackItem>();
        if (b.First("icon") is { } icon)
        {
            var s = 104f * t.Unit * scale;
            items.Add(new StackItem(s, t.Space(5), y => SharedParts.IconBadge(b, icon, SKRect.Create(x, y, s, s))));
        }
        if (b.First("kicker") is { } kicker)
        {
            var block = b.Measure(kicker.Text, SlideStyles.Kicker(t), w, role: "kicker");
            items.Add(new StackItem(block.Height, t.Space(2), y => b.TextAt("kicker", kicker, block, x, y)));
        }
        if (b.First("title") is { } title)
        {
            var block = b.Measure(title.Text, SlideStyles.Title(t, 1.25f * scale), w, t.Height * 0.4f, "title");
            items.Add(new StackItem(block.Height, t.Space(3.5f), y => b.TextAt("title", title, block, x, y)));
        }
        if ((b.First("subtitle") ?? b.First("body")) is { } sub)
        {
            var block = b.Measure(sub.Text, SlideStyles.Subtitle(t, 0.9f * scale) with { Balance = false }, w, role: "subtitle");
            items.Add(new StackItem(block.Height, t.Space(4), y => b.TextAt(sub.Verb, sub, block, x, y)));
        }
        if (b.First("bullets") is { } bullets)
        {
            SharedParts.Bullets(b, items, bullets, x, w, scale);
        }
        SharedParts.ChipRow(b, items, SKRect.Create(x, 0, w, 0), centred: false, left: x, maxWidth: w);
        return items;
    }

    public static void AddMedia(SceneBuilder b, SlideElement media, SKRect rect, int item = 0, string align = "center")
    {
        b.Add(SlideNodeKind.Media, rect, SceneBuilder.Target("media", media, "image", "video", "screenshot"), media,
            new Animations.StaggerIndex(Item: item), z: 12, radius: (media.Media?.Rounded ?? 16f) * b.T.Unit, data: media, text: align);
    }

    /// <summary>Overlay card over live footage: badge on the left, text in the middle, chips on the right.</summary>
    public static void Overlay(SceneBuilder b)
    {
        var t = b.T;
        var c = b.Content;
        var x = c.Left;
        if (b.First("icon") is { } icon)
        {
            var s = Math.Min(c.Height * 0.7f, 112f * t.Unit);
            SharedParts.IconBadge(b, icon, SKRect.Create(x, c.MidY - s / 2f, s, s));
            x += s + t.Space(3.5f);
        }

        var chips = b.All("chip").ToList();
        var chipW = chips.Sum(ch => ChipPainter.Measure(ch, t).Width + t.Space(2));
        var textW = Math.Max(c.Width * 0.3f, c.Right - x - chipW - (chips.Count > 0 ? t.Space(3) : 0));
        var items = new List<StackItem>();
        if (b.First("kicker") is { } kicker)
        {
            var block = b.Measure(kicker.Text, SlideStyles.Kicker(t), textW, role: "kicker");
            items.Add(new StackItem(block.Height, t.Space(1.25f), y => b.TextAt("kicker", kicker, block, x, y)));
        }
        if (b.First("title") is { } title)
        {
            var style = SlideStyles.Title(t, t.IsPortrait ? 0.7f : 0.9f) with { MaxLines = 2, Balance = false };
            var block = b.Measure(title.Text, style, textW, c.Height * 0.7f, "title");
            items.Add(new StackItem(block.Height, t.Space(1.5f), y => b.TextAt("title", title, block, x, y)));
        }
        if ((b.First("subtitle") ?? b.First("body")) is { } sub)
        {
            var block = b.Measure(sub.Text, SlideStyles.Body(t, 0.9f) with { Color = t.Muted, MaxLines = 2 }, textW, role: "subtitle");
            items.Add(new StackItem(block.Height, t.Space(1.5f), y => b.TextAt(sub.Verb, sub, block, x, y)));
        }
        if (b.First("bullets") is { } bullets)
        {
            var line = string.Join("   ·   ", bullets.Items);
            var block = b.Measure(line, SlideStyles.Body(t, 0.86f) with { Color = t.Muted, MaxLines = 2 }, textW, role: "bullets");
            items.Add(new StackItem(block.Height, 0, y => b.TextAt("bullet", bullets, block, x, y, SceneBuilder.Target("bullet", bullets, "bullets"), text: line)));
        }
        SceneBuilder.Stack(items, c.Top, c.Bottom, 0.5f);

        var cx = c.Right;
        for (var i = chips.Count - 1; i >= 0; i--)
        {
            var size = ChipPainter.Measure(chips[i], t);
            cx -= size.Width;
            b.Add(SlideNodeKind.Chip, SKRect.Create(cx, c.MidY - size.Height / 2f, size.Width, size.Height),
                SceneBuilder.Target("chip", chips[i]), chips[i], new Animations.StaggerIndex(Item: i), z: 20, data: chips[i]);
            cx -= t.Space(2);
        }
    }
}
