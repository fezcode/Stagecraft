using SkiaSharp;
using Stagecraft.Slides.Animations;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Text;
using Stagecraft.Slides.Theming;

namespace Stagecraft.Slides.Rendering;

/// <summary>A block in a vertical stack: its height, the gap after it, and how to place it at a y.</summary>
readonly record struct StackItem(float Height, float GapAfter, Action<float> Place);

/// <summary>Helpers shared by the layouts: measured text nodes, element lookup, vertical stacks.</summary>
sealed class SceneBuilder
{
    public SceneBuilder(SlideScene scene) => Scene = scene;

    public SlideScene Scene { get; }
    public SlideTheme T => Scene.Theme;
    public SlideDefinition Slide => Scene.Slide;
    public List<string> Warnings => Scene.Warnings;
    public SKRect Bounds => Scene.Bounds;

    /// <summary>Content area: bounds minus the theme margin (smaller inside overlay cards).</summary>
    public SKRect Content
    {
        get
        {
            var r = Bounds;
            var mx = Slide.IsOverlay ? T.Space(5) : T.Margin;
            var my = Slide.IsOverlay ? T.Space(4) : (T.IsPortrait ? T.Space(14) : T.Space(11));
            r.Inflate(-mx, -my);
            return r;
        }
    }

    public SlideElement? First(string verb) => Slide.FirstElement(verb);

    public IEnumerable<SlideElement> All(string verb) => Slide.ElementsOf(verb).Where(e => e.Placement?.HasPosition != true);

    public static AnimationTarget Target(string role, SlideElement? el, params string[] names) =>
        new(role, [role, .. names, .. el is null ? [] : new[] { el.Verb }], el?.Id);

    public SlideTextBlock Measure(string text, SlideTextStyle style, float maxWidth, float maxHeight = float.PositiveInfinity, string? role = null) =>
        SlideTextLayout.Layout(text, style, maxWidth, maxHeight, Warnings, $"slide {Slide.Layout} {role ?? "text"}");

    /// <summary>Adds an already measured text block with its top-left at (x, y).</summary>
    public SlideNode TextAt(string role, SlideElement? el, SlideTextBlock block, float x, float y, AnimationTarget? target = null,
        StaggerIndex index = default, int z = 20, string? text = null)
    {
        var node = new SlideNode
        {
            Kind = SlideNodeKind.Text,
            Rect = SKRect.Create(x, y, block.BoxWidth, block.Height),
            Target = target ?? Target(role, el),
            Index = index,
            Element = el,
            Text = text ?? el?.Text ?? "",
            Style = block.Style,
            Block = block,
            Color = block.Style.Color,
            Z = z,
            Rotate = el?.Placement?.RotateDegrees ?? 0,
        };
        Scene.Add(node);
        return node;
    }

    public SlideNode Add(SlideNodeKind kind, SKRect rect, AnimationTarget target, SlideElement? el = null, StaggerIndex index = default,
        int z = 10, SKColor? color = null, SKColor? color2 = null, float radius = 0, string? icon = null, object? data = null,
        string text = "", float stroke = 0)
    {
        var node = new SlideNode
        {
            Kind = kind,
            Rect = rect,
            Target = target,
            Element = el,
            Index = index,
            Z = z,
            Color = color ?? T.Ink,
            Color2 = color2,
            Radius = radius,
            Icon = icon,
            Data = data,
            Text = text,
            StrokeWidth = stroke,
            Rotate = el?.Placement?.RotateDegrees ?? 0,
        };
        Scene.Add(node);
        return node;
    }

    /// <summary>Places items top to bottom, centred in [top, bottom] with an optical bias (0.5 = centre, lower = higher).</summary>
    public static void Stack(IReadOnlyList<StackItem> items, float top, float bottom, float bias = 0.47f)
    {
        if (items.Count == 0) return;
        var total = items.Sum(i => i.Height) + items.Take(items.Count - 1).Sum(i => i.GapAfter);
        var y = top + Math.Max(0, (bottom - top - total) * bias);
        foreach (var item in items)
        {
            item.Place(y);
            y += item.Height + item.GapAfter;
        }
    }

    /// <summary>Moves every node added since <paramref name="firstNode"/> so their bounding box is centred in [top, bottom].</summary>
    public void CentreFrom(int firstNode, float top, float bottom, float bias = 0.45f)
    {
        if (firstNode >= Scene.Nodes.Count) return;
        var nodes = Scene.Nodes.Skip(firstNode).ToList();
        var minY = nodes.Min(n => n.Rect.Top);
        var maxY = nodes.Max(n => n.Rect.Bottom);
        var dy = top + Math.Max(0, (bottom - top - (maxY - minY)) * bias) - minY;
        foreach (var n in nodes)
        {
            var r = n.Rect;
            r.Offset(0, dy);
            n.Rect = r;
        }
    }

    /// <summary>A kicker pill (uppercase label on a soft accent capsule) measured for width <paramref name="maxWidth"/>.</summary>
    public (float Width, float Height, Action<float, float> Place) KickerPill(SlideElement el, float maxWidth, int z = 20)
    {
        var style = SlideStyles.Kicker(T);
        var block = Measure(el.Text, style with { Align = SlideTextAlign.Left }, maxWidth - T.Space(4), role: "kicker");
        var padX = T.Space(2.25f);
        var padY = T.Space(1.1f);
        var w = block.MaxLineWidth + padX * 2;
        var h = block.Height + padY * 2;
        return (w, h, (x, y) =>
        {
            var target = Target("kicker", el);
            Add(SlideNodeKind.Pill, SKRect.Create(x, y, w, h), target, el, z: z - 1, color: T.Accent, radius: h / 2f);
            var tight = block with { BoxWidth = block.MaxLineWidth };
            TextAt("kicker", el, tight, x + padX, y + padY, target, z: z);
        });
    }

    /// <summary>Lays out an element with free placement (<c>at (x%, y%) size (w%, h%) align …</c>) relative to <see cref="Bounds"/>.</summary>
    public SKRect PlacedRect(SlidePlacement p, float defaultW, float defaultH)
    {
        var w = p.WidthPercent is { } wp ? (float)(wp / 100.0) * Bounds.Width : defaultW;
        var h = p.HeightPercent is { } hp ? (float)(hp / 100.0) * Bounds.Height : defaultH;
        var x = Bounds.Left + (float)((p.XPercent ?? 50) / 100.0) * Bounds.Width;
        var y = Bounds.Top + (float)((p.YPercent ?? 50) / 100.0) * Bounds.Height;
        var ax = p.Align.Contains("left", StringComparison.Ordinal) ? 0f : p.Align.Contains("right", StringComparison.Ordinal) ? 1f : 0.5f;
        var ay = p.Align.Contains("top", StringComparison.Ordinal) ? 0f : p.Align.Contains("bottom", StringComparison.Ordinal) ? 1f : 0.5f;
        return SKRect.Create(x - w * ax, y - h * ay, w, h);
    }
}
