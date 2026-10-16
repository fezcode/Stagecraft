using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.UIA3;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Resolution;

/// <summary>
/// <c>FlaUI.UIA3</c> implementation of <see cref="IUiaBackend"/> (spec 02 §5.2).
/// Never caches UI elements across statements because the target application's UI changes during a take.
/// </summary>
public sealed class FlaUiaBackend : IUiaBackend, IDisposable
{
    readonly UIA3Automation automation = new();

    public UiaElementNode? GetWindowRoot(nint hwnd)
    {
        if (hwnd == 0) return null;
        try
        {
            var elem = automation.FromHandle(hwnd);
            return elem is null ? null : SnapshotTree(elem, maxDepth: 16);
        }
#pragma warning disable CA1031
        catch
#pragma warning restore CA1031
        {
            return null;
        }
    }

    public UiaElementNode? GetFocusedElement()
    {
        try
        {
            var elem = automation.FocusedElement();
            return elem is null ? null : SnapshotSingle(elem, children: null);
        }
#pragma warning disable CA1031
        catch
#pragma warning restore CA1031
        {
            return null;
        }
    }

    public UiaElementNode? GetElementAtPoint(PixelPoint screenPoint)
    {
        try
        {
            var elem = automation.FromPoint(new Point(screenPoint.X, screenPoint.Y));
            return elem is null ? null : SnapshotSingle(elem, children: null);
        }
#pragma warning disable CA1031
        catch
#pragma warning restore CA1031
        {
            return null;
        }
    }

    static UiaElementNode SnapshotTree(AutomationElement elem, int maxDepth)
    {
        List<UiaElementNode>? children = null;
        if (maxDepth > 0)
        {
            try
            {
                var rawChildren = elem.FindAllChildren();
                if (rawChildren.Length > 0)
                {
                    children = new List<UiaElementNode>(rawChildren.Length);
                    foreach (var child in rawChildren)
                    {
                        children.Add(SnapshotTree(child, maxDepth - 1));
                    }
                }
            }
#pragma warning disable CA1031
            catch
#pragma warning restore CA1031
            {
                // Element subtree disappeared mid-walk
            }
        }

        return SnapshotSingle(elem, children);
    }

    static UiaElementNode SnapshotSingle(AutomationElement elem, IReadOnlyList<UiaElementNode>? children)
    {
        var props = elem.Properties;
        var name = SafeGet(() => props.Name.ValueOrDefault) ?? "";
        var autoId = SafeGet(() => props.AutomationId.ValueOrDefault);
        var ctrlType = SafeGet(() => props.ControlType.ValueOrDefault.ToString()) ?? "Custom";
        var cls = SafeGet(() => props.ClassName.ValueOrDefault);
        var help = SafeGet(() => props.HelpText.ValueOrDefault);
        var isOffscreen = SafeGet(() => props.IsOffscreen.ValueOrDefault);
        var isEnabled = SafeGet(() => props.IsEnabled.TryGetValue(out var en) ? en : true);
        var hasFocus = SafeGet(() => props.HasKeyboardFocus.ValueOrDefault);
        var rect = SafeGet(() =>
        {
            var r = elem.BoundingRectangle;
            return new PixelRect(r.X, r.Y, r.Width, r.Height);
        });
        var runtimeId = SafeGet(() =>
        {
            var ids = elem.Properties.RuntimeId.ValueOrDefault;
            return ids is { Length: > 0 } ? string.Join(".", ids) : null;
        });
        var valueText = SafeGet(() =>
            elem.Patterns.Value.IsSupported ? elem.Patterns.Value.Pattern.Value.ValueOrDefault : null);

        return new UiaElementNode(
            name,
            autoId,
            ctrlType,
            cls,
            rect,
            isOffscreen,
            isEnabled,
            hasFocus,
            help,
            runtimeId,
            valueText,
            children);
    }

    static T? SafeGet<T>(Func<T> getter)
    {
        try
        {
            return getter();
        }
#pragma warning disable CA1031
        catch
#pragma warning restore CA1031
        {
            return default;
        }
    }

    public void Dispose() => automation.Dispose();
}
