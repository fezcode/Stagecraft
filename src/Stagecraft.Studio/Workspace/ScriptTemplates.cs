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

    public static readonly ScriptTemplate KeyCards = new(
        "key-cards",
        "Key cards pitch",
        "Particle-backed title, key-point cards that swoop in, a punch zoom on the app and a burst to finish.",
        """
        title "My app — why it matters"
        canvas 1920x1080 fps 60
        use preset "screen-studio"

        target "app" {
          attach
          window title ~ "App"
        }

        scene "Intro" {
          slide hero 3s transition zoom-blur {
            kicker "Introducing"
            title "My app"
            subtitle "One sentence about what it does."
            background particles warp count 60 speed 1.2
          }
          slide cards 4s transition push-left {
            kicker "Why switch"
            title "Three reasons"
            background particles sparks
            group { icon lucide:"zap" ; title "Fast." ; body "Opens in under a second." }
            group { icon lucide:"shield-check" ; title "Private." ; body "Nothing leaves your machine." }
            group { icon lucide:"heart" ; title "Free." ; body "No account, no trial, no ads." }
          }
          slide cards 4s transition push-left {
            title "Built for teams"
            background particles constellation
            group { icon lucide:"users" ; label "Share" ; title "One link" ; body "Invite anyone in a click." }
            group { icon lucide:"git-branch" ; label "Track" ; title "Every change" ; body "Full history, always." }
            group { icon lucide:"plug" ; label "Connect" ; title "Your tools" ; body "Works with what you use." }
            group { icon lucide:"lock" ; label "Control" ; title "Your rules" ; body "Roles and permissions." }
          }
        }

        scene "See it" transition fade 0.4s {
          cursor arrow-neon trail on
          effect click-pulse
          move to (50%, 50%)
          zoom punch (50%, 50%) 1.8x hold 1s
          click (50%, 50%)
          wait 1s
          zoom drift 1.1x 4s
          wait 2s
        }

        scene "Outro" transition fade 0.4s {
          slide end 3s {
            title "Try it today"
            background particles burst
          }
        }
        """);

    public static IReadOnlyList<ScriptTemplate> All { get; } = [FeatureDemo, BeforeAfter, ReadmeGif, KeyCards];
}
