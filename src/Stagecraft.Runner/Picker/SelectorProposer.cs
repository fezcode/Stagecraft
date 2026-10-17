using System.Globalization;
using Stagecraft.Runner.Resolution;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Picker;

/// <summary>
/// Synthesizes the shortest unique <c>.stage</c> selector for a hovered UIA element inside a target window
/// and formats window-relative coordinate expressions (spec 02 §9).
/// </summary>
public static class SelectorProposer
{
    public static string ProposeSelector(UiaElementNode target, UiaElementNode windowRoot)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(windowRoot);

        // The hit element comes from its own UIA call (FromPoint), so it is never the same object as the node in
        // the window snapshot: find that node by runtime id (or bounds + type + name + id), then compare references.
        target = windowRoot.EnumerateDescendants().FirstOrDefault(n => n.IsSameElement(target)) ?? target;

        var visible = windowRoot.EnumerateDescendants().Where(n => !n.IsOffscreen).ToList();
        if (!visible.Contains(target))
        {
            visible = windowRoot.EnumerateDescendants().ToList();
        }

        // 1. Unique by Name alone: ui:"Name"
        if (!string.IsNullOrEmpty(target.Name))
        {
            var sameName = visible.Where(n => string.Equals(n.Name, target.Name, StringComparison.Ordinal)).ToList();
            if (sameName.Count == 1 && ReferenceEquals(sameName[0], target))
            {
                return $"ui:\"{Escape(target.Name)}\"";
            }
        }

        // 2. Unique by ControlType + Name: ui[type=..., name="..."]
        if (!string.IsNullOrEmpty(target.Name) && !string.IsNullOrEmpty(target.ControlType))
        {
            var sameTypeAndName = visible.Where(n =>
                string.Equals(n.ControlType, target.ControlType, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(n.Name, target.Name, StringComparison.Ordinal)).ToList();
            if (sameTypeAndName.Count == 1 && ReferenceEquals(sameTypeAndName[0], target))
            {
                return $"ui[type={FormatTokenOrString(target.ControlType)}, name=\"{Escape(target.Name)}\"]";
            }
        }

        // 3. Unique by AutomationId: ui[id="..."] (`#` after a selector is an index, never an id)
        if (!string.IsNullOrEmpty(target.AutomationId))
        {
            var sameId = visible.Where(n => string.Equals(n.AutomationId, target.AutomationId, StringComparison.Ordinal)).ToList();
            if (sameId.Count == 1 && ReferenceEquals(sameId[0], target))
            {
                return $"ui[id=\"{Escape(target.AutomationId)}\"]";
            }
        }

        // 4. Parent chain disambiguation: parent > child
        var parentMap = BuildParentMap(windowRoot);
        if (parentMap.TryGetValue(target, out var parent) && !ReferenceEquals(parent, windowRoot))
        {
            var parentSel = TrySimpleUniqueSelector(parent, visible);
            if (parentSel is not null)
            {
                var leafSel = !string.IsNullOrEmpty(target.Name)
                    ? $"ui:\"{Escape(target.Name)}\""
                    : $"ui[type={FormatTokenOrString(target.ControlType)}]";
                var siblingsMatch = parent.ChildNodes.Where(c => MatchesSimpleLeaf(c, target)).ToList();
                if (siblingsMatch.Count == 1 && ReferenceEquals(siblingsMatch[0], target))
                {
                    return $"{parentSel} > {leafSel}";
                }
            }
        }

        // 5. Fallback with #n index (1-based)
        if (!string.IsNullOrEmpty(target.Name))
        {
            var sameTypeAndName = visible.Where(n =>
                string.Equals(n.ControlType, target.ControlType, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(n.Name, target.Name, StringComparison.Ordinal)).ToList();
            var idx = sameTypeAndName.FindIndex(n => ReferenceEquals(n, target));
            if (idx >= 0)
            {
                return $"ui[type={FormatTokenOrString(target.ControlType)}, name=\"{Escape(target.Name)}\"] #{idx + 1}";
            }
        }

        var sameType = visible.Where(n =>
            string.Equals(n.ControlType, target.ControlType, StringComparison.OrdinalIgnoreCase)).ToList();
        var typeIdx = Math.Max(0, sameType.FindIndex(n => ReferenceEquals(n, target)));
        return $"ui[type={FormatTokenOrString(target.ControlType)}] #{typeIdx + 1}";
    }

    public static (int X, int Y) ToWindowRelativeCoordinates(PixelPoint screenPoint, PixelRect windowBounds) =>
        (screenPoint.X - windowBounds.X, screenPoint.Y - windowBounds.Y);

    public static string FormatPointMarkerDeclaration(string markerName, int relX, int relY)
    {
        var clean = NormalizeMarkerName(markerName);
        return string.Create(CultureInfo.InvariantCulture, $"marker @{clean} = ({relX}, {relY})");
    }

    public static string FormatSelectorMarkerDeclaration(string markerName, string selectorText)
    {
        var clean = NormalizeMarkerName(markerName);
        return $"marker @{clean} = {selectorText}";
    }

    public static string NormalizeMarkerName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var trimmed = name.Trim().TrimStart('@');
        return string.IsNullOrWhiteSpace(trimmed) ? "picked" : trimmed;
    }

    static string? TrySimpleUniqueSelector(UiaElementNode node, List<UiaElementNode> visible)
    {
        if (!string.IsNullOrEmpty(node.Name))
        {
            var byName = visible.Where(n => string.Equals(n.Name, node.Name, StringComparison.Ordinal)).ToList();
            if (byName.Count == 1 && ReferenceEquals(byName[0], node))
            {
                return $"ui:\"{Escape(node.Name)}\"";
            }
        }
        if (!string.IsNullOrEmpty(node.AutomationId))
        {
            var byId = visible.Where(n => string.Equals(n.AutomationId, node.AutomationId, StringComparison.Ordinal)).ToList();
            if (byId.Count == 1 && ReferenceEquals(byId[0], node))
            {
                return $"ui[id=\"{Escape(node.AutomationId)}\"]";
            }
        }
        return null;
    }

    static bool MatchesSimpleLeaf(UiaElementNode candidate, UiaElementNode target) =>
        !string.IsNullOrEmpty(target.Name)
            ? string.Equals(candidate.Name, target.Name, StringComparison.Ordinal)
            : string.Equals(candidate.ControlType, target.ControlType, StringComparison.OrdinalIgnoreCase);

    static Dictionary<UiaElementNode, UiaElementNode> BuildParentMap(UiaElementNode root)
    {
        var map = new Dictionary<UiaElementNode, UiaElementNode>(ReferenceEqualityComparer.Instance);
        void Walk(UiaElementNode parent)
        {
            foreach (var child in parent.ChildNodes)
            {
                map[child] = parent;
                Walk(child);
            }
        }
        Walk(root);
        return map;
    }

    static bool IsSimpleIdent(string text) =>
        text.Length > 0 &&
        (char.IsLetter(text[0]) || text[0] == '_') &&
        text.All(c => char.IsLetterOrDigit(c) || c is '_' or '-');

    static string FormatTokenOrString(string value) =>
        IsSimpleIdent(value) ? value : $"\"{Escape(value)}\"";

    static string Escape(string s) =>
        s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
}
