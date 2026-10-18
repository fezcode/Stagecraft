using SkiaSharp;
using Stagecraft.Slides.Animations;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Text;
using Stagecraft.Slides.Theming;

namespace Stagecraft.Slides.Rendering;

/// <summary>What a placed node draws.</summary>
public enum SlideNodeKind
{
    Text,
    Icon,
    IconBadge,
    Chip,
    Media,
    Qr,
    Logo,
    Card,
    Pill,
    Line,
    Dot,
    NumberBadge,
    Shape,
    Code,
    Avatar,
    Lottie,
    Glyph,
}

/// <summary>
/// One positioned, animatable piece of a slide. Layouts produce nodes; the painter draws them with the animation
/// state of their <see cref="Target"/>; morph matches them across slides by <see cref="MatchKey"/>.
/// </summary>
public sealed class SlideNode
{
    public required SlideNodeKind Kind { get; init; }
    public required SKRect Rect { get; set; }
    public required AnimationTarget Target { get; init; }
    public StaggerIndex Index { get; init; }
    public SlideElement? Element { get; init; }
    public string Text { get; init; } = "";
    public SlideTextStyle? Style { get; init; }
    public SlideTextBlock? Block { get; init; }

    /// <summary>Main colour (fill for shapes and cards, tint for icons).</summary>
    public SKColor Color { get; set; } = SKColors.White;

    /// <summary>Second colour for gradients (text fill, icon tint, card glow).</summary>
    public SKColor? Color2 { get; init; }

    public float Radius { get; init; }
    public float StrokeWidth { get; init; }
    public int Z { get; init; }
    public float Rotate { get; init; }
    public string? Icon { get; init; }

    /// <summary>Kind-specific data: chip key list, code lines, media spec, shape kind…</summary>
    public object? Data { get; init; }

    /// <summary>Explicit <c>id</c>, else role + text: how morph finds the same thing on the next slide.</summary>
    public string MatchKey => Element?.Id is { } id ? "id:" + id : $"{Target.Role}:{Text}:{Index.Item}";

    /// <summary>A shallow copy (morph tweaks colour and rect of the copy, never the laid-out node).</summary>
    public SlideNode Clone() => (SlideNode)MemberwiseClone();

    public override string ToString() => $"{Kind} {Target.Role} \"{Text}\" {Rect}";
}

/// <summary>A laid-out slide: its nodes, the area its background covers, and the warnings layout produced.</summary>
public sealed class SlideScene
{
    public required SlideDefinition Slide { get; init; }
    public required SlideTheme Theme { get; init; }

    /// <summary>The whole canvas, or the overlay card.</summary>
    public required SKRect Bounds { get; init; }

    public List<SlideNode> Nodes { get; } = [];
    public List<string> Warnings { get; init; } = [];

    public void Add(SlideNode node) => Nodes.Add(node);

    public IEnumerable<SlideNode> Of(string role) => Nodes.Where(n => n.Target.Role == role);
}

/// <summary>The slide type system (spec 04 §6): one place that decides how each role looks.</summary>
public static class SlideStyles
{
    public static SlideTextStyle Display(SlideTheme t, float scale = 1f) =>
        new(Render.Text.FontRole.Display, 800, t.Display * scale, t.Ink)
        {
            LineHeight = 1.02f, Tracking = -0.038f, Balance = true, MaxLines = 3, MinScale = 0.5f, Align = SlideTextAlign.Center,
        };

    public static SlideTextStyle Title(SlideTheme t, float scale = 1f) =>
        new(Render.Text.FontRole.Display, 700, t.Heading * scale, t.Ink)
        {
            LineHeight = 1.08f, Tracking = -0.028f, Balance = true, MaxLines = 3, MinScale = 0.55f,
        };

    public static SlideTextStyle Kicker(SlideTheme t) =>
        new(Render.Text.FontRole.Ui, 600, t.KickerSize, t.AccentText)
        {
            Tracking = 0.16f, Uppercase = true, MaxLines = 1, MinScale = 0.7f, LineHeight = 1.2f,
        };

    public static SlideTextStyle Subtitle(SlideTheme t, float scale = 1f) =>
        new(Render.Text.FontRole.Ui, 400, t.SubtitleSize * scale, t.Muted)
        {
            LineHeight = 1.42f, Tracking = -0.006f, Balance = true, MaxLines = 3, MinScale = 0.7f,
        };

    public static SlideTextStyle Body(SlideTheme t, float scale = 1f) =>
        new(Render.Text.FontRole.Ui, 400, t.BodySize * scale, SlideTheme.Mix(t.Ink, t.Muted, 0.3f))
        {
            LineHeight = 1.45f, MaxLines = 4, MinScale = 0.7f,
        };

    public static SlideTextStyle CardTitle(SlideTheme t, float scale = 1f) =>
        new(Render.Text.FontRole.Display, 600, 42f * t.Unit * scale, t.Ink)
        {
            LineHeight = 1.18f, Tracking = -0.016f, MaxLines = 2, MinScale = 0.65f,
        };

    public static SlideTextStyle CardBody(SlideTheme t, float scale = 1f) =>
        new(Render.Text.FontRole.Ui, 400, 29f * t.Unit * scale, t.Muted)
        {
            LineHeight = 1.45f, MaxLines = 4, MinScale = 0.7f,
        };

    public static SlideTextStyle Label(SlideTheme t, SKColor color) =>
        new(Render.Text.FontRole.Ui, 600, 22f * t.Unit, color)
        {
            Tracking = 0.12f, Uppercase = true, MaxLines = 1, MinScale = 0.7f, LineHeight = 1.2f,
        };

    public static SlideTextStyle StatNumber(SlideTheme t, float scale = 1f) =>
        new(Render.Text.FontRole.Display, 800, 176f * t.Unit * scale, t.Ink)
        {
            LineHeight = 1.0f, Tracking = -0.045f, MaxLines = 1, MinScale = 0.4f, Align = SlideTextAlign.Center,
        };

    public static SlideTextStyle Mono(SlideTheme t, float size) =>
        new(Render.Text.FontRole.Mono, 500, size, t.Ink) { LineHeight = 1.0f, MaxLines = 1, MinScale = 1f };

    public static SlideTextStyle Quote(SlideTheme t, float scale = 1f) =>
        new(Render.Text.FontRole.Display, 600, 60f * t.Unit * scale, t.Ink)
        {
            LineHeight = 1.18f, Tracking = -0.022f, Balance = true, MaxLines = 5, MinScale = 0.55f,
        };

    /// <summary>Text style for a free <c>text</c> element: <c>style display|title|subtitle|body|small|kicker</c>.</summary>
    public static SlideTextStyle ForRole(SlideTheme t, string? role) => role switch
    {
        "display" => Display(t),
        "title" or "heading" => Title(t),
        "subtitle" => Subtitle(t),
        "kicker" or "label" => Kicker(t),
        "small" => Body(t, 0.8f),
        _ => Body(t),
    };
}
