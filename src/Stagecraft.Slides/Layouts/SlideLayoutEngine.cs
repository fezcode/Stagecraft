using SkiaSharp;
using Stagecraft.Slides.Model;

namespace Stagecraft.Slides.Layouts;

public enum CanvasAspectKind
{
    Landscape16x9,
    Square1x1,
    Vertical9x16,
}

public sealed record ComputedSlideLayout(
    string LayoutName,
    CanvasAspectKind Aspect,
    SKRect Bounds,
    IReadOnlyDictionary<string, SKRect> Slots,
    IReadOnlyList<SKRect> ItemSlots);

/// <summary>
/// Responsive layout engine for all 11 built-in slide layouts (<c>hero</c>, <c>feature</c>, <c>split</c>, <c>steps</c>,
/// <c>grid</c>, <c>code</c>, <c>quote</c>, <c>stats</c>, <c>timeline</c>, <c>end</c>, <c>blank</c>) across 16:9, 1:1, and 9:16 aspects (spec 04 §3).
/// </summary>
public static class SlideLayoutEngine
{
    public static CanvasAspectKind ClassifyAspect(int width, int height)
    {
        if (height <= 0) return CanvasAspectKind.Landscape16x9;
        var ratio = (double)width / height;
        if (ratio < 0.75) return CanvasAspectKind.Vertical9x16;
        if (ratio < 1.25) return CanvasAspectKind.Square1x1;
        return CanvasAspectKind.Landscape16x9;
    }

    public static ComputedSlideLayout Compute(SlideDefinition slide, int canvasWidth, int canvasHeight)
    {
        ArgumentNullException.ThrowIfNull(slide);
        var aspect = ClassifyAspect(canvasWidth, canvasHeight);

        var outerBounds = new SKRect(0, 0, canvasWidth, canvasHeight);
        if (slide.IsOverlay)
        {
            var h = (float)(canvasHeight * Math.Clamp(slide.OverlayHeightPercent / 100.0, 0.15, 0.85));
            var margin = Math.Min(canvasWidth, canvasHeight) * 0.04f;
            outerBounds = string.Equals(slide.OverlayPosition, "top", StringComparison.OrdinalIgnoreCase)
                ? new SKRect(margin, margin, canvasWidth - margin, margin + h)
                : new SKRect(margin, canvasHeight - margin - h, canvasWidth - margin, canvasHeight - margin);
        }

        var padX = outerBounds.Width * (aspect == CanvasAspectKind.Vertical9x16 ? 0.08f : 0.09f);
        var padY = outerBounds.Height * (slide.IsOverlay ? 0.12f : 0.12f);
        var content = new SKRect(
            outerBounds.Left + padX,
            outerBounds.Top + padY,
            outerBounds.Right - padX,
            outerBounds.Bottom - padY);

        var slots = new Dictionary<string, SKRect>(StringComparer.OrdinalIgnoreCase);
        var itemSlots = new List<SKRect>();
        var layout = slide.Layout.ToLowerInvariant();

        switch (layout)
        {
            case "hero":
                slots["kicker"] = SliceVertical(content, 0.15f, 0.25f);
                slots["title"] = SliceVertical(content, 0.27f, 0.62f);
                slots["subtitle"] = SliceVertical(content, 0.64f, 0.84f);
                slots["logo"] = new SKRect(content.Left, content.Top, content.Left + content.Height * 0.14f, content.Top + content.Height * 0.14f);
                break;

            case "feature":
            {
                var hasMedia = slide.FirstElement("media") is not null || slide.FirstElement("image") is not null;
                if (hasMedia && aspect == CanvasAspectKind.Landscape16x9 && !slide.IsOverlay)
                {
                    var leftCol = new SKRect(content.Left, content.Top, content.Left + content.Width * 0.50f, content.Bottom);
                    var rightCol = new SKRect(content.Left + content.Width * 0.54f, content.Top + content.Height * 0.06f, content.Right, content.Bottom - content.Height * 0.06f);
                    slots["icon"] = new SKRect(leftCol.Left, leftCol.Top, leftCol.Left + 52f, leftCol.Top + 52f);
                    slots["title"] = SliceVertical(leftCol, 0.14f, 0.36f);
                    slots["bullets"] = SliceVertical(leftCol, 0.38f, 0.78f);
                    slots["chip"] = SliceVertical(leftCol, 0.80f, 0.95f);
                    slots["media"] = rightCol;
                }
                else
                {
                    slots["icon"] = new SKRect(content.Left, content.Top, content.Left + 44f, content.Top + 44f);
                    slots["title"] = SliceVertical(content, 0.12f, 0.34f);
                    slots["bullets"] = SliceVertical(content, 0.36f, hasMedia ? 0.60f : 0.80f);
                    slots["chip"] = SliceVertical(content, hasMedia ? 0.61f : 0.82f, hasMedia ? 0.70f : 0.96f);
                    if (hasMedia) slots["media"] = SliceVertical(content, 0.72f, 0.98f);
                }
                break;
            }

            case "split":
            {
                if (aspect == CanvasAspectKind.Vertical9x16)
                {
                    slots["left"] = SliceVertical(content, 0.0f, 0.47f);
                    slots["right"] = SliceVertical(content, 0.53f, 1.0f);
                }
                else
                {
                    var gap = content.Width * 0.04f;
                    var half = (content.Width - gap) * 0.5f;
                    slots["left"] = new SKRect(content.Left, content.Top, content.Left + half, content.Bottom);
                    slots["right"] = new SKRect(content.Right - half, content.Top, content.Right, content.Bottom);
                }
                break;
            }

            case "steps":
            {
                slots["title"] = SliceVertical(content, 0.0f, 0.22f);
                var stepsArea = SliceVertical(content, 0.28f, 0.92f);
                var count = Math.Clamp(slide.Elements.Count(e => e.Verb is "stat" or "label" or "bullets" or "group" || e.Verb == "text"), 2, 5);
                if (slide.FirstElement("bullets") is { Items.Count: > 0 } b) count = Math.Clamp(b.Items.Count, 2, 5);
                BuildRowOrColumnSlots(stepsArea, count, aspect == CanvasAspectKind.Vertical9x16, itemSlots);
                break;
            }

            case "grid":
            {
                slots["title"] = SliceVertical(content, 0.0f, 0.20f);
                var gridArea = SliceVertical(content, 0.24f, 0.96f);
                var cols = aspect == CanvasAspectKind.Vertical9x16 ? 1 : 2;
                var rows = aspect == CanvasAspectKind.Vertical9x16 ? 4 : 2;
                var gx = gridArea.Width * 0.03f;
                var gy = gridArea.Height * 0.05f;
                var cellW = (gridArea.Width - gx * (cols - 1)) / cols;
                var cellH = (gridArea.Height - gy * (rows - 1)) / rows;
                for (var r = 0; r < rows; r++)
                {
                    for (var c = 0; c < cols; c++)
                    {
                        var x = gridArea.Left + c * (cellW + gx);
                        var y = gridArea.Top + r * (cellH + gy);
                        itemSlots.Add(new SKRect(x, y, x + cellW, y + cellH));
                    }
                }
                break;
            }

            case "code":
                slots["title"] = SliceVertical(content, 0.0f, 0.18f);
                slots["code"] = SliceVertical(content, 0.22f, 0.96f);
                break;

            case "quote":
                slots["quote"] = SliceVertical(content, 0.20f, 0.68f);
                slots["author"] = SliceVertical(content, 0.72f, 0.88f);
                break;

            case "stats":
            {
                slots["title"] = SliceVertical(content, 0.0f, 0.20f);
                var statElements = slide.ElementsOf("stat").ToList();
                var count = Math.Clamp(statElements.Count > 0 ? statElements.Count : 2, 1, 4);
                var statsArea = SliceVertical(content, 0.24f, 0.88f);
                BuildRowOrColumnSlots(statsArea, count, aspect == CanvasAspectKind.Vertical9x16, itemSlots);
                break;
            }

            case "timeline":
            {
                slots["title"] = SliceVertical(content, 0.0f, 0.22f);
                var tlArea = SliceVertical(content, 0.30f, 0.88f);
                var count = Math.Clamp(slide.FirstElement("bullets")?.Items.Count ?? 3, 2, 5);
                BuildRowOrColumnSlots(tlArea, count, aspect == CanvasAspectKind.Vertical9x16, itemSlots);
                break;
            }

            case "end":
                slots["logo"] = new SKRect(content.MidX - 42f, content.Top + content.Height * 0.06f, content.MidX + 42f, content.Top + content.Height * 0.06f + 84f);
                slots["title"] = SliceVertical(content, 0.32f, 0.52f);
                slots["subtitle"] = SliceVertical(content, 0.52f, 0.64f);
                slots["qr"] = new SKRect(content.MidX - 68f, content.Top + content.Height * 0.64f, content.MidX + 68f, content.Top + content.Height * 0.64f + 136f);
                break;

            default: // blank / free placement
                slots["canvas"] = content;
                break;
        }

        return new ComputedSlideLayout(layout, aspect, outerBounds, slots, itemSlots);
    }

    static SKRect SliceVertical(SKRect rect, float topFrac, float bottomFrac) =>
        new(rect.Left, rect.Top + rect.Height * topFrac, rect.Right, rect.Top + rect.Height * bottomFrac);

    static void BuildRowOrColumnSlots(SKRect area, int count, bool verticalStack, List<SKRect> output)
    {
        if (count <= 0) return;
        if (verticalStack)
        {
            var gap = area.Height * 0.04f;
            var h = (area.Height - gap * (count - 1)) / count;
            for (var i = 0; i < count; i++)
            {
                var y = area.Top + i * (h + gap);
                output.Add(new SKRect(area.Left, y, area.Right, y + h));
            }
        }
        else
        {
            var gap = area.Width * 0.03f;
            var w = (area.Width - gap * (count - 1)) / count;
            for (var i = 0; i < count; i++)
            {
                var x = area.Left + i * (w + gap);
                output.Add(new SKRect(x, area.Top, x + w, area.Bottom));
            }
        }
    }
}
