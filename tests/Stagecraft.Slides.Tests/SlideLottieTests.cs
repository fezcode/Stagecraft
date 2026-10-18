using Stagecraft.Render.Themes;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Rendering;
using Xunit;

namespace Stagecraft.Slides.Tests;

public sealed class SlideLottieTests
{
    const string RedSolid = """
        {"v":"5.7.0","fr":30,"ip":0,"op":30,"w":100,"h":100,"layers":[
          {"ty":1,"ind":1,"sc":"#ff0000","sw":100,"sh":100,"ip":0,"op":30,"st":0,
           "ks":{"o":{"a":0,"k":100},"r":{"a":0,"k":0},"p":{"a":0,"k":[50,50,0]},"a":{"a":0,"k":[50,50,0]},"s":{"a":0,"k":[100,100,100]}}}]}
        """;

    [Fact]
    public void LottieImage_RendersThroughSkottie_AndMissingFileWarns()
    {
        var dir = Path.Combine(Path.GetTempPath(), "stagecraft-lottie-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "anim.json"), RedSolid);
            var el = new SlideElement
            {
                Verb = "image", Text = "anim.json", Media = new SlideMediaSpec { Kind = "image", Path = "anim.json" },
                Placement = new SlidePlacement { XPercent = 50, YPercent = 50, WidthPercent = 50, HeightPercent = 50 },
            };
            var slide = new SlideDefinition { Layout = "blank", BaseDirectory = dir, Elements = [el] };
            var frame = SlideCompositor.RenderSlideToFrame(slide, 400, 400, 2.0, RenderTheme.Resolve("midnight"));
            var (b, g, r, _) = frame.GetPixel(200, 200);
            Assert.True(r > 200 && g < 60 && b < 60, $"{r},{g},{b}");

            var warnings = new List<string>();
            var missing = slide with { Elements = [el with { Text = "nope.json", Media = el.Media with { Path = "nope.json" } }] };
            _ = SlideCompositor.RenderSlideToFrame(missing, 200, 200, 2.0, RenderTheme.Resolve("midnight"), warningsOut: warnings);
            Assert.Contains(warnings, w => w.Contains("nope.json", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
