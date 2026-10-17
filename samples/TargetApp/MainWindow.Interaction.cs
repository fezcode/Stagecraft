using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace Stagecraft.TargetApp;

public sealed partial class MainWindow
{
    void WireInteraction()
    {
        // Every mouse-down anywhere flips the patch, even when a control handles the press (spec 02 §4 sync probe).
        AddHandler(PointerPressedEvent, (_, _) => FlipSyncPatch(), RoutingStrategies.Tunnel, handledEventsToo: true);

        // The chip owns the pointer capture once pressed, so it sees every move and the release; the zone is found by
        // hit-testing the release point, never by waiting for the zone's own (never raised) release event.
        DraggableChip.PointerPressed += OnChipPressed;
        DraggableChip.PointerMoved += OnChipMoved;
        DraggableChip.PointerReleased += OnChipReleased;
        DraggableChip.PointerCaptureLost += (_, _) => CancelDrag();
    }

    void FlipSyncPatch()
    {
        patch.Flip();
        SyncPatch.Background = new SolidColorBrush(patch.IsLit ? Fixtures.PatchLit : Fixtures.PatchDark);
        SyncFlipCount.Text = patch.Flips.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    void OnChipPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(DraggableChip).Properties.IsLeftButtonPressed) return;
        drag.SetZones([ZoneRect(DropZoneA, "Zone A"), ZoneRect(DropZoneB, "Zone B")]);
        var p = e.GetPosition(this);
        drag.Begin(p.X, p.Y);
        e.Pointer.Capture(DraggableChip);
        StatusText.Text = "Dragging chip";
        e.Handled = true;
    }

    void OnChipMoved(object? sender, PointerEventArgs e)
    {
        if (!drag.IsDragging) return;
        var p = e.GetPosition(this);
        drag.Move(p.X, p.Y);
        DraggableChip.RenderTransform = new TranslateTransform(drag.Offset.Dx, drag.Offset.Dy);
        HighlightZone(DropZoneA, drag.HoveredZone == "Zone A");
        HighlightZone(DropZoneB, drag.HoveredZone == "Zone B");
    }

    void OnChipReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!drag.IsDragging) return;
        var p = e.GetPosition(this);
        var zone = drag.End(p.X, p.Y);
        ResetChip();
        e.Pointer.Capture(null);
        if (zone is null)
        {
            DropStatus.Text = "No drop";
            StatusText.Text = "Drag cancelled";
        }
        else
        {
            ReportDrop(zone);
        }
        e.Handled = true;
    }

    void CancelDrag()
    {
        if (!drag.IsDragging) return;
        drag.Cancel();
        ResetChip();
    }

    void ResetChip()
    {
        DraggableChip.RenderTransform = null;
        HighlightZone(DropZoneA, false);
        HighlightZone(DropZoneB, false);
    }

    /// <summary>Reports a drop as if the chip had been released on <paramref name="zoneName"/> (for tests).</summary>
    public void CompleteDropOn(string zoneName)
    {
        drag.SetZones([new DropZoneRect(zoneName, 0, 0, 1, 1)]);
        drag.Begin(0, 0);
        _ = drag.End(0, 0);
        ReportDrop(zoneName);
    }

    void ReportDrop(string zone)
    {
        DropStatus.Text = $"Dropped on {zone}";
        StatusText.Text = $"Dropped on {zone}";
    }

    DropZoneRect ZoneRect(Border zone, string name)
    {
        var origin = zone.TranslatePoint(new Point(0, 0), this) ?? new Point(-1e6, -1e6);
        return new DropZoneRect(name, origin.X, origin.Y, zone.Bounds.Width, zone.Bounds.Height);
    }

    static void HighlightZone(Border zone, bool hovered) =>
        zone.Background = new SolidColorBrush(hovered ? Fixtures.HoverColor : Fixtures.PanelColor);
}
