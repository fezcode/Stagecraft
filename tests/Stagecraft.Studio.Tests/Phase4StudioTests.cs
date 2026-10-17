using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Stagecraft.Runner.Picker;
using Stagecraft.Studio.Project;
using Stagecraft.Studio.ViewModels;
using Stagecraft.Studio.Views;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(Stagecraft.Studio.Tests.StudioTestAppBuilder))]

namespace Stagecraft.Studio.Tests;

public static class StudioTestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions
            {
                UseHeadlessDrawing = true,
            });
}

public sealed class Phase4StudioTests
{
    [Fact]
    public void StudioProject_CreateNew_WritesConfigGitignoreAndTemplateScript()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "stagecraft-studio-proj-" + Guid.NewGuid().ToString("N"));
        try
        {
            var proj = StudioProject.CreateNew(tempDir, "feature-demo", "merge-and-drag.stage");
            Assert.True(File.Exists(proj.ConfigFilePath));
            Assert.True(File.Exists(Path.Combine(tempDir, ".gitignore")));

            var gitignore = File.ReadAllText(Path.Combine(tempDir, ".gitignore"));
            Assert.Contains("takes/", gitignore, StringComparison.Ordinal);
            Assert.Contains("out/", gitignore, StringComparison.Ordinal);

            var scripts = proj.DiscoverStageScripts();
            Assert.Single(scripts);
            Assert.EndsWith("merge-and-drag.stage", scripts[0], StringComparison.OrdinalIgnoreCase);

            foreach (var tpl in new[] { "feature-demo", "bugfix-before-after", "readme-gif" })
            {
                var checkEditor = new EditorViewModel { Text = StudioProject.GetTemplateText(tpl) };
                Assert.Empty(checkEditor.Diagnostics);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void EditorViewModel_ProvidesLiveDiagnosticsQuickFixesCompletionsHoverDocsAndOutline()
    {
        var editor = new EditorViewModel
        {
            Text = """
                target "clockt" { attach }
                marker @saveBtn = ui:"Save"
                scene "Main" {
                    clikc @saveBtn
                }
                """,
        };

        // Typo `clikc` produces a diagnostic with a quick fix -> `click`
        Assert.NotEmpty(editor.Diagnostics);
        var typoDiag = editor.Diagnostics[0];
        Assert.NotEmpty(editor.GetQuickFixes(typoDiag));

        var applied = editor.ApplyQuickFix(typoDiag, 0);
        Assert.True(applied);
        Assert.Empty(editor.Diagnostics);
        Assert.Contains("click @saveBtn", editor.Text, StringComparison.Ordinal);

        // Outline syncs scene and child statement
        Assert.Single(editor.Outline);
        Assert.Equal("Main", editor.Outline[0].Title);
        Assert.Single(editor.Outline[0].Children);

        // Register known UIA names and query completions
        editor.RegisterKnownUiaNames(["Merge Into", "Terminal Tab"]);
        var uiaCompletions = editor.GetCompletions("Merge");
        Assert.Contains(uiaCompletions, c => c.InsertText == "ui:\"Merge Into\"");

        var markerCompletions = editor.GetCompletions("@save");
        Assert.Contains(markerCompletions, c => c.InsertText == "@saveBtn");

        // Hover documentation from StatementRegistry
        var hover = editor.GetHoverDocumentation("click");
        Assert.NotNull(hover);
        Assert.Contains("click", hover!, StringComparison.OrdinalIgnoreCase);

        // Format document
        Assert.True(editor.FormatDocument());
    }

    [Fact]
    public void TimelineViewModel_WritesRenderDirectiveEditsBackToScript_RefusesLiveActionEdits_AndDetectsDrift()
    {
        var editor = new EditorViewModel
        {
            Text = """
                target "clockt" { attach }
                scene "Main" {
                  click (200, 200)
                  zoom to (400, 300) by 1.8x 500ms
                  caption "Hello Studio" 2s
                }
                """,
        };

        var timeline = new TimelineViewModel(editor);
        var clickBlock = timeline.Blocks.First(b => b.Verb == "click");
        var zoomBlock = timeline.Blocks.First(b => b.Verb == "zoom to");
        var captionBlock = timeline.Blocks.First(b => b.Verb == "caption");

        // Live action is read-only on timeline; render directives are editable
        Assert.False(clickBlock.CanEditOnTimeline);
        Assert.True(zoomBlock.CanEditOnTimeline);
        Assert.True(captionBlock.CanEditOnTimeline);

        Assert.False(timeline.ResizeRenderDirective(clickBlock.Id, 1.5));

        // Resize zoom duration from 500ms -> 1.25s: writes back to script text without re-recording
        Assert.True(timeline.ResizeRenderDirective(zoomBlock.Id, 1.25));
        Assert.Contains("1.25s", editor.Text, StringComparison.Ordinal);

        // Move caption to `at 0.8s`: writes back to script text
        Assert.True(timeline.MoveRenderDirective(captionBlock.Id, 0.8));
        Assert.Contains("at 800ms", editor.Text, StringComparison.Ordinal);

        // Attach recorded take events with one `click` live action -> no drift initially
        var takeEvents = new List<TakeEvent>
        {
            new StepBeginEvent { T = 0.0, Verb = "click" },
            new StepEndEvent { T = 0.2, Verb = "click", Status = "ok" },
        };
        timeline.LoadTakeEvents(takeEvents, 3.0);
        Assert.False(timeline.HasLiveActionDrift);

        // Now add a second live action (`type "hello"`) to the script -> drift banner appears!
        editor.Text = """
            target "clockt" { attach }
            scene "Main" {
              click (200, 200)
              type "hello"
              zoom to (400, 300) by 1.8x 1.25s
            }
            """;
        Assert.True(timeline.HasLiveActionDrift);
        Assert.Contains("live actions differ", timeline.LiveActionDriftBanner, StringComparison.Ordinal);
    }

    [Fact]
    public void PreviewViewModel_RendersHalfResWhileScrubbing_FullResWhenPaused_AndCachesFrames()
    {
        var preview = new PreviewViewModel
        {
            PresetName = "screen-studio",
            IsScrubbing = true,
        };

        var scrubFrame = preview.RenderFrameAt(1.0);
        Assert.Equal(480, scrubFrame.Width);
        Assert.Equal(270, scrubFrame.Height);
        Assert.Equal(0, preview.CacheHits);
        Assert.Equal(1, preview.CacheMisses);

        // Requesting the same frame hits the LRU cache
        _ = preview.RenderFrameAt(1.0);
        Assert.Equal(1, preview.CacheHits);

        // Full-res when paused + diagnostic overlays + A/B compare
        preview.IsScrubbing = false;
        preview.ShowSafeAreas = true;
        preview.ComparePresetName = "minimal";
        var fullFrame = preview.RenderFrameAt(1.0);
        Assert.Equal(960, fullFrame.Width);
        Assert.Equal(540, fullFrame.Height);
    }

    [Fact]
    public void PickerAndRunControls_ProposeSelectorsSaveMarkersAndGuardSelfCapture()
    {
        var editor = new EditorViewModel
        {
            Text = "target \"clockt\" { attach }\nscene \"Main\" {\n  click \n}",
            CaretLine = 3,
            CaretColumn = 9,
        };
        var timeline = new TimelineViewModel(editor);
        var picker = new PickerViewModel(editor);
        var runControls = new RunControlsViewModel(editor, timeline);

        var btnNode = new Stagecraft.Runner.Resolution.UiaElementNode(
            Name: "Merge Tab",
            AutomationId: "MergeBtn",
            ControlType: "Button",
            ClassName: "Button",
            Bounds: new Stagecraft.Timeline.PixelRect(100, 100, 80, 30));
        var rootNode = new Stagecraft.Runner.Resolution.UiaElementNode(
            Name: "Window",
            AutomationId: "RootWin",
            ControlType: "Window",
            ClassName: "Window",
            Bounds: new Stagecraft.Timeline.PixelRect(0, 0, 800, 600),
            Children: [btnNode]);
        var proposed = picker.HoverElement(btnNode, rootNode, new Stagecraft.Timeline.PixelPoint(140, 115));
        Assert.Equal("ui:\"Merge Tab\"", proposed);

        picker.SaveMarker("mergeBtn", proposed);
        Assert.Contains("marker @mergeBtn = ui:\"Merge Tab\"", editor.SidecarMarkersText, StringComparison.Ordinal);

        // Self-capture guard: Studio window on captured monitor triggers warning for monitor capture, not window capture
        var studioRect = new Stagecraft.Timeline.PixelRect(100, 100, 1280, 820);
        var monRect = new Stagecraft.Timeline.PixelRect(0, 0, 1920, 1080);
        Assert.True(runControls.CheckStudioWindowInCaptureBounds(studioRect, monRect, "monitor"));
        Assert.False(runControls.CheckStudioWindowInCaptureBounds(studioRect, monRect, "window"));
    }

    [AvaloniaFact]
    public void MainWindow_HeadlessUi_UpdatesOutlineDiagnosticsAndPreviewOnInteraction()
    {
        var vm = new StudioMainViewModel();
        var window = new MainWindow(vm);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(window.ScriptEditorTextBox.Text);
        Assert.Empty(vm.Editor.Diagnostics);
        Assert.NotNull(window.PreviewImage.Source);
        Assert.Contains("Problems: 0", window.StatusTextBlock.Text, StringComparison.Ordinal);
        Assert.Contains("Preset: screen-studio", window.StatusTextBlock.Text, StringComparison.Ordinal);

        // Edit script text in the UI TextBox -> Outline and Problems update live
        window.ScriptEditorTextBox.Text = """
            target "clockt" { attach }
            scene "Studio Headless Scene" {
              zoom to (300, 200) 1.5x 400ms
              caption "Live preview" 1.5s
            }
            """;
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(vm.Editor.Diagnostics);
        Assert.Single(vm.Editor.Outline);
        Assert.Equal("Studio Headless Scene", vm.Editor.Outline[0].Title);

        // Scrub playhead slider -> triggers Preview.RenderFrameAt
        window.PlayheadSlider.Value = 0.75;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0.75, vm.Preview.LastRenderedTimeSeconds, 2);

        // Start playback and step a frame -> advances playhead and updates mode
        window.StartPlaybackFromBeginning("Rehearse");
        window.StepPlaybackFrame(0.5);
        Assert.Equal(0.5, vm.Timeline.PlayheadSeconds, 2);
        Assert.Equal("Rehearse", vm.RunControls.CurrentRunMode);

        window.Close();
    }
}
