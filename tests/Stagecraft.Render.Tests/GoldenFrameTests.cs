using System.Globalization;
using SkiaSharp;
using Stagecraft.Render.Compositor;
using Stagecraft.Render.Tests.Support;
using Stagecraft.Render.VideoIo;
using Xunit;

namespace Stagecraft.Render.Tests;

/// <summary>
/// Golden frames (spec 03 §14): the showcase take (real runner events + the deterministic fake app) rendered at chosen
/// output times and compared with committed PNGs under a perceptual tolerance. Set <c>STAGECRAFT_UPDATE_GOLDENS=1</c> to
/// rewrite them (then review every image before committing). On a mismatch the actual frame and a diff image are written
/// to %TEMP%/stagecraft-golden-failures.
/// </summary>
public class GoldenFrameTests
{
    static readonly Lazy<SyntheticTake> Take = new(() => SyntheticTake.Create(width: 640, height: 400, fps: 30));

    public static TheoryData<string, string, double> Cases => new()
    {
        { "screen-studio_typing", "screen-studio", 1.0 },
        { "screen-studio_caption-keycast", "screen-studio", 2.4 },
        { "screen-studio_transition", "screen-studio", 4.9 },
        { "screen-studio_zoom-highlight", "screen-studio", 6.75 },
        { "screen-studio_redact-callout", "screen-studio", 10.3 },
        { "screen-studio_drag", "screen-studio", 14.15 },
        { "minimal_caption-keycast", "minimal", 2.4 },
        { "presentation_spotlight", "presentation", 1.0 },
        { "cinematic_zoom", "cinematic", 6.6 },
        { "docs-gif_caption-keycast", "docs-gif", 2.6 },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Frame_matches_its_golden(string name, string preset, double time)
    {
        var take = Take.Value;
        var compositor = new FrameCompositor(take.Manifest, take.Events, take.Source,
            new RenderSettings { PresetName = preset, Script = take.Info, KeepFootageScale = true, Format = preset == "docs-gif" ? "gif" : "mp4" });
        var frame = compositor.RenderAtOutputTime(time);
        var path = Path.Combine(GoldenDirectory(), name + ".png");

        if (Environment.GetEnvironmentVariable("STAGECRAFT_UPDATE_GOLDENS") == "1")
        {
            FfmpegRenderVideoSink.SaveFramePng(frame, path);
            return;
        }

        Assert.True(File.Exists(path), $"Missing golden {path}; run the tests with STAGECRAFT_UPDATE_GOLDENS=1 and review the images");
        using var expected = SKBitmap.Decode(path);
        Assert.Equal((expected.Width, expected.Height), (frame.Width, frame.Height));
        var (meanDiff, badFraction) = Compare(expected, frame, out var diff);
        if (meanDiff > 1.5 || badFraction > 0.004)
        {
            var dir = Path.Combine(Path.GetTempPath(), "stagecraft-golden-failures");
            FfmpegRenderVideoSink.SaveFramePng(frame, Path.Combine(dir, name + ".actual.png"));
            FfmpegRenderVideoSink.SaveFramePng(diff, Path.Combine(dir, name + ".diff.png"));
            Assert.Fail(string.Create(CultureInfo.InvariantCulture,
                $"{name}: mean difference {meanDiff:0.00} (max 1.5), {badFraction:P2} pixels off by more than 48 (max 0.4%); see {dir}"));
        }
    }

    [Fact]
    public void The_comparison_tolerates_rounding_but_catches_real_changes()
    {
        var a = RawCanvasFrame.CreateSolid(100, 100, 50, 60, 70);
        using var b = new SKBitmap(new SKImageInfo(100, 100, SKColorType.Bgra8888, SKAlphaType.Premul));
        b.Erase(new SKColor(71, 61, 51)); // off by one per channel
        Assert.True(Compare(b, a, out _).Mean < 1.5);
        using (var canvas = new SKCanvas(b))
        {
            using var p = new SKPaint { Color = SKColors.White };
            canvas.DrawRect(10, 10, 20, 20, p); // a 4 % patch changed
        }
        Assert.True(Compare(b, a, out _).Bad > 0.004);
    }

    /// <summary>Mean absolute channel difference (0–255) and the fraction of pixels with any channel off by more than 48.</summary>
    static (double Mean, double Bad) Compare(SKBitmap expected, RawCanvasFrame actual, out RawCanvasFrame diff)
    {
        diff = new RawCanvasFrame(actual.Width, actual.Height, new byte[actual.BgraPixels.Length]);
        long sum = 0;
        var bad = 0;
        for (var y = 0; y < actual.Height; y++)
        {
            for (var x = 0; x < actual.Width; x++)
            {
                var e = expected.GetPixel(x, y);
                var (b, g, r, _) = actual.GetPixel(x, y);
                var d = Math.Abs(e.Blue - b) + Math.Abs(e.Green - g) + Math.Abs(e.Red - r);
                var max = Math.Max(Math.Abs(e.Blue - b), Math.Max(Math.Abs(e.Green - g), Math.Abs(e.Red - r)));
                sum += d;
                if (max > 48) bad++;
                var o = (y * actual.Width + x) * 4;
                var v = (byte)Math.Min(255, d * 2);
                diff.BgraPixels[o] = v;
                diff.BgraPixels[o + 1] = v;
                diff.BgraPixels[o + 2] = max > 48 ? (byte)255 : v;
                diff.BgraPixels[o + 3] = 255;
            }
        }
        var pixels = (double)actual.Width * actual.Height;
        return (sum / (pixels * 3), bad / pixels);
    }

    /// <summary>tests/Stagecraft.Render.Tests/Goldens in the source tree (found from the test binary's location).</summary>
    static string GoldenDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Stagecraft.Render.Tests.csproj"))) dir = dir.Parent;
        var root = dir?.FullName ?? throw new InvalidOperationException("Cannot find the Stagecraft.Render.Tests project folder");
        var goldens = Path.Combine(root, "Goldens");
        Directory.CreateDirectory(goldens);
        return goldens;
    }
}
