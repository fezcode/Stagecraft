using SkiaSharp;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Theming;

namespace Stagecraft.Slides.Rendering.Layouts;

/// <summary>
/// The layout registry (spec 04 §3): turns a slide into positioned nodes for a canvas. Layouts are responsive to the
/// canvas aspect (16:9, 1:1, 9:16) through <see cref="SlideTheme"/>'s unit and orientation.
/// </summary>
public static class SlideLayouts
{
    public static IReadOnlyList<string> Names { get; } =
        ["hero", "title", "feature", "split", "steps", "grid", "cards", "code", "quote", "stats", "timeline", "end", "blank"];

    public static SlideScene Build(SlideDefinition slide, SlideTheme theme)
    {
        ArgumentNullException.ThrowIfNull(slide);
        ArgumentNullException.ThrowIfNull(theme);
        var scene = new SlideScene { Slide = slide, Theme = theme, Bounds = BoundsOf(slide, theme) };
        var b = new SceneBuilder(scene);

        if (slide.IsOverlay)
        {
            FeatureLayout.Overlay(b);
        }
        else
        {
            switch (slide.Layout)
            {
                case "hero": HeroLayouts.Hero(b); break;
                case "title": HeroLayouts.Title(b); break;
                case "feature": FeatureLayout.Build(b); break;
                case "split": SplitLayout.Build(b); break;
                case "steps": SequenceLayouts.Steps(b); break;
                case "timeline": SequenceLayouts.Timeline(b); break;
                case "grid": SequenceLayouts.Grid(b); break;
                case "cards": CardsLayout.Build(b); break;
                case "code": CodeQuoteLayouts.Code(b); break;
                case "quote": CodeQuoteLayouts.Quote(b); break;
                case "stats": StatsEndLayouts.Stats(b); break;
                case "end": StatsEndLayouts.End(b); break;
                case "blank": FreeLayout.Blank(b); break;
                default:
                    scene.Warnings.Add($"Unknown slide layout `{slide.Layout}`; using hero.");
                    HeroLayouts.Hero(b);
                    break;
            }
        }
        FreeLayout.PlaceFree(b);
        return scene;
    }

    /// <summary>The full canvas, or the overlay card (<c>over position … height … width …</c>).</summary>
    public static SKRect BoundsOf(SlideDefinition slide, SlideTheme theme)
    {
        ArgumentNullException.ThrowIfNull(slide);
        ArgumentNullException.ThrowIfNull(theme);
        float w = theme.Width, h = theme.Height;
        if (!slide.IsOverlay) return new SKRect(0, 0, w, h);

        var margin = theme.Space(6);
        var side = slide.OverlayPosition is "left" or "right";
        var cardH = (float)(slide.OverlayHeightPercent / 100.0) * h;
        var cardW = slide.OverlayWidthPercent is { } wp
            ? (float)(wp / 100.0) * w
            : side ? w * 0.38f : Math.Min(w - margin * 2, 1680f * theme.Unit);
        cardW = Math.Min(cardW, w - margin * 2);
        cardH = Math.Min(cardH, h - margin * 2);
        return slide.OverlayPosition switch
        {
            "top" => SKRect.Create((w - cardW) / 2, margin, cardW, cardH),
            "left" => SKRect.Create(margin, (h - cardH) / 2, cardW, cardH),
            "right" => SKRect.Create(w - margin - cardW, (h - cardH) / 2, cardW, cardH),
            "center" => SKRect.Create((w - cardW) / 2, (h - cardH) / 2, cardW, cardH),
            _ => SKRect.Create((w - cardW) / 2, h - margin - cardH, cardW, cardH),
        };
    }
}
