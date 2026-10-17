using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Stagecraft.TargetApp;

/// <summary>
/// Sample target window for Stagecraft integration and headless tests (spec 02 §8):
/// includes named buttons, tabs (web, api, logs), list items, a draggable item + drop zones that report drops,
/// a text field, a context menu, a sync patch that flips colour on mouse-down, and optional slow-ready mode.
/// </summary>
public sealed class MainWindow : Window
{
    public Button ActionButton { get; }
    public Button MergeButton { get; }
    public TabControl WorkspaceTabs { get; }
    public ListBox SidebarList { get; }
    public TextBox CommandInput { get; }
    public TextBlock StatusText { get; }
    public TextBlock ReadyBanner { get; }
    public Border DraggableChip { get; }
    public Border DropZoneMiddle { get; }
    public Border DropZoneRight { get; }
    public Border SyncPatch { get; }
    public bool IsSyncPatchActive { get; private set; }
    public string LastDropTarget { get; private set; } = "";
    bool isDraggingChip;

    public MainWindow(bool slowReady = false)
    {
        Title = "Stagecraft TargetApp";
        Width = 960;
        Height = 640;
        Background = new SolidColorBrush(Color.FromRgb(18, 18, 22));

        ReadyBanner = new TextBlock
        {
            Text = slowReady ? "Loading..." : "Ready",
            Foreground = Brushes.LightGreen,
            IsVisible = !slowReady,
        };
        AutomationProperties.SetName(ReadyBanner, "Ready");
        AutomationProperties.SetAutomationId(ReadyBanner, "ReadyBanner");

        StatusText = new TextBlock
        {
            Text = "Idle",
            Foreground = Brushes.White,
        };
        AutomationProperties.SetName(StatusText, "StatusText");
        AutomationProperties.SetAutomationId(StatusText, "StatusText");

        ActionButton = new Button { Content = "Run Action" };
        AutomationProperties.SetName(ActionButton, "Run Action");
        AutomationProperties.SetAutomationId(ActionButton, "RunActionButton");
        ActionButton.Click += (_, _) => StatusText.Text = "Action executed";

        MergeButton = new Button { Content = "Merge Into" };
        AutomationProperties.SetName(MergeButton, "Merge Into");
        AutomationProperties.SetAutomationId(MergeButton, "MergeIntoButton");
        MergeButton.Click += (_, _) => StatusText.Text = "Merged via button";

        WorkspaceTabs = new TabControl
        {
            ItemsSource = new[]
            {
                CreateTab("web", "Web Server Pane"),
                CreateTab("api", "API Worker Pane"),
                CreateTab("logs", "Logs Stream Pane"),
            },
        };
        AutomationProperties.SetName(WorkspaceTabs, "WorkspaceTabs");

        SidebarList = new ListBox
        {
            ItemsSource = new[] { "web", "api", "worker", "metrics" },
            SelectedIndex = 0,
        };
        AutomationProperties.SetName(SidebarList, "SidebarList");

        CommandInput = new TextBox
        {
            Watermark = "Type command...",
            Width = 240,
        };
        AutomationProperties.SetName(CommandInput, "CommandInput");
        AutomationProperties.SetAutomationId(CommandInput, "CommandInput");

        var menuMerge = new MenuItem { Header = "Merge Into" };
        AutomationProperties.SetName(menuMerge, "Merge Into");
        menuMerge.Click += (_, _) => StatusText.Text = "Merged via context menu";

        var menuSplit = new MenuItem { Header = "Split Right" };
        AutomationProperties.SetName(menuSplit, "Split Right");
        menuSplit.Click += (_, _) => StatusText.Text = "Split right";

        DraggableChip = new Border
        {
            Width = 120,
            Height = 36,
            Background = new SolidColorBrush(Color.FromRgb(64, 92, 214)),
            Child = new TextBlock
            {
                Text = "Drag Tab",
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
            ContextMenu = new ContextMenu
            {
                ItemsSource = new[] { menuMerge, menuSplit },
            },
        };
        AutomationProperties.SetName(DraggableChip, "Drag Tab");
        AutomationProperties.SetAutomationId(DraggableChip, "DraggableChip");
        DraggableChip.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(DraggableChip).Properties.IsLeftButtonPressed)
            {
                isDraggingChip = true;
                StatusText.Text = "Dragging chip";
            }
        };

        DropZoneMiddle = CreateDropZone("Drop Middle", "DropZoneMiddle");
        DropZoneRight = CreateDropZone("Drop Right", "DropZoneRight");

        SyncPatch = new Border
        {
            Width = 64,
            Height = 64,
            Background = new SolidColorBrush(Color.FromRgb(20, 20, 20)),
        };
        AutomationProperties.SetName(SyncPatch, "SyncPatch");
        AutomationProperties.SetAutomationId(SyncPatch, "SyncPatch");
        SyncPatch.PointerPressed += (_, _) => ActivateSyncPatch();

        var topBar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Margin = new Thickness(12),
            Children = { ActionButton, MergeButton, CommandInput, ReadyBanner, StatusText, SyncPatch },
        };

        var dragRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 16,
            Margin = new Thickness(12),
            Children = { DraggableChip, DropZoneMiddle, DropZoneRight },
        };

        var mainStack = new StackPanel
        {
            Spacing = 8,
            Children = { topBar, WorkspaceTabs, SidebarList, dragRow },
        };

        Content = mainStack;

        if (slowReady)
        {
            DispatcherTimer.RunOnce(() =>
            {
                ReadyBanner.Text = "Ready";
                ReadyBanner.IsVisible = true;
            }, TimeSpan.FromSeconds(2.0));
        }
    }

    public void ActivateSyncPatch()
    {
        IsSyncPatchActive = true;
        SyncPatch.Background = new SolidColorBrush(Color.FromRgb(40, 220, 60));
        StatusText.Text = "SyncPatch active";
    }

    public void CompleteDropOn(string zoneName)
    {
        isDraggingChip = false;
        LastDropTarget = zoneName;
        StatusText.Text = $"Dropped on {zoneName}";
    }

    static TabItem CreateTab(string name, string contentText)
    {
        var item = new TabItem
        {
            Header = name,
            Content = new TextBlock { Text = contentText, Foreground = Brushes.White },
        };
        AutomationProperties.SetName(item, name);
        AutomationProperties.SetAutomationId(item, $"tab-{name}");
        return item;
    }

    Border CreateDropZone(string label, string id)
    {
        var border = new Border
        {
            Width = 140,
            Height = 48,
            Background = new SolidColorBrush(Color.FromRgb(38, 42, 54)),
            Child = new TextBlock
            {
                Text = label,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        AutomationProperties.SetName(border, label);
        AutomationProperties.SetAutomationId(border, id);
        border.PointerReleased += (_, _) =>
        {
            if (isDraggingChip)
            {
                CompleteDropOn(label);
            }
        };
        return border;
    }
}
