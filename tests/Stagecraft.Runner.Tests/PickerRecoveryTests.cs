using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Picker;
using Stagecraft.Runner.Resolution;
using Stagecraft.Runner.Win32;
using Stagecraft.Timeline;
using Xunit;

public class PickerRecoveryTests
{
    sealed class Events(params PickInputEvent[] events) : IPickInputSource
    {
        readonly Queue<PickInputEvent> queue = new(events);

        public PickInputEvent? NextEvent() => queue.Count > 0 ? queue.Dequeue() : null;
    }

    sealed class NoOverlay : IHighlightOverlay
    {
        public Task HighlightAsync(PixelRect screenRect, string label, double durationSeconds = 0.25, CancellationToken ct = default) => Task.CompletedTask;
    }

    sealed class RecordingPickOverlay : IPickOverlay
    {
        public List<(PixelPoint Cursor, PixelRect? Element)> Shown { get; } = [];
        public int Hidden { get; private set; }

        public void Show(PixelPoint cursor, PixelRect? element) => Shown.Add((cursor, element));

        public void Hide() => Hidden++;

        public void Dispose() { }
    }

    static UiaElementNode Window(params UiaElementNode[] children) =>
        new("clockt", "root", "Window", "Win", new PixelRect(100, 200, 800, 600), RuntimeId: "42.1", Children: children);

    [Fact]
    public void Proposer_matches_a_separate_snapshot_of_the_hit_element_by_runtime_id()
    {
        var tree = Window(
            new UiaElementNode("Close", null, "Button", "Btn", new PixelRect(110, 210, 16, 16), RuntimeId: "42.7"),
            new UiaElementNode("Close", null, "Button", "Btn", new PixelRect(300, 210, 16, 16), RuntimeId: "42.8"));
        // GetElementAtPoint returns its own snapshot: equal data, different object.
        var hit = tree.ChildNodes[1] with { };

        Assert.Equal("ui[type=Button, name=\"Close\"] #2", SelectorProposer.ProposeSelector(hit, tree));
    }

    [Fact]
    public void Proposer_writes_automation_ids_in_attribute_form_the_language_accepts()
    {
        var tree = Window(
            new UiaElementNode("", "closeBtn", "Button", "Btn", new PixelRect(110, 210, 16, 16), RuntimeId: "42.7"),
            new UiaElementNode("", "other", "Button", "Btn", new PixelRect(300, 210, 16, 16), RuntimeId: "42.8"));

        Assert.Equal("ui[id=\"closeBtn\"]", SelectorProposer.ProposeSelector(tree.ChildNodes[0] with { }, tree));
    }

    [Fact]
    public void Markers_editor_keeps_comments_and_other_content_and_replaces_markers_in_place()
    {
        var initial = "# Markers for the merge demo\n\nmarker @drop = (10, 20)   # tuned by hand\n\n# zebra is the last one\nmarker @zebra = (100, 200)\n";

        var replaced = MarkersFileEditor.UpsertMarkerInContent(initial, "drop", "(12, 24)");
        Assert.Equal("# Markers for the merge demo\n\nmarker @drop = (12, 24)   # tuned by hand\n\n# zebra is the last one\nmarker @zebra = (100, 200)\n", replaced);

        var inserted = MarkersFileEditor.UpsertMarkerInContent(replaced, "@middle", "ui:\"web\"");
        Assert.Equal("# Markers for the merge demo\n\nmarker @drop = (12, 24)   # tuned by hand\nmarker @middle = ui:\"web\"\n\n# zebra is the last one\nmarker @zebra = (100, 200)\n", inserted);
    }

    [Fact]
    public void Markers_editor_appends_to_an_empty_or_comment_only_file()
    {
        Assert.Equal("marker @a = (1, 2)\n", MarkersFileEditor.UpsertMarkerInContent("", "a", "(1, 2)"));
        Assert.Equal("# picked\nmarker @a = (1, 2)\n", MarkersFileEditor.UpsertMarkerInContent("# picked\n", "a", "(1, 2)"));
    }

    [Fact]
    public void Pick_refuses_an_element_outside_the_target_window_with_STG2110()
    {
        var uia = new InMemoryUiaBackend();
        uia.SetWindowRoot(0x1001, Window(new UiaElementNode("web", "t1", "TabItem", "Tab", new PixelRect(120, 230, 80, 28), RuntimeId: "42.2")));
        // Another app's window lies on top of the point.
        uia.SetWindowRoot(0x2002, new UiaElementNode("Other", null, "Window", "W", new PixelRect(1000, 0, 400, 400), RuntimeId: "9.1",
            Children: [new UiaElementNode("Secret", null, "Button", "B", new PixelRect(1010, 10, 50, 20), RuntimeId: "9.2")]));
        var stdout = new StringWriter();
        var saved = new List<string>();
        var session = new PickSession(uia, new NoOverlay(),
            new Events(new PickInputEvent(PickHotkey.CaptureElementF9, new PixelPoint(1020, 15))),
            new StringReader("secret\n"), stdout);

        session.Run("clockt", 0x1001, new PixelRect(100, 200, 800, 600), "demo.stage.markers.stage", (n, e) => saved.Add(n));

        Assert.Contains("STG2110", stdout.ToString());
        Assert.Empty(saved);
    }

    [Fact]
    public void Hover_tracker_shows_the_crosshair_and_the_rect_of_the_element_under_the_cursor()
    {
        var uia = new InMemoryUiaBackend();
        uia.SetWindowRoot(0x1001, Window(new UiaElementNode("web", "t1", "TabItem", "Tab", new PixelRect(120, 230, 80, 28), RuntimeId: "42.2")));
        var overlay = new RecordingPickOverlay();
        var cursor = new PixelPoint(130, 240);
        var tracker = new PickHoverTracker(uia, overlay, () => cursor, 0x1001);

        tracker.Tick();
        cursor = new PixelPoint(1500, 900); // outside every element of the window
        tracker.Tick();

        Assert.Equal((new PixelPoint(130, 240), (PixelRect?)new PixelRect(120, 230, 80, 28)), overlay.Shown[0]);
        Assert.Equal((new PixelPoint(1500, 900), (PixelRect?)null), overlay.Shown[1]);
    }

    [Fact]
    public async Task Overlay_thread_runs_every_request_on_one_dedicated_sta_thread_and_joins_on_dispose()
    {
        var ids = new List<(int Id, ApartmentState Apartment)>();
        var thread = new OverlayThread();
        for (var i = 0; i < 3; i++)
        {
            ids.Add(await thread.InvokeAsync(() => (Environment.CurrentManagedThreadId, Thread.CurrentThread.GetApartmentState())));
        }
        Assert.Single(ids.Distinct());
        Assert.NotEqual(Environment.CurrentManagedThreadId, ids[0].Id);
        Assert.Equal(ApartmentState.STA, ids[0].Apartment);

        thread.Dispose();
        Assert.False(thread.IsAlive);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => thread.InvokeAsync(() => 1));
    }
}
