using Stagecraft.Lang.Text;
using Stagecraft.Slides.Model;
using Xunit;

namespace Stagecraft.Slides.Tests;

public sealed class SlideParserTests
{
    [Fact]
    public void OverlayOptions_ComeFromBoundValues()
    {
        var slide = TestScripts.Slide("""
            slide feature 3s over position top height 40% width 60% {
              title "Drag panes by their header" ; bullets [ "Drop on any edge" ]
            }
            """);
        Assert.True(slide.IsOverlay);
        Assert.Equal("top", slide.OverlayPosition);
        Assert.Equal(40.0, slide.OverlayHeightPercent, 3);
        Assert.Equal(60.0, slide.OverlayWidthPercent!.Value, 3);
        Assert.Equal(3.0, slide.DurationSeconds, 3);
    }

    [Fact]
    public void TitleShorthand_BecomesTitleElement()
    {
        var slide = TestScripts.Slide("""slide title "Chapter two" 2s""");
        Assert.Equal("title", slide.Layout);
        Assert.Equal("Chapter two", slide.FirstElement("title")?.Text);
        Assert.Equal(2.0, slide.DurationSeconds, 3);
    }

    [Fact]
    public void SplitSides_RecoverMediaWrittenOnTheLabelLine()
    {
        var slide = TestScripts.Slide("""
            slide split 4s {
              left  { label "Before"  media frame at take 1.0s }
              right { label "After"   media frame at take 9.5s crop rect(ui:"api") rounded 12 shadow soft }
              divider animate wipe
            }
            """);
        var left = slide.FirstElement("left")!;
        Assert.Equal("Before", left.Child("label")?.Text);
        Assert.Equal(1.0, left.Child("media")!.Media!.TakeSeconds!.Value, 3);

        var right = slide.FirstElement("right")!.Child("media")!.Media!;
        Assert.Equal(9.5, right.TakeSeconds!.Value, 3);
        Assert.Equal("ui:\"api\"", right.CropTarget);
        Assert.Equal(12f, right.Rounded);
        Assert.Equal("soft", right.Shadow);

        Assert.Contains(slide.Animations, a => a.Target == "divider" && a.Kind == "wipe");
        Assert.Empty(slide.Warnings);
    }

    [Fact]
    public void FeatureSlide_ParsesIconChipMediaAndExplicitCrop()
    {
        var slide = TestScripts.Slide("""
            slide feature 4s {
              icon     lucide:"git-merge"
              title    "Merge tabs"
              bullets  [ "Drop a tab on the middle of another", "Or: Merge Into on the tab menu" ]
              chip     keys:"ctrl+shift+p" label "Merge This Tab Into"
              media    frame at take 6.2s crop rect(10, 20, 640, 360) rounded 12 shadow soft
              animate  bullets rise stagger 120ms
            }
            """);
        Assert.Equal("lucide:git-merge", slide.FirstElement("icon")?.Icon);
        var chip = slide.FirstElement("chip")!;
        Assert.Equal("ctrl+shift+p", chip.KeysChord);
        Assert.Equal("Merge This Tab Into", chip.Label);
        var media = slide.FirstElement("media")!.Media!;
        Assert.Equal(6.2, media.TakeSeconds!.Value, 3);
        Assert.Equal([10, 20, 640, 360], media.CropRect);
        var rule = Assert.Single(slide.Animations);
        Assert.Equal("items", rule.StaggerMode);
        Assert.Equal(0.12, rule.StaggerStepSeconds, 3);
        Assert.Empty(slide.Warnings);
    }

    [Theory]
    [InlineData("background gradient radial accent paper", "gradient", "radial")]
    [InlineData("background gradient linear #101820 #304050 45deg", "gradient", "linear")]
    [InlineData("background mesh accent ink animate drift", "mesh", "linear")]
    public void Backgrounds_ParseKindAndShape(string line, string kind, string shape)
    {
        var slide = TestScripts.Slide($"slide hero {{\n title \"Hi\"\n {line}\n}}");
        Assert.Equal(kind, slide.Background.Kind);
        Assert.Equal(shape, slide.Background.GradientShape);
        Assert.Empty(slide.Warnings);
    }

    [Fact]
    public void ImageBackground_KeepsPathBlurAndKenBurns_NotColours()
    {
        var slide = TestScripts.Slide("slide hero {\n title \"Hi\"\n background image \"missing.png\" blur 8 ken-burns\n}");
        var bg = slide.Background;
        Assert.Equal("image", bg.Kind);
        Assert.Equal("missing.png", bg.AssetPath);
        Assert.Equal(8.0, bg.BlurRadius, 3);
        Assert.True(bg.KenBurns);
        Assert.Null(bg.Colors);
    }

    [Fact]
    public void UnknownBackgroundAndAnimation_AreReportedAsWarnings()
    {
        var slide = TestScripts.Slide("slide hero {\n title \"Hi\"\n background lava lamp\n animate title explode\n}");
        Assert.Equal("auto", slide.Background.Kind);
        Assert.Contains(slide.Warnings, w => w.Contains("lava", StringComparison.Ordinal));
        Assert.Contains(slide.Warnings, w => w.Contains("explode", StringComparison.Ordinal));
    }

    [Fact]
    public void Animations_MultipleRulesEasingsAndExit()
    {
        var slide = TestScripts.Slide("""
            slide hero 4s {
              title "Merge tabs. Move panes."
              animate title rise 600ms stagger words 60ms ease spring(170, 26)
              animate title shine 900ms delay 1.5s
              animate title exit slide-left 300ms
            }
            """);
        Assert.Equal(3, slide.Animations.Count);
        var rise = slide.Animations[0];
        Assert.Equal(("rise", 0.6, "words", 0.06), (rise.Kind, rise.DurationSeconds, rise.StaggerMode, rise.StaggerStepSeconds));
        Assert.Equal("spring(170,26)", rise.Easing);
        Assert.Equal(AnimationPhase.Emphasis, slide.Animations[1].Phase);
        Assert.Equal(1.5, slide.Animations[1].DelaySeconds, 3);
        Assert.Equal(AnimationPhase.Exit, slide.Animations[2].Phase);
    }

    [Fact]
    public void Ids_FromOptionOrFollowingStatement_SameOnBothParsePaths()
    {
        var check = TestScripts.Check("""
            slide hero 3s transition morph {
              title "Merge tabs" id "headline"
              subtitle "Nothing restarts"
              id "sub"
            }
            """);
        var stmt = Assert.Single(TestScripts.SlideStatements(check));
        var bound = SlideParser.FromBoundStatement(stmt);
        var logged = SlideParser.FromDirectiveEvent(TestScripts.ToDirective(stmt));
        foreach (var slide in new[] { bound, logged })
        {
            Assert.Equal("headline", slide.FirstElement("title")?.Id);
            Assert.Equal("sub", slide.FirstElement("subtitle")?.Id);
            Assert.True(slide.MorphFromPrevious);
        }
    }

    [Fact]
    public void DirectivePath_MatchesBoundPath_ForTheSpecExample()
    {
        var check = TestScripts.Check("""
            slide feature 3s over position top height 30% {
              icon lucide:"git-merge" ; title "Drop a tab on the middle of another"
              chip keys:"ctrl+shift+p" label "Merge"
            }
            slide split 4s {
              left  { label "Before"  media frame at take 1.0s }
              right { label "After"   media frame at take 9.5s }
            }
            """);
        foreach (var stmt in TestScripts.SlideStatements(check))
        {
            var bound = SlideParser.FromBoundStatement(stmt);
            var logged = SlideParser.FromDirectiveEvent(TestScripts.ToDirective(stmt));
            Assert.Equal(bound.Layout, logged.Layout);
            Assert.Equal(bound.IsOverlay, logged.IsOverlay);
            Assert.Equal(bound.OverlayPosition, logged.OverlayPosition);
            Assert.Equal(bound.OverlayHeightPercent, logged.OverlayHeightPercent, 3);
            Assert.Equal(bound.Elements.Select(e => e.Verb), logged.Elements.Select(e => e.Verb));
            Assert.Equal(
                bound.Elements.SelectMany(e => e.Children).Select(c => c.Media?.TakeSeconds),
                logged.Elements.SelectMany(e => e.Children).Select(c => c.Media?.TakeSeconds));
        }
    }

    [Fact]
    public void GroupsAndFreePlacement()
    {
        var slide = TestScripts.Slide("""
            slide blank 3s {
              text "Ship it" at (30%, 40%) size (40%, 10%) align top-left rotate 4deg z 2 style display
              shape circle at (70%, 50%) size (10%, 10%) fill accent
              group { icon lucide:"rocket" ; title "Fast" ; body "Starts in 80 ms" }
            }
            """);
        var text = slide.FirstElement("text")!;
        Assert.Equal("Ship it", text.Text);
        Assert.Equal((30.0, 40.0, 40.0, 10.0), (text.Placement!.XPercent!.Value, text.Placement.YPercent!.Value, text.Placement.WidthPercent!.Value, text.Placement.HeightPercent!.Value));
        Assert.Equal(("top-left", 4f, 2), (text.Placement.Align, text.Placement.RotateDegrees, text.Placement.Z));
        Assert.Equal("display", text.SizeRole);
        Assert.Equal("circle", slide.FirstElement("shape")!.ShapeKind);
        var group = slide.FirstElement("group")!;
        Assert.Equal(["icon", "title", "body"], group.Children.Select(c => c.Verb));
        Assert.Empty(slide.Warnings);
    }

    [Fact]
    public void CodeElement_KeepsLanguageAndHighlights()
    {
        var slide = TestScripts.Slide("slide code 3s {\n title \"Config\"\n code \"let a = 1\\nlet b = 2\" lang rust highlight [ 2 ]\n}");
        var code = slide.FirstElement("code")!;
        Assert.Equal("rust", code.CodeLanguage);
        Assert.Equal([2], code.HighlightLines);
    }

    [Fact]
    public void DeckImport_InsertsSlidesFromAnotherFile()
    {
        var deckPath = Path.Combine(Path.GetDirectoryName(TestScripts.ScriptPath)!, "intro.deck.stage");
        var deck = "target \"app\" { attach }\nscene \"Deck\" {\n slide hero \"From the deck\" 2s\n}\n";
        var files = new Dictionary<string, string> { [deckPath] = deck };
        var check = TestScripts.Check("deck \"intro.deck.stage\"\nslide end \"Bye\" 2s", files);
        var all = new Dictionary<string, string>(files) { [TestScripts.ScriptPath] = "" };
        var slides = SlideParser.ExtractSlidesFromScript(check.Script, new InMemoryFileSystem(all), []);
        Assert.Equal(["hero", "end"], slides.Select(s => s.Layout));
        Assert.Equal("From the deck", slides[0].FirstElement("title")?.Text);
    }
}
