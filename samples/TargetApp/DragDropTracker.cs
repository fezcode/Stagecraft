namespace Stagecraft.TargetApp;

/// <summary>A drop zone's rectangle in the window's coordinate space.</summary>
public readonly record struct DropZoneRect(string Name, double X, double Y, double Width, double Height)
{
    public bool Contains(double px, double py) => px >= X && px < X + Width && py >= Y && py < Y + Height;
}

/// <summary>
/// Drag-and-drop state without any UI dependency. The pressed element owns the pointer capture, so drop zones
/// never receive the release; instead the window reports pointer positions here and the zone is hit-tested on
/// release by containment.
/// </summary>
public sealed class DragDropTracker
{
    IReadOnlyList<DropZoneRect> zones = [];
    double startX;
    double startY;

    public bool IsDragging { get; private set; }

    /// <summary>How far the dragged item has moved from where it was pressed (it follows the pointer).</summary>
    public (double Dx, double Dy) Offset { get; private set; }

    public string? HoveredZone { get; private set; }

    public string? LastDrop { get; private set; }

    public int DropCount { get; private set; }

    public void SetZones(IEnumerable<DropZoneRect> rects)
    {
        ArgumentNullException.ThrowIfNull(rects);
        zones = [.. rects];
    }

    public void Begin(double x, double y)
    {
        IsDragging = true;
        startX = x;
        startY = y;
        Offset = (0, 0);
        HoveredZone = HitTest(x, y);
    }

    public void Move(double x, double y)
    {
        if (!IsDragging) return;
        Offset = (x - startX, y - startY);
        HoveredZone = HitTest(x, y);
    }

    /// <summary>Ends the drag; returns the zone under the release point, or null.</summary>
    public string? End(double x, double y)
    {
        if (!IsDragging) return null;
        var zone = HitTest(x, y);
        Reset();
        if (zone is not null)
        {
            LastDrop = zone;
            DropCount++;
        }
        return zone;
    }

    public void Cancel() => Reset();

    void Reset()
    {
        IsDragging = false;
        Offset = (0, 0);
        HoveredZone = null;
    }

    string? HitTest(double x, double y)
    {
        foreach (var zone in zones)
        {
            if (zone.Contains(x, y)) return zone.Name;
        }
        return null;
    }
}

/// <summary>The sync patch: toggles between two clearly different colours on every mouse-down (spec 02 §4).</summary>
public sealed class SyncPatchState
{
    public int Flips { get; private set; }

    public bool IsLit => Flips % 2 == 1;

    public void Flip() => Flips++;
}
