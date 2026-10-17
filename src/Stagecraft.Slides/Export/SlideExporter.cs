using System.Globalization;
using SkiaSharp;
using Stagecraft.Render.Themes;
using Stagecraft.Render.VideoIo;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Rendering;

namespace Stagecraft.Slides.Export;

public sealed record SlideExportResult(
    IReadOnlyList<string> PngPaths,
    string? PdfPath);

/// <summary>
/// Exports a slide deck to settled PNG frames (<c>--png</c>) and/or a multi-page handout PDF (<c>--pdf</c>) via SkiaSharp (spec 04 §9).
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
        bool exportPdf = false)
    {
        ArgumentNullException.ThrowIfNull(slides);
        Directory.CreateDirectory(outputDirectory);
        var theme = RenderTheme.Resolve(themeName);
        var pngPaths = new List<string>();

        if (exportPng)
        {
            for (var i = 0; i < slides.Count; i++)
            {
                var slide = slides[i];
                var settledTime = Math.Max(0.2, slide.DurationSeconds - 0.35);
                var prev = i > 0 ? slides[i - 1] : null;
                var frame = SlideCompositor.RenderSlideToFrame(slide, canvasWidth, canvasHeight, settledTime, theme, previousSlide: prev);
                var fileName = string.Create(CultureInfo.InvariantCulture, $"slide-{i + 1:D2}-{slide.Layout}.png");
                var fullPath = Path.Combine(outputDirectory, fileName);
                FfmpegRenderVideoSink.SaveFramePng(frame, fullPath);
                pngPaths.Add(fullPath);
            }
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
                var settledTime = Math.Max(0.2, slide.DurationSeconds - 0.35);
                var prev = i > 0 ? slides[i - 1] : null;
                using var pageCanvas = document.BeginPage(canvasWidth, canvasHeight);
                SlideCompositor.RenderSlide(pageCanvas, canvasWidth, canvasHeight, slide, settledTime, theme, previousSlide: prev);
                document.EndPage();
            }
            document.Close();
        }

        return new SlideExportResult(pngPaths, pdfPath);
    }
}
