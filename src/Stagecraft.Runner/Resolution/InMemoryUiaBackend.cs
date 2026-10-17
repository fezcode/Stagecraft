using Stagecraft.Timeline;

namespace Stagecraft.Runner.Resolution;

/// <summary>
/// Thread-safe in-memory <see cref="IUiaBackend"/> for deterministic unit tests. It records the queries it
/// receives, so tests can check that resolution asks narrow questions instead of walking the whole tree.
/// </summary>
public sealed class InMemoryUiaBackend : IUiaBackend
{
    readonly Lock sync = new();
    readonly Dictionary<nint, UiaElementNode> roots = [];
    readonly Dictionary<nint, List<UiaElementNode>> popups = [];
    readonly List<UiaQuery> queries = [];
    UiaElementNode? focused;
    int windowRootCalls;

    /// <summary>Every query passed to <see cref="FindAll"/>, in order.</summary>
    public IReadOnlyList<UiaQuery> Queries
    {
        get { lock (sync) return [.. queries]; }
    }

    /// <summary>How often the expensive full snapshot (<see cref="GetWindowRoot"/>) was requested.</summary>
    public int WindowRootCalls
    {
        get { lock (sync) return windowRootCalls; }
    }

    public void SetWindowRoot(nint hwnd, UiaElementNode root)
    {
        lock (sync)
        {
            roots[hwnd] = root;
        }
    }

    /// <summary>Adds another top-level window of the target's process (a context menu or popup).</summary>
    public void AddPopupRoot(nint ownerHwnd, UiaElementNode popupRoot)
    {
        lock (sync)
        {
            if (!popups.TryGetValue(ownerHwnd, out var list)) popups[ownerHwnd] = list = [];
            list.Add(popupRoot);
        }
    }

    public void ClearPopups(nint ownerHwnd)
    {
        lock (sync)
        {
            popups.Remove(ownerHwnd);
        }
    }

    public void SetFocusedElement(UiaElementNode? node)
    {
        lock (sync)
        {
            focused = node;
        }
    }

    public IReadOnlyList<UiaElementNode> GetSearchRoots(nint hwnd)
    {
        lock (sync)
        {
            // Like FlaUI: there is no window for handle 0, so callers must pass the real target handle.
            if (hwnd == 0 || !roots.TryGetValue(hwnd, out var root)) return [];
            return popups.TryGetValue(hwnd, out var extra) ? [root, .. extra] : [root];
        }
    }

    public IReadOnlyList<UiaElementNode> FindAll(UiaElementNode scope, bool childrenOnly, UiaQuery query)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(query);
        lock (sync)
        {
            queries.Add(query);
        }
        var candidates = childrenOnly ? scope.ChildNodes : scope.EnumerateDescendants();
        return [.. candidates.Where(query.Matches)];
    }

    public UiaElementNode? GetWindowRoot(nint hwnd)
    {
        lock (sync)
        {
            windowRootCalls++;
            return hwnd != 0 && roots.TryGetValue(hwnd, out var node) ? node : null;
        }
    }

    public bool BelongsToWindow(UiaElementNode element, nint hwnd)
    {
        ArgumentNullException.ThrowIfNull(element);
        foreach (var root in GetSearchRoots(hwnd))
        {
            if (root.IsSameElement(element) || root.EnumerateDescendants().Any(n => n.IsSameElement(element))) return true;
        }
        return false;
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
            foreach (var root in popups.Values.SelectMany(p => p).Concat(roots.Values))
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
