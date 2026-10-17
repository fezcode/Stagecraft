using System.Globalization;
using Stagecraft.Lang.Checking;
using Stagecraft.Slides.Export;
using Stagecraft.Slides.Model;

namespace Stagecraft.Cli.Commands;

static class SlidesCommand
{
    public static int Run(CommandArgs args, TextWriter stdout, TextWriter stderr, IScriptFiles files)
    {
        var checkedScript = StageChecker.CheckFile(args.Script, files);
        if (checkedScript.HasErrors)
        {
            foreach (var d in checkedScript.Diagnostics)
            {
                stderr.WriteLine(d.ToString());
            }
            return ExitCodes.ScriptError;
        }

        var parseWarnings = new List<string>();
        var slides = SlideParser.ExtractSlidesFromScript(checkedScript.Script, files, parseWarnings);
        if (slides.Count == 0)
        {
            stderr.WriteLine($"stagecraft slides: no slides found in '{args.Script}'.");
            return ExitCodes.ScriptError;
        }

        var outDir = args.TryGetOption("--out", out var outOpt)
            ? Path.GetFullPath(outOpt)
            : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args.Script)) ?? ".", "slides-out");

        var theme = args.TryGetOption("--theme", out var themeOpt)
            ? themeOpt
            : (checkedScript.Script.Header.Theme ?? "midnight");

        var width = checkedScript.Script.Header.CanvasWidth > 0 ? checkedScript.Script.Header.CanvasWidth : 1920;
        var height = checkedScript.Script.Header.CanvasHeight > 0 ? checkedScript.Script.Header.CanvasHeight : 1080;
        if (args.TryGetOption("--size", out var sizeOpt))
        {
            var parts = sizeOpt.Split('x', 'X');
            if (parts.Length == 2 &&
                int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var w) &&
                int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var h) &&
                w > 0 && h > 0)
            {
                width = w;
                height = h;
            }
            else
            {
                stderr.WriteLine($"stagecraft slides: --size expects <W>x<H>, got '{sizeOpt}'.");
                return ExitCodes.ScriptError;
            }
        }

        var stepFps = 0.0;
        if (args.TryGetOption("--steps", out var stepsOpt) &&
            (!double.TryParse(stepsOpt, NumberStyles.Float, CultureInfo.InvariantCulture, out stepFps) || stepFps <= 0 || stepFps > 120))
        {
            stderr.WriteLine($"stagecraft slides: --steps expects a frame rate between 1 and 120, got '{stepsOpt}'.");
            return ExitCodes.ScriptError;
        }

        var exportPng = args.Has("--png") || !args.Has("--pdf");
        var exportPdf = args.Has("--pdf");

        var result = SlideExporter.ExportDeck(slides, outDir, width, height, theme, exportPng, exportPdf, stepFps);
        foreach (var warning in parseWarnings.Concat(result.Warnings))
        {
            stderr.WriteLine($"warning: {warning}");
        }
        stdout.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"Exported {slides.Count} slide(s) ({width}x{height}, theme={theme}) -> {outDir}"));
        if (result.PdfPath is not null)
        {
            stdout.WriteLine($"PDF handout: {result.PdfPath}");
        }
        return ExitCodes.Ok;
    }
}
