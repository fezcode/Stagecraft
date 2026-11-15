using Stagecraft.Slides.Model;

namespace Stagecraft.Slides.Tests;

/// <summary>One realistic slide per layout, used by the golden-frame and smoke tests.</summary>
static class GoldenDecks
{
    static SlideElement E(string verb, string text = "", string? label = null) => new() { Verb = verb, Text = text, Label = label };

    static SlideElement Group(string icon, string title, string body, string? label = null) => new()
    {
        Verb = "group",
        Children = [new SlideElement { Verb = "icon", Icon = icon }, E("title", title), E("body", body), .. label is null ? Array.Empty<SlideElement>() : [E("label", label)]],
    };

    public static SlideDefinition For(string layout) => layout switch
    {
        "hero" => new()
        {
            Layout = "hero", DurationSeconds = 3.5, Background = new SlideBackgroundSpec("mesh", ["accent", "ink"], "drift"),
            Elements = [E("kicker", "clockt 0.5.27"), E("title", "Merge tabs. Move panes."), E("subtitle", "Two tabs become one — and no shell restarts.")],
        },
        "title" => new() { Layout = "title", Elements = [E("kicker", "Part 2"), E("title", "Panes that move"), E("subtitle", "Drag any pane by its header.")] },
        "feature" => new()
        {
            Layout = "feature", DurationSeconds = 4,
            Elements =
            [
                new SlideElement { Verb = "icon", Icon = "lucide:git-merge" }, E("title", "Merge tabs"),
                new SlideElement { Verb = "bullets", Items = ["Drop a tab on the middle of another", "Or: Merge Into on the tab menu"] },
                new SlideElement { Verb = "chip", KeysChord = "ctrl+shift+p", Label = "Merge This Tab Into…" },
                new SlideElement { Verb = "media", Media = new SlideMediaSpec { Kind = "frame", TakeSeconds = 6.2 } },
            ],
        },
        "split" => new()
        {
            Layout = "split", DurationSeconds = 4,
            Elements =
            [
                new SlideElement { Verb = "left", Children = [E("label", "Before"), new SlideElement { Verb = "media", Media = new SlideMediaSpec { TakeSeconds = 1 } }] },
                new SlideElement { Verb = "right", Children = [E("label", "After"), new SlideElement { Verb = "media", Media = new SlideMediaSpec { TakeSeconds = 9.5 } }] },
            ],
        },
        "steps" => new()
        {
            Layout = "steps", DurationSeconds = 4,
            Elements = [E("title", "Three steps"), Group("lucide:download", "Install", "winget install clockt"), Group("lucide:terminal", "Open tabs", "Start your shells."), Group("lucide:git-merge", "Merge", "Drop one onto another.")],
        },
        "grid" => new()
        {
            Layout = "grid", DurationSeconds = 4,
            Elements = [E("title", "Built for long-running shells"), Group("lucide:zap", "Instant", "Nothing restarts."), Group("lucide:history", "History kept", "Scrollback survives."), Group("lucide:keyboard", "Keyboard first", "Every action has a chord."), Group("lucide:shield-check", "Isolated", "Own environment per pane.")],
        },
        "cards" => new()
        {
            Layout = "cards", DurationSeconds = 4,
            Elements = [E("title", "Why clockt"), Group("lucide:zap", "Fast.", "Opens in under a second."), Group("lucide:shield-check", "Private.", "Nothing leaves your machine."), Group("lucide:heart", "Free.", "No account, no ads.")],
        },
        "code" => new()
        {
            Layout = "code", DurationSeconds = 4,
            Elements = [E("title", "Script it"), new SlideElement { Verb = "code", Text = "for tab in clockt.tabs(\"worker*\"):\n    tab.merge_into(\"api\")\n- clockt.restart(\"api\")\n+ clockt.focus(\"api\")", CodeLanguage = "python", HighlightLines = [2] }],
        },
        "quote" => new() { Layout = "quote", Elements = [E("quote", "Merging tabs is the feature I did not know I needed."), E("author", "Ada Park — platform engineer")] },
        "stats" => new() { Layout = "stats", Elements = [new SlideElement { Verb = "stat", Text = "0", Label = "shells restarted" }, new SlideElement { Verb = "stat", Text = "3", Label = "ways to merge" }] },
        "timeline" => new()
        {
            Layout = "timeline", DurationSeconds = 4,
            Elements = [E("title", "Road to 1.0"), Group("lucide:circle", "0.4", "Split panes", "May 2026"), Group("lucide:circle", "0.5", "Merge tabs", "Oct 2026"), Group("lucide:circle", "1.0", "Plugins", "2027")],
        },
        "end" => new() { Layout = "end", Elements = [E("title", "github.com/fezcode/clockt"), E("subtitle", "Free and open source."), E("qr", "https://github.com/fezcode/clockt"), E("label", "@fezcode")] },
        _ => new()
        {
            Layout = "blank",
            Elements =
            [
                new SlideElement { Verb = "text", Text = "Free placement", SizeRole = "display", Placement = new SlidePlacement { XPercent = 50, YPercent = 32, WidthPercent = 80 } },
                new SlideElement { Verb = "shape", ShapeKind = "circle", FillColor = "accent", Placement = new SlidePlacement { XPercent = 35, YPercent = 68, WidthPercent = 12, HeightPercent = 20 } },
                new SlideElement { Verb = "shape", ShapeKind = "rect", FillColor = "accent2", Placement = new SlidePlacement { XPercent = 65, YPercent = 68, WidthPercent = 12, HeightPercent = 20, RotateDegrees = 8 } },
            ],
        },
    };
}
