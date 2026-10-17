using System.Globalization;
using System.Reflection;
using SkiaSharp;
using Stagecraft.Render;
using Stagecraft.Render.Themes;
using Stagecraft.Slides.Export;
using Stagecraft.Slides.Rendering;
using Stagecraft.Slides.Rendering.Layouts;
using Xunit;

namespace Stagecraft.Slides.Tests;

/// <summary>
/// Golden frames (spec 04 Â§10): every layout Ã— two themes at t = 0, mid-entrance and settled, compared with a perceptual
/// tolerance. Set <c>STAGECRAFT_UPDATE_GOLDENS=1</c> to rewrite them (then review the PNGs before committing).
/// </summary>
public sealed class GoldenFrameTests
{
    const int W = 320;
    const int H = 180;

    static string GoldenDirectory =>
        typeof(GoldenFrameTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "GoldenDirectory").Value!;

    public static IEnumerable<object[]> Cases() =>
        from layout in SlideLayouts.Names
        from theme in new[] { "midnight", "daylight" }
        from phase in new[] { "start", "mid", "settled" }
        select new object[] { layout, theme, phase };

    [Theory]
    [MemberData(nameof(Cases))]
    public void LayoutMatchesGolden(string layout, string themeName, string phase)
    {
        var theme = RenderTheme.Resolve(themeName);
        var slide = GoldenDecks.For(layout);
        var t = phase switch
        {
            "start" => 0.0,
            "mid" => 0.45,
            _ => SlideExporter.SettledTime(slide, W, H, theme),
        };
        var frame = SlideCompositor.RenderSlideToFrame(slide, W, H, t, theme, options: new SlideRenderOptions { SuppressExit = true, OverlayBackdrop = true });
        var path = Path.Combine(GoldenDirectory, string.Create(CultureInfo.InvariantCulture, $"{layout}-{themeName}-{phase}.png"));

        if (Environment.GetEnvironmentVariable("STAGECRAFT_UPDATE_GOLDENS") == "1")
        {
            Directory.CreateDirectory(GoldenDirectory);
            Save(frame, path);
            return;
        }

        Assert.True(File.Exists(path), $"missing golden {path}; run with STAGECRAFT_UPDATE_GOLDENS=1");
        using var golden = SKBitmap.Decode(path);
        Assert.Equal((W, H), (golden.Width, golden.Height));
        var (bad, mean) = Compare(frame, golden);
        if (bad > 0.004 || mean > 1.5)
        {
            Save(frame, Path.ChangeExtension(path, ".actual.png"));
        }
        Assert.True(bad <= 0.004 && mean <= 1.5, $"{Path.GetFileName(path)}: {bad:P2} of pixels differ, mean diff {mean:0.00}");
    }

    /// <summary>Share of pixels whose largest channel difference exceeds 24, and the mean absolute channel difference.</summary>
    static (double Bad, double Mean) Compare(RawCanvasFrame frame, SKBitmap golden)
    {
        var bad = 0;
        double total = 0;
        for (var y = 0; y < H; y++)
        {
            for (var x = 0; x < W; x++)
            {
                var (b, g, r, _) = frame.GetPixel(x, y);
                var p = golden.GetPixel(x, y);
                var d = Math.Max(Math.Abs(r - p.Red), Math.Max(Math.Abs(g - p.Green), Math.Abs(b - p.Blue)));
                total += (Math.Abs(r - p.Red) + Math.Abs(g - p.Green) + Math.Abs(b - p.Blue)) / 3.0;
                if (d > 24) bad++;
            }
        }
        return (bad / (double)(W * H), total / (W * H));
    }

    static void Save(RawCanvasFrame frame, string path)
    {
        var info = new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var bmp = new SKBitmap(info);
        System.Runtime.InteropServices.Marshal.Copy(frame.BgraPixels, 0, bmp.GetPixels(), frame.BgraPixels.Length);
        using var data = bmp.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }
}
