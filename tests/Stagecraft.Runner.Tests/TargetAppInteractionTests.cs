using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Stagecraft.TargetApp;
using Xunit;

/// <summary>TargetApp behaviour the RealScreen tests rely on: real drag-and-drop, the sync patch, slow ready (spec 02 §8).</summary>
public class TargetAppInteractionTests
{
    [Fact]
    public void Drag_tracker_follows_the_pointer_and_reports_the_zone_under_the_release_point()
    {
        var tracker = new DragDropTracker();
        tracker.SetZones([new DropZoneRect("Zone A", 100, 0, 50, 40), new DropZoneRect("Zone B", 200, 0, 50, 40)]);

        tracker.Begin(10, 10);
        Assert.True(tracker.IsDragging);
        tracker.Move(120, 20);
        Assert.Equal((110.0, 10.0), tracker.Offset);
        Assert.Equal("Zone A", tracker.HoveredZone);

        var dropped = tracker.End(220, 20);
        Assert.Equal("Zone B", dropped);
        Assert.False(tracker.IsDragging);
        Assert.Equal((0.0, 0.0), tracker.Offset);
        Assert.Equal("Zone B", tracker.LastDrop);
        Assert.Equal(1, tracker.DropCount);
    }

    [Fact]
    public void Drag_tracker_reports_no_drop_outside_zones_and_ignores_moves_without_a_drag()
    {
        var tracker = new DragDropTracker();
        tracker.SetZones([new DropZoneRect("Zone A", 100, 0, 50, 40)]);

        tracker.Move(120, 20);
        Assert.Null(tracker.HoveredZone);
        Assert.Null(tracker.End(120, 20)); // no drag in progress

        tracker.Begin(0, 0);
        Assert.Null(tracker.End(400, 400));
        Assert.Null(tracker.LastDrop);
        Assert.Equal(0, tracker.DropCount);
    }

    [Fact]
    public void Sync_patch_state_toggles_on_every_flip()
    {
        var patch = new SyncPatchState();
        Assert.False(patch.IsLit);
        patch.Flip();
        Assert.True(patch.IsLit);
        patch.Flip();
        Assert.False(patch.IsLit);
        patch.Flip();
        Assert.Equal(3, patch.Flips);
        Assert.True(patch.IsLit);
    }

    static MainWindow ShowWindow(bool slowReady = false, TimeSpan? readyDelay = null)
    {
        var window = new MainWindow(slowReady, readyDelay);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    static Point CenterOf(Control control, Visual root)
    {
        var p = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), root);
        Assert.True(p.HasValue);
        return p!.Value;
    }

    [AvaloniaFact]
    public void Dragging_the_chip_onto_a_drop_zone_reports_the_drop_and_the_chip_follows_the_pointer()
    {
        var window = ShowWindow();
        var start = CenterOf(window.DraggableChip, window);
        var target = CenterOf(window.DropZoneB, window);

        window.MouseDown(start, MouseButton.Left);
        var mid = new Point((start.X + target.X) / 2, (start.Y + target.Y) / 2);
        window.MouseMove(mid);
        Dispatcher.UIThread.RunJobs();

        var moved = window.DraggableChip.RenderTransform as Avalonia.Media.TranslateTransform;
        Assert.NotNull(moved);
        Assert.Equal(mid.X - start.X, moved!.X, 3);
        Assert.Equal(mid.Y - start.Y, moved.Y, 3);

        window.MouseMove(target);
        window.MouseUp(target, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Dropped on Zone B", window.DropStatus.Text);
        Assert.Equal("Dropped on Zone B", AutomationProperties.GetName(window.DropStatus)); // readable through UIA
        Assert.Equal("Zone B", window.LastDropTarget);
        Assert.Equal(1, window.DropCount);
        window.Close();
    }

    [AvaloniaFact]
    public void Releasing_the_chip_outside_any_zone_reports_no_drop()
    {
        var window = ShowWindow();
        var start = CenterOf(window.DraggableChip, window);

        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(new Point(start.X, start.Y + 200));
        window.MouseUp(new Point(start.X, start.Y + 200), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("No drop", window.DropStatus.Text);
        Assert.Equal(0, window.DropCount);
        window.Close();
    }

    [AvaloniaFact]
    public void Sync_patch_flips_on_every_mouse_down_anywhere_in_the_window()
    {
        var window = ShowWindow();
        var initial = window.SyncPatchBrushColor;

        window.MouseDown(CenterOf(window.ActionButton, window), MouseButton.Left);
        window.MouseUp(CenterOf(window.ActionButton, window), MouseButton.Left);
        Assert.Equal("1", window.SyncFlipCount.Text);
        Assert.NotEqual(initial, window.SyncPatchBrushColor);

        window.MouseDown(CenterOf(window.SyncPatch, window), MouseButton.Left);
        window.MouseUp(CenterOf(window.SyncPatch, window), MouseButton.Left);
        Assert.Equal("2", window.SyncFlipCount.Text);
        Assert.Equal("2", AutomationProperties.GetName(window.SyncFlipCount));
        Assert.Equal(initial, window.SyncPatchBrushColor);

        window.MouseDown(CenterOf(window.CommandInput, window), MouseButton.Right);
        window.MouseUp(CenterOf(window.CommandInput, window), MouseButton.Right);
        Assert.Equal("3", window.SyncFlipCount.Text);
        window.Close();
    }

    [AvaloniaFact]
    public void Slow_ready_mode_shows_the_content_only_after_the_delay()
    {
        var window = ShowWindow(slowReady: true, readyDelay: TimeSpan.FromMilliseconds(1500));
        Assert.False(window.ReadyBanner.IsVisible);
        Assert.False(window.MainContent.IsVisible);

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!window.ReadyBanner.IsVisible && DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }

        Assert.True(window.ReadyBanner.IsVisible);
        Assert.True(window.MainContent.IsVisible);
        Assert.Equal("Ready", window.ReadyBanner.Text);
        window.Close();
    }

    [AvaloniaFact]
    public void Spec_checklist_controls_have_stable_automation_ids_and_names()
    {
        var window = ShowWindow();

        (Control Control, string Id, string Name)[] expected =
        [
            (window.ActionButton, "RunActionButton", "Run Action"),
            (window.MergeButton, "MergeButton", "Merge"),
            (window.CommandInput, "CommandInput", "Command"),
            (window.SidebarList, "SidebarList", "Sidebar"),
            (window.WorkspaceTabs, "WorkspaceTabs", "Workspaces"),
            (window.DraggableChip, "DraggableChip", "Drag Tab"),
            (window.DropZoneA, "DropZoneA", "Zone A"),
            (window.DropZoneB, "DropZoneB", "Zone B"),
            (window.DropStatus, "DropStatus", "No drop yet"),
            (window.SyncPatch, "SyncPatch", "SyncPatch"),
            (window.SyncFlipCount, "SyncFlipCount", "0"),
            (window.StatusText, "StatusText", "Idle"),
            (window.ReadyBanner, "ReadyBanner", "Ready"),
            (window.WorkerPane, "pane:worker", "worker"),
            (window.WebPane, "pane:web", "web"),
        ];
        foreach (var (control, id, name) in expected)
        {
            Assert.Equal(id, AutomationProperties.GetAutomationId(control));
            Assert.Equal(name, AutomationProperties.GetName(control));
        }

        Assert.Equal(AutomationControlType.Custom, AutomationProperties.GetControlTypeOverride(window.WorkerPane));
        Assert.Equal("pane-header", AutomationProperties.GetAutomationId(window.WorkerPaneHeader));

        var items = window.SidebarList.Items.OfType<ListBoxItem>().Select(AutomationProperties.GetName).ToList();
        Assert.Equal(["web", "api", "worker", "metrics"], items);
        var tabs = window.WorkspaceTabs.Items.OfType<TabItem>().Select(AutomationProperties.GetName).ToList();
        Assert.Equal(["web", "api", "logs"], tabs);

        var menu = window.SidebarList.ContextMenu;
        Assert.NotNull(menu);
        var menuNames = menu!.Items.OfType<MenuItem>().Select(AutomationProperties.GetName).ToList();
        Assert.Contains("Merge Into", menuNames);
        Assert.Contains("Split Right", menuNames);
        window.Close();
    }

    [AvaloniaFact]
    public void Merge_into_menu_item_and_buttons_update_the_status()
    {
        var window = ShowWindow();
        window.ActionButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("Action executed", window.StatusText.Text);

        var merge = window.SidebarList.ContextMenu!.Items.OfType<MenuItem>().First(m => AutomationProperties.GetName(m) == "Merge Into");
        merge.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal("Merged via context menu", window.StatusText.Text);
        window.Close();
    }
}
