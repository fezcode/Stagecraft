using System.Globalization;
using SkiaSharp;
using Stagecraft.Render.Themes;
using Stagecraft.Render.VideoIo;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Rendering;

namespace Stagecraft.Slides.Export;

public sealed record SlideExportResult(
    IReadOnlyList<string> PngPaths,
    string? PdfPath)
{
    /// <summary>Layout, parse and asset problems (auto-shrink, missing files, unknown words), one entry per slide and message.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

/// <summary>
/// Exports a deck (spec 04 §9): each slide's final state as PNG (<c>--png</c>), optionally every animation step
/// (<c>--steps</c>), and a handout PDF (<c>--pdf</c>). The final state is taken once every staggered entrance has
/// settled; overlay slides are shown on the theme background.
/// </summary>
public static class SlideExporter
{
    public static SlideExportResult ExportDeck(
        IReadOnlyList<SlideDefinition> slides,
        string outputDirectory,
        int canvasWidth = 1920,
        int canvasHeight = 1080,
        string themeName = "midnight",
        bool exportPng = true,
        bool exportPdf = false,
        double stepFps = 0,
        IVideoFrameSource? frameSource = null,
        IReadOnlyList<Stagecraft.Timeline.Events.TakeEvent>? events = null)
    {
        ArgumentNullException.ThrowIfNull(slides);
        Directory.CreateDirectory(outputDirectory);
        var theme = RenderTheme.Resolve(themeName);
        var pngPaths = new List<string>();
        var warnings = new List<string>();
        var options = new SlideRenderOptions { SuppressExit = true, OverlayBackdrop = true };

        for (var i = 0; i < slides.Count; i++)
        {
            var slide = slides[i];
            var prev = i > 0 ? slides[i - 1] : null;
            var slideWarnings = new List<string>();
            var settled = SettledTime(slide, canvasWidth, canvasHeight, theme);
            if (exportPng)
            {
                var frame = SlideCompositor.RenderSlideToFrame(slide, canvasWidth, canvasHeight, settled, theme, frameSource, events, prev, slideWarnings, options);
                var path = Path.Combine(outputDirectory, string.Create(CultureInfo.InvariantCulture, $"slide-{i + 1:D2}-{slide.Layout}.png"));
                FfmpegRenderVideoSink.SaveFramePng(frame, path);
                pngPaths.Add(path);

                if (stepFps > 0)
                {
                    var steps = (int)Math.Ceiling(slide.DurationSeconds * stepFps);
                    var dir = Path.Combine(outputDirectory, string.Create(CultureInfo.InvariantCulture, $"slide-{i + 1:D2}-{slide.Layout}-steps"));
                    Directory.CreateDirectory(dir);
                    for (var s = 0; s <= steps; s++)
                    {
                        var t = Math.Min(slide.DurationSeconds, s / stepFps);
                        var step = SlideCompositor.RenderSlideToFrame(slide, canvasWidth, canvasHeight, t, theme, frameSource, events, prev, null,
                            new SlideRenderOptions { OverlayBackdrop = true });
                        FfmpegRenderVideoSink.SaveFramePng(step, Path.Combine(dir, string.Create(CultureInfo.InvariantCulture, $"{s:D4}.png")));
                    }
                }
            }
            else
            {
                using var surface = SKSurface.Create(new SKImageInfo(Math.Max(1, canvasWidth / 4), Math.Max(1, canvasHeight / 4)));
                SlideCompositor.Render(surface.Canvas, canvasWidth, canvasHeight, slide, settled, theme, options, frameSource, events, prev, slideWarnings);
            }
            warnings.AddRange(slideWarnings.Distinct(StringComparer.Ordinal).Select(w => string.Create(CultureInfo.InvariantCulture, $"slide {i + 1} ({slide.Layout}): {w}")));
        }

        string? pdfPath = null;
        if (exportPdf && slides.Count > 0)
        {
            pdfPath = Path.Combine(outputDirectory, "slides-handout.pdf");
            using var stream = File.Create(pdfPath);
            using var document = SKDocument.CreatePdf(stream);
            for (var i = 0; i < slides.Count; i++)
            {
                var slide = slides[i];
                using var pageCanvas = document.BeginPage(canvasWidth, canvasHeight);
                SlideCompositor.Render(pageCanvas, canvasWidth, canvasHeight, slide, SettledTime(slide, canvasWidth, canvasHeight, theme), theme, options,
                    frameSource, events, i > 0 ? slides[i - 1] : null, null);
                document.EndPage();
            }
            document.Close();
        }

        return new SlideExportResult(pngPaths, pdfPath) { Warnings = warnings };
    }

    /// <summary>When the slide's final state is visible: after the last staggered entrance, never before 0.2 s.</summary>
    public static double SettledTime(SlideDefinition slide, int width, int height, RenderTheme theme) =>
        Math.Max(0.2, SlideCompositor.SettledTimeSeconds(slide, width, height, theme) + 0.05);
}
