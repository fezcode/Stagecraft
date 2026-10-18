namespace Stagecraft.Studio.Workspace;

public sealed record ScriptTemplate(string Id, string Name, string Description, string Text)
{
    /// <summary>Always <c>\n</c>, whatever line endings the source file was checked out with.</summary>
    public string Text { get; } = Text.ReplaceLineEndings("\n");
}

/// <summary>Starting points for a new script (spec 05 §4.1). Each one checks clean; tests keep it that way.</summary>
public static class ScriptTemplates
{
    public static readonly ScriptTemplate FeatureDemo = new(
        "feature-demo",
        "Feature demo",
        "A title slide, then the app with a zoom and a caption on the important click.",
        """
        title "My app — a new feature"
        canvas 1920x1080 fps 60
        use preset "screen-studio"

        # Point launch at your app, or use `attach` for a running copy.
        target "app" {
          launch r"C:\Path\To\App.exe"
          window title ~ "App"
          ready when window "App" open timeout 20s
        }

        scene "Intro" {
          slide hero 3s {
            kicker "Version 1.0"
            title "A new feature"
            subtitle "What it does, in one sentence."
          }
        }

        scene "Show it" {
          move to (50%, 50%)
          together {
            zoom to (50%, 50%) 1.6x 0.8s
            caption "The one thing to notice" 2.5s
          }
          click (50%, 50%)
          wait 1s
          zoom out 0.6s
        }
        """);

    public static readonly ScriptTemplate BeforeAfter = new(
        "before-after",
        "Before and after",
        "Two scenes that show the old behaviour and the fix, with a split slide between them.",
        """
        title "Fixed: the thing that went wrong"
        canvas 1920x1080 fps 60
        use preset "screen-studio"

        target "app" {
          attach
          window title ~ "App"
        }

        scene "Before" {
          caption "Before: what used to happen" 2.5s
          wait 1s
        }

        scene "After" transition fade 0.4s {
          slide split 3s {
            left { label "Before" }
            right { label "After" }
          }
          caption "After: what happens now" 2.5s
          wait 1s
        }
        """);

    public static readonly ScriptTemplate ReadmeGif = new(
        "readme-gif",
        "README GIF",
        "A short, small loop tuned for a README: 960 px wide, 15 fps.",
        """
        title "Quick demo"
        canvas 1280x720 fps 30
        use preset "docs-gif"

        target "app" {
          attach
          window title ~ "App"
        }

        scene "Quick demo" {
          keycast on
          keys ctrl+k
          type "hello" 60ms/char
          wait 1s
        }
        """);

    public static IReadOnlyList<ScriptTemplate> All { get; } = [FeatureDemo, BeforeAfter, ReadmeGif];
}
