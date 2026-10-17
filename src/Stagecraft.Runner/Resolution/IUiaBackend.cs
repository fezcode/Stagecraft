using Stagecraft.Timeline;

namespace Stagecraft.Runner.Resolution;

/// <summary>Snapshot node of a UI Automation element for selector matching and inspection (spec 02 §5.2).</summary>
public sealed record UiaElementNode(
    string Name,
    string? AutomationId,
    string ControlType,
    string? ClassName,
    PixelRect Bounds,
    bool IsOffscreen = false,
    bool IsEnabled = true,
    bool HasKeyboardFocus = false,
    string? HelpText = null,
    string? RuntimeId = null,
    string? ValueText = null,
    IReadOnlyList<UiaElementNode>? Children = null)
{
    /// <summary>
    /// The backend's live element (a FlaUI <c>AutomationElement</c>), used to scope chained queries to it.
    /// Opaque to callers; null for in-memory nodes. Valid only for the statement that found it.
    /// </summary>
    public object? Native { get; init; }

    /// <summary>The owning process, when the backend knows it.</summary>
    public int? ProcessId { get; init; }

    public IReadOnlyList<UiaElementNode> ChildNodes => Children ?? [];

    public IEnumerable<UiaElementNode> EnumerateDescendants()
    {
        foreach (var child in ChildNodes)
        {
            yield return child;
            foreach (var grand in child.EnumerateDescendants())
            {
                yield return grand;
            }
        }
    }

    /// <summary>
    /// True when both nodes describe the same live element: equal runtime ids when both have one, else equal
    /// bounds, control type, name and automation id. Snapshots of one element are never the same object.
    /// </summary>
    public bool IsSameElement(UiaElementNode other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (ReferenceEquals(this, other)) return true;
        if (!string.IsNullOrEmpty(RuntimeId) && !string.IsNullOrEmpty(other.RuntimeId))
        {
            return string.Equals(RuntimeId, other.RuntimeId, StringComparison.Ordinal);
        }
        return Bounds == other.Bounds
               && string.Equals(ControlType, other.ControlType, StringComparison.OrdinalIgnoreCase)
               && string.Equals(Name, other.Name, StringComparison.Ordinal)
               && string.Equals(AutomationId ?? "", other.AutomationId ?? "", StringComparison.Ordinal);
    }

    public ElementMetadata ToMetadata() =>
        new(
            string.IsNullOrEmpty(Name) ? null : Name,
            string.IsNullOrEmpty(AutomationId) ? null : AutomationId,
            ControlType,
            string.IsNullOrEmpty(ClassName) ? null : ClassName,
            string.IsNullOrEmpty(RuntimeId) ? null : RuntimeId);
}

/// <summary>
/// Exact property filters a backend can push into a UI Automation condition (spec 02 §5.2). Null members do not
/// filter. Regex names are not expressible here: they are matched client-side on the results.
/// </summary>
public sealed record UiaQuery(
    IReadOnlyList<string>? ControlTypes = null,
    string? Name = null,
    string? AutomationId = null,
    string? ClassName = null,
    string? HelpText = null)
{
    public static UiaQuery Any { get; } = new();

    public bool Matches(UiaElementNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (ControlTypes is { Count: > 0 } types
            && !types.Any(t => string.Equals(t, node.ControlType, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }
        return (Name is null || string.Equals(node.Name, Name, StringComparison.Ordinal))
               && (AutomationId is null || string.Equals(node.AutomationId ?? "", AutomationId, StringComparison.Ordinal))
               && (ClassName is null || string.Equals(node.ClassName ?? "", ClassName, StringComparison.Ordinal))
               && (HelpText is null || string.Equals(node.HelpText ?? "", HelpText, StringComparison.Ordinal));
    }
}

/// <summary>
/// Query-oriented UI Automation abstraction (backed by <c>FlaUI.UIA3</c> in production and
/// <see cref="InMemoryUiaBackend"/> in tests). Resolution asks for exactly the elements a selector can match
/// instead of snapshotting the whole tree.
/// </summary>
public interface IUiaBackend
{
    /// <summary>
    /// The roots a selector searches, in order: the target window first, then the target process's other visible
    /// top-level windows (context menus, popups, dialogs). Nodes carry no children. Empty when the window is gone.
    /// </summary>
    IReadOnlyList<UiaElementNode> GetSearchRoots(nint hwnd);

    /// <summary>Elements under <paramref name="scope"/> (children or all descendants) matching the query, in document order.</summary>
    IReadOnlyList<UiaElementNode> FindAll(UiaElementNode scope, bool childrenOnly, UiaQuery query);

    /// <summary>
    /// A full snapshot of the window's tree (with children), for the picker. Expensive on real apps: never call it
    /// in resolution or polling loops.
    /// </summary>
    UiaElementNode? GetWindowRoot(nint hwnd);

    /// <summary>True when the element belongs to the target window (its subtree, or a popup of the same process).</summary>
    bool BelongsToWindow(UiaElementNode element, nint hwnd);

    UiaElementNode? GetFocusedElement();

    UiaElementNode? GetElementAtPoint(PixelPoint screenPoint);
}
