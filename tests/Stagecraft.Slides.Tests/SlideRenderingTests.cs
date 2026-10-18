using SkiaSharp;
using Stagecraft.Render;
using Stagecraft.Render.Themes;
using Stagecraft.Render.VideoIo;
using Stagecraft.Slides.Animations;
using Stagecraft.Slides.Export;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Rendering;
using Stagecraft.Slides.Rendering.Layouts;
using Stagecraft.Slides.Theming;
using Stagecraft.Timeline.Events;
using Xunit;

namespace Stagecraft.Slides.Tests;

public sealed class SlideRenderingTests
{
    static SlideDefinition Hero(string bg = "mesh") => new()
    {
        Layout = "hero",
        DurationSeconds = 3.5,
        Background = new SlideBackgroundSpec(bg, ["accent", "ink"], "drift"),
        Elements =
        [
            new SlideElement { Verb = "kicker", Text = "clockt 0.5.27" },
            new SlideElement { Verb = "title", Text = "Merge tabs. Move panes." },
            new SlideElement { Verb = "subtitle", Text = "Two tabs become one — and no shell restarts." },
        ],
    };

    static SKColor Pixel(RawCanvasFrame f, int x, int y)
    {
        var (b, g, r, _) = f.GetPixel(Math.Clamp(x, 0, f.Width - 1), Math.Clamp(y, 0, f.Height - 1));
        return new SKColor(r, g, b);
    }

    /// <summary>Lowest contrast between a text colour and any background pixel under its rect (background rendered alone).</summary>
    static double WorstContrast(RawCanvasFrame background, SKRect rect, SKColor text)
    {
        var worst = 21.0;
        for (var y = (int)rect.Top; y < rect.Bottom; y += 3)
        {
            for (var x = (int)rect.Left; x < rect.Right; x += 3) worst = Math.Min(worst, SlideTheme.Contrast(text, Pixel(background, x, y)));
        }
        return worst;
    }

    [Theory]
    [InlineData("midnight", "mesh")]
    [InlineData("daylight", "mesh")]
    [InlineData("midnight", "auto")]
    [InlineData("sakura", "mesh")]
    [InlineData("phosphor", "mesh")]
    public void HeroText_KeepsWcagContrastOverItsBackground(string themeName, string bg)
    {
        var theme = RenderTheme.Resolve(themeName);
        var slide = Hero(bg);
        var scene = SlideLayouts.Build(slide, SlideTheme.For(theme, 1280, 720));
        foreach (var t in new[] { 0.0, 1.7, 3.2 })
        {
            var background = SlideCompositor.RenderSlideToFrame(slide with { Elements = [] }, 1280, 720, t, theme);
            foreach (var node in scene.Nodes.Where(n => n.Kind == SlideNodeKind.Text))
            {
                var min = node.Target.Role == "title" ? 7.0 : 4.5;
                var contrast = WorstContrast(background, node.Rect, node.Color);
                Assert.True(contrast >= min, $"{themeName}/{bg} t={t} {node.Target.Role}: contrast {contrast:0.00} < {min}");
            }
        }
    }

    [Fact]
    public void Rendering_IsDeterministic()
    {
        var theme = RenderTheme.Resolve("midnight");
        var slide = Hero() with { Background = new SlideBackgroundSpec("particles") { Grain = true } };
        var a = SlideCompositor.RenderSlideToFrame(slide, 640, 360, 0.42, theme);
        var b = SlideCompositor.RenderSlideToFrame(slide, 640, 360, 0.42, theme);
        Assert.Equal(a.BgraPixels, b.BgraPixels);
    }

    [Fact]
    public void OverlayPositionAndHeight_PlaceTheCard()
    {
        var theme = SlideTheme.For(RenderTheme.Resolve("midnight"), 1920, 1080);
        var top = new SlideDefinition { Layout = "feature", IsOverlay = true, OverlayPosition = "top", OverlayHeightPercent = 40 };
        var bottom = top with { OverlayPosition = "bottom", OverlayHeightPercent = 25, OverlayWidthPercent = 50 };
        var rt = SlideLayouts.BoundsOf(top, theme);
        var rb = SlideLayouts.BoundsOf(bottom, theme);
        Assert.True(rt.Top < 100 && Math.Abs(rt.Height - 432) < 1);
        Assert.True(rb.Bottom > 1000 && Math.Abs(rb.Height - 270) < 1 && Math.Abs(rb.Width - 960) < 1);
    }

    static InMemoryVideoFrameSource Footage()
    {
        // 400x200 frame: left half red, right half blue.
        var bytes = new byte[400 * 200 * 4];
        for (var y = 0; y < 200; y++)
        {
            for (var x = 0; x < 400; x++)
            {
                var i = (y * 400 + x) * 4;
                if (x < 200) bytes[i + 2] = 230; else bytes[i] = 230;
                bytes[i + 3] = 255;
            }
        }
        return new InMemoryVideoFrameSource(400, 200, 30, [new RawCanvasFrame(400, 200, bytes)]);
    }

    [Fact]
    public void TakeMedia_CropsToTheTargetRectAndKeepsAspect()
    {
        var theme = RenderTheme.Resolve("midnight");
        var media = new SlideElement { Verb = "media", Media = new SlideMediaSpec { Kind = "frame", TakeSeconds = 0.5, CropTarget = "ui:\"api\"", Shadow = "none" } };
        var slide = new SlideDefinition { Layout = "blank", Elements = [media with { Placement = new SlidePlacement { XPercent = 50, YPercent = 50, WidthPercent = 60, HeightPercent = 60 } }] };
        IReadOnlyList<TakeEvent> events =
        [
            new TargetResolvedEvent { T = 0.4, Selector = "ui:\"api\"", Point = [300, 100], Rect = [240, 40, 120, 120] },
        ];
        using var frames = Footage();
        var frame = SlideCompositor.RenderSlideToFrame(slide, 800, 450, 2.0, theme, frames, events, options: new SlideRenderOptions { SuppressExit = true });
        // Only the blue (right) half lies in the crop: the centre of the media is blue, and it is square (aspect kept).
        var centre = Pixel(frame, 400, 225);
        Assert.True(centre.Blue > 180 && centre.Red < 60, centre.ToString());
        var scene = SlideLayouts.Build(slide, SlideTheme.For(theme, 800, 450));
        var slot = scene.Nodes.Single(n => n.Kind == SlideNodeKind.Media).Rect;
        var leftEdge = Pixel(frame, (int)slot.Left + 4, 225);
        Assert.True(leftEdge.Blue < 150, "contain fit leaves the slot's sides free instead of stretching");
    }

    [Fact]
    public void WordStagger_RevealsTitleWordByWord()
    {
        var theme = RenderTheme.Resolve("midnight");
        var slide = Hero("solid") with
        {
            Elements = [new SlideElement { Verb = "title", Text = "Alpha Bravo Charlie Delta" }],
            Animations = [new SlideAnimationRule("title", "fade", 0.2, 0, "words", 0.3, "linear")],
        };
        var scene = SlideLayouts.Build(slide, SlideTheme.For(theme, 1280, 720));
        var title = scene.Nodes.Single(n => n.Target.Role == "title");
        var words = title.Block!.Lines.SelectMany(l => l.Words.Select(w => (w, l))).ToList();
        var frame = SlideCompositor.RenderSlideToFrame(slide, 1280, 720, 0.35, theme);
        double Brightness(int i)
        {
            var (w, l) = words[i];
            var sum = 0.0;
            var n = 0;
            for (var x = title.Rect.Left + w.X; x < title.Rect.Left + w.X + w.Width; x += 2)
            {
                for (var y = title.Rect.Top + l.Baseline - title.Block.FontSize * 0.6f; y < title.Rect.Top + l.Baseline; y += 2)
                {
                    sum += SlideTheme.Luminance(Pixel(frame, (int)x, (int)y));
                    n++;
                }
            }
            return sum / n;
        }
        Assert.True(Brightness(0) > Brightness(3) + 0.05, $"{Brightness(0)} vs {Brightness(3)}");
    }

    [Fact]
    public void Morph_MovesMatchedElementsBetweenSlides()
    {
        var theme = RenderTheme.Resolve("midnight");
        var a = new SlideDefinition { Layout = "hero", Elements = [new SlideElement { Verb = "title", Text = "Merge tabs", Id = "t" }] };
        var b = new SlideDefinition
        {
            Layout = "title", MorphFromPrevious = true, TransitionDurationSeconds = 1.0,
            Elements = [new SlideElement { Verb = "title", Text = "Merge tabs", Id = "t" }, new SlideElement { Verb = "subtitle", Text = "New" }],
        };
        var st = SlideTheme.For(theme, 1280, 720);
        var pairs = SlideMorpher.MatchNodes(SlideLayouts.Build(a, st), SlideLayouts.Build(b, st));
        var pair = Assert.Single(pairs);
        Assert.Equal("id:t", pair.Key);
        var mid = SlideMorpher.InterpolateRect(pair.From.Rect, pair.To.Rect, 0.5);
        Assert.InRange(mid.MidX, Math.Min(pair.From.Rect.MidX, pair.To.Rect.MidX), Math.Max(pair.From.Rect.MidX, pair.To.Rect.MidX));

        // Mid-morph frame differs from both the start and the settled end.
        var f0 = SlideCompositor.RenderSlideToFrame(b, 640, 360, 0.0, theme, previousSlide: a);
        var fm = SlideCompositor.RenderSlideToFrame(b, 640, 360, 0.5, theme, previousSlide: a);
        var f1 = SlideCompositor.RenderSlideToFrame(b, 640, 360, 1.5, theme, previousSlide: a);
        Assert.NotEqual(f0.BgraPixels, fm.BgraPixels);
        Assert.NotEqual(fm.BgraPixels, f1.BgraPixels);
    }

    [Fact]
    public void Export_WaitsForLongStaggers_AndReportsWarnings()
    {
        var slide = new SlideDefinition
        {
            Layout = "feature",
            DurationSeconds = 2.0,
            Elements =
            [
                new SlideElement { Verb = "title", Text = "Short slide, long stagger" },
                new SlideElement { Verb = "bullets", Items = ["one", "two", "three", "four", "five"] },
                new SlideElement { Verb = "logo", Text = "does-not-exist.svg" },
            ],
            Animations = [new SlideAnimationRule("bullets", "rise", 0.5, 0.2, "items", 0.4)],
        };
        var theme = RenderTheme.Resolve("midnight");
        Assert.True(SlideExporter.SettledTime(slide, 1280, 720, theme) >= 0.2 + 4 * 0.4 + 0.5);
        var dir = Path.Combine(Path.GetTempPath(), "stagecraft-export-" + Guid.NewGuid().ToString("N"));
        try
        {
            var hero = new SlideDefinition { Layout = "hero", Elements = [new SlideElement { Verb = "title", Text = "x" }, new SlideElement { Verb = "logo", Text = "missing-logo.svg" }] };
            var result = SlideExporter.ExportDeck([slide, hero], dir, 640, 360);
            Assert.Equal(2, result.PngPaths.Count);
            Assert.Contains(result.Warnings, w => w.Contains("missing-logo.svg", StringComparison.Ordinal));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void AllLayouts_RenderInEveryAspect_WithoutThrowing()
    {
        var theme = RenderTheme.Resolve("daylight");
        foreach (var layout in SlideLayouts.Names)
        {
            foreach (var (w, h) in new[] { (640, 360), (400, 400), (360, 640) })
            {
                var slide = GoldenDecks.For(layout);
                var f = SlideCompositor.RenderSlideToFrame(slide, w, h, 0.4, theme);
                Assert.Equal(w * h * 4, f.BgraPixels.Length);
            }
        }
    }
}
