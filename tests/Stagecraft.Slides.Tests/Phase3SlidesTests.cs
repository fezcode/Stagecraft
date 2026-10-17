using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Text;
using Stagecraft.Render.Themes;
using Stagecraft.Slides.Animations;
using Stagecraft.Slides.Export;
using Stagecraft.Slides.Layouts;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Rendering;
using Xunit;

namespace Stagecraft.Slides.Tests;

public sealed class Phase3SlidesTests
{
    sealed class MemoryFs(Dictionary<string, string> files) : IFileSystem
    {
        public bool FileExists(string path) => files.ContainsKey(path);
        public string ReadAllText(string path) => files[path];
    }

    [Fact]
    public void SlideParser_ExtractsHeroFeatureSplitStatsEndAndOverlaySlides_FromStageScript()
    {
        const string source = """
            target "clockt" { attach }
            scene "Demo" {
                slide hero 3.5s transition zoom-blur {
                    kicker "clockt 0.5.27"
                    title "Merge tabs. Move panes."
                    subtitle "Two tabs become one — and nothing restarts."
                    background mesh accent ink animate drift
                    animate title rise 600ms stagger words 60ms
                    animate subtitle fade 400ms delay 500ms
                }
                slide feature 4s {
                    icon lucide:"git-merge"
                    title "Merge tabs"
                    bullets [ "Drop a tab on the middle of another", "Or: Merge Into on the tab menu" ]
                    chip keys:"ctrl+shift+p" label "Merge This Tab Into"
                    animate bullets rise stagger 120ms
                }
                slide stats 3s {
                    stat "0" label "shells restarted"
                    stat "3" label "ways to merge"
                    animate stats count-up
                }
                slide end 3s {
                    title "github.com/fezcode/clockt"
                    qr "https://github.com/fezcode/clockt"
                }
                slide feature 3s over position bottom height 34% {
                    title "Drag panes by their header"
                    bullets [ "Drop on any edge" ]
                }
            }
            """;

        var fs = new MemoryFs(new Dictionary<string, string> { ["demo.stage"] = source });
        var check = StageChecker.CheckFile("demo.stage", fs);
        Assert.False(check.HasErrors, string.Join("\n", check.Diagnostics));

        var slides = SlideParser.ExtractSlidesFromScript(check.Script);
        Assert.Equal(5, slides.Count);

        Assert.Equal("hero", slides[0].Layout);
        Assert.Equal("mesh", slides[0].Background.Kind);
        Assert.Equal("clockt 0.5.27", slides[0].FirstElement("kicker")?.Text);
        Assert.Equal("Merge tabs. Move panes.", slides[0].FirstElement("title")?.Text);

        Assert.Equal("feature", slides[1].Layout);
        Assert.Equal("lucide:git-merge", slides[1].FirstElement("icon")?.Icon);
        Assert.Equal(2, slides[1].FirstElement("bullets")?.Items.Count);
        Assert.Equal("ctrl+shift+p", slides[1].FirstElement("chip")?.KeysChord);

        Assert.Equal("stats", slides[2].Layout);
        Assert.Equal(2, slides[2].ElementsOf("stat").Count());

        Assert.Equal("end", slides[3].Layout);
        Assert.Equal("https://github.com/fezcode/clockt", slides[3].FirstElement("qr")?.Text);

        Assert.True(slides[4].IsOverlay);
        Assert.Equal("bottom", slides[4].OverlayPosition);
        Assert.Equal(34.0, slides[4].OverlayHeightPercent, 2);
    }

    [Fact]
    public void SlideLayoutEngine_AndCompositor_RenderAllElevenLayoutsAcrossThemesAndAspects()
    {
        string[] layouts = ["hero", "feature", "split", "steps", "grid", "code", "quote", "stats", "timeline", "end", "blank"];
        string[] themes = ["midnight", "daylight"];
        (int W, int H)[] sizes = [(640, 360), (400, 400), (360, 640)];

        foreach (var layoutName in layouts)
        {
            var slide = new SlideDefinition
            {
                Layout = layoutName,
                DurationSeconds = 3.0,
                Background = new SlideBackgroundSpec(layoutName == "hero" ? "mesh" : "gradient", ["accent", "paper"], "drift"),
                Elements =
                [
                    new SlideElement { Verb = "kicker", Text = "v1.0" },
                    new SlideElement { Verb = "title", Text = $"Layout {layoutName}" },
                    new SlideElement { Verb = "subtitle", Text = "Subtitle text" },
                    new SlideElement { Verb = "bullets", Items = ["Step one", "Step two", "Step three"] },
                    new SlideElement { Verb = "quote", Text = "Deterministic demo videos." },
                    new SlideElement { Verb = "author", Text = "Stagecraft" },
                    new SlideElement { Verb = "code", Text = "+ added line\n- removed line\n  normal line", HighlightLines = [1] },
                    new SlideElement { Verb = "stat", Text = "100%", Label = "Deterministic" },
                    new SlideElement { Verb = "stat", Text = "60fps", Label = "Smooth" },
                    new SlideElement { Verb = "qr", Text = "https://github.com/fezcode/Stagecraft" },
                    new SlideElement { Verb = "left", Label = "Before", Children = [new SlideElement { Verb = "label", Text = "Before" }] },
                    new SlideElement { Verb = "right", Label = "After", Children = [new SlideElement { Verb = "label", Text = "After" }] },
                ],
            };

            foreach (var themeName in themes)
            {
                var theme = RenderTheme.Resolve(themeName);
                foreach (var (w, h) in sizes)
                {
                    var f0 = SlideCompositor.RenderSlideToFrame(slide, w, h, 0.05, theme);
                    var fMid = SlideCompositor.RenderSlideToFrame(slide, w, h, 0.30, theme);
                    var fSettled = SlideCompositor.RenderSlideToFrame(slide, w, h, 2.00, theme);
                    Assert.Equal(w, f0.Width);
                    Assert.Equal(h, fMid.Height);
                    Assert.Equal(w * h * 4, fSettled.BgraPixels.Length);
                }
            }
        }
    }

    [Fact]
    public void SlideAnimationEngine_EvaluatesEntrancesCountUpTypewriterScrambleAndExitFade()
    {
        var slide = new SlideDefinition
        {
            Layout = "stats",
            DurationSeconds = 3.0,
            Animations =
            [
                new SlideAnimationRule("title", "typewriter", DurationSeconds: 1.0),
                new SlideAnimationRule("subtitle", "scramble", DurationSeconds: 1.0),
                new SlideAnimationRule("stats", "count-up", DurationSeconds: 1.0),
            ],
        };

        var titleMid = SlideAnimationEngine.Evaluate(slide, "title", null, 0.5, 3.0);
        Assert.Equal("Hello", SlideAnimationEngine.FormatAnimatedText("Hello World", titleMid)[..5]);

        var subMid = SlideAnimationEngine.Evaluate(slide, "subtitle", null, 0.5, 3.0);
        var scrambled = SlideAnimationEngine.FormatAnimatedText("Merge tabs", subMid);
        Assert.Equal(10, scrambled.Length);
        Assert.StartsWith("Merge", scrambled, StringComparison.Ordinal);

        var statMid = SlideAnimationEngine.Evaluate(slide, "stat", null, 0.5, 3.0);
        var counted = SlideAnimationEngine.FormatCountUpStat("100%", statMid.CountUpFactor);
        Assert.EndsWith("%", counted, StringComparison.Ordinal);
        Assert.NotEqual("0%", counted);

        // Near slide end (t = 2.90 of 3.0s): automatic 250ms exit fade reduces opacity
        var endState = SlideAnimationEngine.Evaluate(slide, "title", null, 2.90, 3.0);
        Assert.True(endState.Opacity < 0.5f && endState.Opacity > 0.0f);
    }

    [Fact]
    public void SlideMorpher_MatchesElementsByIdAndBySameSlotAndText()
    {
        var slideA = new SlideDefinition
        {
            Layout = "hero",
            Elements =
            [
                new SlideElement { Verb = "title", Id = "main-heading", Text = "Before Morph" },
                new SlideElement { Verb = "kicker", Text = "clockt 0.5.27" },
            ],
        };
        var slideB = new SlideDefinition
        {
            Layout = "feature",
            MorphFromPrevious = true,
            Elements =
            [
                new SlideElement { Verb = "title", Id = "main-heading", Text = "After Morph" },
                new SlideElement { Verb = "kicker", Text = "clockt 0.5.27" },
            ],
        };

        var matches = SlideMorpher.MatchElements(slideA, slideB);
        Assert.Equal(2, matches.Count);
        Assert.Contains(matches, m => m.Key == "id:main-heading");
        Assert.Contains(matches, m => m.Key == "kicker:clockt 0.5.27");
    }

    [Fact]
    public void SlideCompositor_AutoShrinksOverflowingText_AndEmitsWarning_AndExportsPngAndPdf()
    {
        var slide = new SlideDefinition
        {
            Layout = "hero",
            DurationSeconds = 2.0,
            Elements =
            [
                new SlideElement
                {
                    Verb = "title",
                    Text = "An extraordinarily long hero headline that definitely exceeds the single-line slot width of a small canvas and must auto-shrink cleanly",
                },
            ],
        };

        var warnings = new List<string>();
        var theme = RenderTheme.Resolve("midnight");
        _ = SlideCompositor.RenderSlideToFrame(slide, 480, 270, 1.0, theme, warningsOut: warnings);
        Assert.NotEmpty(warnings);
        Assert.Contains("auto-shrunk", warnings[0], StringComparison.OrdinalIgnoreCase);

        var tempDir = Path.Combine(Path.GetTempPath(), "stagecraft-slides-" + Guid.NewGuid().ToString("N"));
        try
        {
            var export = SlideExporter.ExportDeck([slide], tempDir, 480, 270, "midnight", exportPng: true, exportPdf: true);
            Assert.Single(export.PngPaths);
            Assert.True(File.Exists(export.PngPaths[0]));
            Assert.NotNull(export.PdfPath);
            Assert.True(File.Exists(export.PdfPath!));
            Assert.True(new FileInfo(export.PdfPath!).Length > 100);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
