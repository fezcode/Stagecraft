using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Stagecraft.TargetApp;

/// <summary>
/// Sample target window for Stagecraft integration and headless tests (spec 02 §8): named buttons, tabs, a list
/// with items and a context menu ("Merge Into"), a text field, a draggable chip with drop zones that report drops,
/// a sync patch that flips colour on every mouse-down, custom panes for role overrides, and a slow-ready mode.
/// Every control has a stable automation id and name (asserted by TargetAppInteractionTests).
/// </summary>
public sealed partial class MainWindow : Window
{
    public static readonly TimeSpan DefaultReadyDelay = TimeSpan.FromSeconds(2.0);

    readonly DragDropTracker drag = new();
    readonly SyncPatchState patch = new();

    public Button ActionButton { get; }
    public Button MergeButton { get; }
    public TabControl WorkspaceTabs { get; }
    public ListBox SidebarList { get; }
    public TextBox CommandInput { get; }
    public TextBlock StatusText { get; }
    public TextBlock ReadyBanner { get; }
    public Border DraggableChip { get; }
    public Border DropZoneA { get; }
    public Border DropZoneB { get; }
    public TextBlock DropStatus { get; }
    public Border SyncPatch { get; }
    public TextBlock SyncFlipCount { get; }
    public Border WorkerPane { get; }
    public TextBlock WorkerPaneHeader { get; }
    public Border WebPane { get; }
    public Panel MainContent { get; }

    public string LastDropTarget => drag.LastDrop ?? "";

    public int DropCount => drag.DropCount;

    public Color SyncPatchBrushColor => ((ISolidColorBrush)SyncPatch.Background!).Color;

    /// <param name="slowReady">Hide the content until <paramref name="readyDelay"/> passes (tests <c>ready when</c>).</param>
    /// <param name="readyDelay">Delay of the slow-ready mode (default 2 s).</param>
    public MainWindow(bool slowReady = false, TimeSpan? readyDelay = null)
    {
        Title = "Stagecraft TargetApp";
        Width = 960;
        Height = 640;
        Background = new SolidColorBrush(Color.FromRgb(18, 18, 22));

        ReadyBanner = Fixtures.Named(new TextBlock { Text = slowReady ? "Loading..." : "Ready", Foreground = Brushes.LightGreen, IsVisible = !slowReady }, "ReadyBanner", "Ready");
        StatusText = Fixtures.Named(new TextBlock { Text = "Idle", Foreground = Brushes.White }, "StatusText", "StatusText");

        ActionButton = Fixtures.Named(new Button { Content = "Run Action" }, "RunActionButton", "Run Action");
        ActionButton.Click += (_, _) => StatusText.Text = "Action executed";
        MergeButton = Fixtures.Named(new Button { Content = "Merge" }, "MergeButton", "Merge");
        MergeButton.Click += (_, _) => StatusText.Text = "Merged via button";
        CommandInput = Fixtures.Named(new TextBox { Watermark = "Type command...", Width = 240 }, "CommandInput", "Command");

        WorkspaceTabs = Fixtures.Named(
            new TabControl
            {
                ItemsSource = new[]
                {
                    Fixtures.Tab("web", "Web Server Pane"),
                    Fixtures.Tab("api", "API Worker Pane"),
                    Fixtures.Tab("logs", "Logs Stream Pane"),
                },
            },
            "WorkspaceTabs",
            "Workspaces");

        SidebarList = Fixtures.Named(
            new ListBox
            {
                ItemsSource = new[] { Fixtures.ListItem("web"), Fixtures.ListItem("api"), Fixtures.ListItem("worker"), Fixtures.ListItem("metrics") },
                SelectedIndex = 0,
                ContextMenu = new ContextMenu
                {
                    ItemsSource = new[]
                    {
                        Fixtures.MenuEntry("Merge Into", () => StatusText.Text = "Merged via context menu"),
                        Fixtures.MenuEntry("Split Right", () => StatusText.Text = "Split right"),
                    },
                },
            },
            "SidebarList",
            "Sidebar");

        DraggableChip = Fixtures.Named(
            new Border
            {
                Width = 120,
                Height = 36,
                ZIndex = 10,
                Background = new SolidColorBrush(Color.FromRgb(64, 92, 214)),
                Child = Fixtures.Label("Drag Tab"),
            },
            "DraggableChip",
            "Drag Tab");
        DropZoneA = Fixtures.DropZone("Zone A", "DropZoneA");
        DropZoneB = Fixtures.DropZone("Zone B", "DropZoneB");
        DropStatus = Fixtures.Named(new TextBlock { Text = "No drop yet", Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center }, "DropStatus", "DropStatus");

        SyncPatch = Fixtures.Named(new Border { Width = 64, Height = 64, Background = new SolidColorBrush(Fixtures.PatchDark) }, "SyncPatch", "SyncPatch");
        SyncFlipCount = Fixtures.Named(new TextBlock { Text = "0", Foreground = Brushes.White }, "SyncFlipCount", "SyncFlipCount");

        (WorkerPane, WorkerPaneHeader) = Fixtures.Pane("worker");
        (WebPane, _) = Fixtures.Pane("web");

        MainContent = new StackPanel
        {
            Spacing = 8,
            IsVisible = !slowReady,
            Children =
            {
                Row(ActionButton, MergeButton, CommandInput, StatusText, SyncPatch, SyncFlipCount),
                WorkspaceTabs,
                SidebarList,
                Row(DraggableChip, DropZoneA, DropZoneB, DropStatus),
                Row(WorkerPane, WebPane),
            },
        };

        Content = new StackPanel
        {
            Children = { Row(ReadyBanner), MainContent },
        };

        WireInteraction();

        if (slowReady)
        {
            // A wall-clock delay posted back to the UI thread (works the same on the desktop and in headless tests).
            _ = Task.Delay(readyDelay ?? DefaultReadyDelay).ContinueWith(
                _ => Dispatcher.UIThread.Post(BecomeReady),
                TaskScheduler.Default);
        }
    }

    void BecomeReady()
    {
        ReadyBanner.Text = "Ready";
        ReadyBanner.IsVisible = true;
        MainContent.IsVisible = true;
    }

    static StackPanel Row(params Control[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(12) };
        foreach (var child in children) row.Children.Add(child);
        return row;
    }
}
