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

    public ElementMetadata ToMetadata() =>
        new(
            string.IsNullOrEmpty(Name) ? null : Name,
            string.IsNullOrEmpty(AutomationId) ? null : AutomationId,
            ControlType,
            string.IsNullOrEmpty(ClassName) ? null : ClassName,
            string.IsNullOrEmpty(RuntimeId) ? null : RuntimeId);
}

/// <summary>Abstraction over UI Automation (backed by <c>FlaUI.UIA3</c> in production and <see cref="InMemoryUiaBackend"/> in tests).</summary>
public interface IUiaBackend
{
    UiaElementNode? GetWindowRoot(nint hwnd);

    UiaElementNode? GetFocusedElement();

    UiaElementNode? GetElementAtPoint(PixelPoint screenPoint);
}

/// <summary>Thread-safe in-memory <see cref="IUiaBackend"/> for deterministic unit tests.</summary>
public sealed class InMemoryUiaBackend : IUiaBackend
{
    readonly Lock sync = new();
    readonly Dictionary<nint, UiaElementNode> roots = [];
    UiaElementNode? focused;

    public void SetWindowRoot(nint hwnd, UiaElementNode root)
    {
        lock (sync)
        {
            roots[hwnd] = root;
        }
    }

    public void SetFocusedElement(UiaElementNode? node)
    {
        lock (sync)
        {
            focused = node;
        }
    }

    public UiaElementNode? GetWindowRoot(nint hwnd)
    {
        lock (sync)
        {
            // Like FlaUI: there is no window for handle 0, so callers must pass the real target handle.
            return hwnd != 0 && roots.TryGetValue(hwnd, out var node) ? node : null;
        }
    }

    public UiaElementNode? GetFocusedElement()
    {
        lock (sync)
        {
            if (focused is not null) return focused;
            foreach (var root in roots.Values)
            {
                if (root.HasKeyboardFocus) return root;
                var match = root.EnumerateDescendants().FirstOrDefault(e => e.HasKeyboardFocus);
                if (match is not null) return match;
            }
            return null;
        }
    }

    public UiaElementNode? GetElementAtPoint(PixelPoint screenPoint)
    {
        lock (sync)
        {
            foreach (var root in roots.Values)
            {
                var hit = HitTest(root, screenPoint);
                if (hit is not null) return hit;
            }
            return null;
        }
    }

    static UiaElementNode? HitTest(UiaElementNode node, PixelPoint pt)
    {
        foreach (var child in node.ChildNodes)
        {
            var childHit = HitTest(child, pt);
            if (childHit is not null) return childHit;
        }
        var b = node.Bounds;
        return pt.X >= b.X && pt.X < b.Right && pt.Y >= b.Y && pt.Y < b.Bottom ? node : null;
    }
}
