using System.Drawing;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Conditions;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Resolution;

/// <summary>
/// <c>FlaUI.UIA3</c> implementation of <see cref="IUiaBackend"/> (spec 02 §5.2). Each query is one cross-process
/// <c>FindAll</c> with a UI Automation condition built from the selector and a <see cref="CacheRequest"/> that
/// brings every property the matcher reads back in the same call. Elements are never cached across calls,
/// because the target application's UI changes during a take.
/// </summary>
public sealed class FlaUiaBackend : IUiaBackend, IDisposable
{
    readonly UIA3Automation automation = new();
    readonly CacheRequest cache;

    public FlaUiaBackend()
    {
        var p = automation.PropertyLibrary;
        cache = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.Full };
        cache.Add(p.Element.Name);
        cache.Add(p.Element.AutomationId);
        cache.Add(p.Element.ControlType);
        cache.Add(p.Element.ClassName);
        cache.Add(p.Element.HelpText);
        cache.Add(p.Element.BoundingRectangle);
        cache.Add(p.Element.IsOffscreen);
        cache.Add(p.Element.IsEnabled);
        cache.Add(p.Element.HasKeyboardFocus);
        cache.Add(p.Element.RuntimeId);
        cache.Add(p.Element.ProcessId);
        cache.Add(p.Value.Value);
        cache.Add(automation.PatternLibrary.ValuePattern);
        if (automation.PatternLibrary.ValuePattern.AvailabilityProperty is { } valueAvailable) cache.Add(valueAvailable);
    }

    public IReadOnlyList<UiaElementNode> GetSearchRoots(nint hwnd)
    {
        if (hwnd == 0) return [];
        return Guard<IReadOnlyList<UiaElementNode>>(() =>
        {
            using (cache.Activate())
            {
                var root = automation.FromHandle(hwnd);
                if (root is null) return [];
                var main = Snapshot(root, children: null);
                var roots = new List<UiaElementNode> { main };
                if (main.ProcessId is { } pid)
                {
                    // Context menus, popups and dialogs are separate top-level windows of the same process.
                    var others = automation.GetDesktop().FindAllChildren(automation.ConditionFactory.ByProcessId(pid));
                    foreach (var other in others)
                    {
                        var node = Snapshot(other, children: null);
                        if (!node.IsSameElement(main) && !node.IsOffscreen && node.Bounds.Width > 0) roots.Add(node);
                    }
                }
                return roots;
            }
        }) ?? [];
    }

    public IReadOnlyList<UiaElementNode> FindAll(UiaElementNode scope, bool childrenOnly, UiaQuery query)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(query);
        if (scope.Native is not AutomationElement element) return [];
        return Guard<IReadOnlyList<UiaElementNode>>(() =>
        {
            if (BuildCondition(query) is not { } condition) return [];
            using (cache.Activate())
            {
                var found = element.FindAll(childrenOnly ? TreeScope.Children : TreeScope.Descendants, condition);
                return [.. found.Select(e => Snapshot(e, children: null))];
            }
        }) ?? [];
    }

    public UiaElementNode? GetWindowRoot(nint hwnd)
    {
        if (hwnd == 0) return null;
        return Guard(() =>
        {
            using (cache.Activate())
            {
                var root = automation.FromHandle(hwnd);
                return root is null ? null : SnapshotTree(root, depth: 32);
            }
        });
    }

    public bool BelongsToWindow(UiaElementNode element, nint hwnd)
    {
        ArgumentNullException.ThrowIfNull(element);
        var roots = GetSearchRoots(hwnd);
        if (roots.Count == 0) return false;
        if (element.ProcessId is { } pid && roots[0].ProcessId is { } windowPid) return pid == windowPid;
        var b = element.Bounds;
        return roots.Any(r => b.X >= r.Bounds.X && b.Y >= r.Bounds.Y && b.Right <= r.Bounds.Right && b.Bottom <= r.Bounds.Bottom);
    }

    public UiaElementNode? GetFocusedElement() => Guard(() =>
    {
        using (cache.Activate())
        {
            var elem = automation.FocusedElement();
            return elem is null ? null : Snapshot(elem, children: null);
        }
    });

    public UiaElementNode? GetElementAtPoint(PixelPoint screenPoint) => Guard(() =>
    {
        using (cache.Activate())
        {
            var elem = automation.FromPoint(new Point(screenPoint.X, screenPoint.Y));
            return elem is null ? null : Snapshot(elem, children: null);
        }
    });

    ConditionBase? BuildCondition(UiaQuery query)
    {
        var cf = automation.ConditionFactory;
        var parts = new List<ConditionBase>();
        if (query.ControlTypes is { Count: > 0 } types)
        {
            var typeConditions = new List<ConditionBase>();
            foreach (var t in types)
            {
                if (Enum.TryParse<ControlType>(t, ignoreCase: true, out var ct)) typeConditions.Add(cf.ByControlType(ct));
            }
            if (typeConditions.Count == 0) return null; // no such control type: nothing can match
            parts.Add(typeConditions.Count == 1 ? typeConditions[0] : new OrCondition(typeConditions));
        }
        if (query.Name is { } name) parts.Add(cf.ByName(name));
        if (query.AutomationId is { } id) parts.Add(cf.ByAutomationId(id));
        if (query.ClassName is { } cls) parts.Add(cf.ByClassName(cls));
        if (query.HelpText is { } help) parts.Add(new PropertyCondition(automation.PropertyLibrary.Element.HelpText, help));
        return parts.Count switch
        {
            0 => TrueCondition.Default,
            1 => parts[0],
            _ => new AndCondition(parts),
        };
    }

    UiaElementNode SnapshotTree(AutomationElement elem, int depth)
    {
        List<UiaElementNode>? children = null;
        if (depth > 0)
        {
            var raw = Guard(() => elem.FindAllChildren()) ?? [];
            if (raw.Length > 0)
            {
                children = new List<UiaElementNode>(raw.Length);
                foreach (var child in raw) children.Add(SnapshotTree(child, depth - 1));
            }
        }
        return Snapshot(elem, children);
    }

    static UiaElementNode Snapshot(AutomationElement elem, IReadOnlyList<UiaElementNode>? children)
    {
        var props = elem.Properties;
        var rect = SafeGet(() =>
        {
            var r = props.BoundingRectangle.ValueOrDefault;
            return new PixelRect(r.X, r.Y, r.Width, r.Height);
        });
        var runtimeId = SafeGet(() =>
        {
            var ids = props.RuntimeId.ValueOrDefault;
            return ids is { Length: > 0 } ? string.Join(".", ids) : null;
        });
        return new UiaElementNode(
            SafeGet(() => props.Name.ValueOrDefault) ?? "",
            SafeGet(() => props.AutomationId.ValueOrDefault),
            SafeGet(() => props.ControlType.ValueOrDefault.ToString()) ?? "Custom",
            SafeGet(() => props.ClassName.ValueOrDefault),
            rect,
            SafeGet(() => props.IsOffscreen.ValueOrDefault),
            SafeGet(() => !props.IsEnabled.TryGetValue(out var en) || en),
            SafeGet(() => props.HasKeyboardFocus.ValueOrDefault),
            SafeGet(() => props.HelpText.ValueOrDefault),
            runtimeId,
            SafeGet(() => elem.Patterns.Value.IsSupported ? elem.Patterns.Value.Pattern.Value.ValueOrDefault : null),
            children)
        {
            Native = elem,
            ProcessId = SafeGet(() => props.ProcessId.TryGetValue(out var pid) ? pid : (int?)null),
        };
    }

    static T? Guard<T>(Func<T> action) => SafeGet(action);

    static T? SafeGet<T>(Func<T> getter)
    {
        try
        {
            return getter();
        }
#pragma warning disable CA1031 // UI Automation throws for vanished elements; treat as "not there"
        catch
#pragma warning restore CA1031
        {
            return default;
        }
    }

    public void Dispose() => automation.Dispose();
}
