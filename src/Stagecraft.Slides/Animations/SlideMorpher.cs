using SkiaSharp;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Rendering;

namespace Stagecraft.Slides.Animations;

/// <summary>A node on the previous slide and its counterpart on the next.</summary>
public sealed record MorphPair(SlideNode From, SlideNode To, string Key);

/// <summary>
/// Keynote "Magic Move" continuity (spec 04 §4): elements with the same explicit <c>id</c>, or the same slot and text,
/// animate position, size, colour and opacity between consecutive slides; unmatched elements exit or enter.
/// </summary>
public static class SlideMorpher
{
    /// <summary>Element-level matching (by id, then by verb + text), for callers that only have definitions.</summary>
    public static IReadOnlyList<(SlideElement From, SlideElement To, string Key)> MatchElements(SlideDefinition previousSlide, SlideDefinition currentSlide)
    {
        ArgumentNullException.ThrowIfNull(previousSlide);
        ArgumentNullException.ThrowIfNull(currentSlide);
        var matches = new List<(SlideElement, SlideElement, string)>();
        var used = new HashSet<SlideElement>();
        foreach (var curr in currentSlide.Elements)
        {
            SlideElement? match = null;
            string? key = null;
            if (!string.IsNullOrWhiteSpace(curr.Id))
            {
                match = previousSlide.Elements.FirstOrDefault(p => !used.Contains(p) && string.Equals(p.Id, curr.Id, StringComparison.OrdinalIgnoreCase));
                key = "id:" + curr.Id;
            }
            if (match is null && !string.IsNullOrWhiteSpace(curr.Text))
            {
                match = previousSlide.Elements.FirstOrDefault(p => !used.Contains(p) &&
                    string.Equals(p.Verb, curr.Verb, StringComparison.OrdinalIgnoreCase) && string.Equals(p.Text, curr.Text, StringComparison.Ordinal));
                key = $"{curr.Verb}:{curr.Text}";
            }
            if (match is null) continue;
            used.Add(match);
            matches.Add((match, curr, key!));
        }
        return matches;
    }

    /// <summary>Node-level matching between two laid-out slides: explicit ids first, then same role, kind and text.</summary>
    public static IReadOnlyList<MorphPair> MatchNodes(SlideScene previous, SlideScene current)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(current);
        var pairs = new List<MorphPair>();
        var used = new HashSet<SlideNode>();
        foreach (var to in current.Nodes)
        {
            SlideNode? from = null;
            string key;
            if (to.Element?.Id is { } id)
            {
                key = "id:" + id;
                from = previous.Nodes.FirstOrDefault(p => !used.Contains(p) && p.Kind == to.Kind &&
                    string.Equals(p.Element?.Id, id, StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                key = $"{to.Target.Role}:{to.Kind}:{to.Text}";
                if (to.Text.Length > 0 || to.Kind is not SlideNodeKind.Text)
                {
                    from = previous.Nodes.FirstOrDefault(p => !used.Contains(p) && p.Kind == to.Kind && p.Element?.Id is null &&
                        p.Target.Role == to.Target.Role && string.Equals(p.Text, to.Text, StringComparison.Ordinal) &&
                        string.Equals(p.Icon, to.Icon, StringComparison.Ordinal));
                }
            }
            if (from is null) continue;
            used.Add(from);
            pairs.Add(new MorphPair(from, to, key));
        }
        return pairs;
    }

    public static SKRect InterpolateRect(SKRect from, SKRect to, double progress)
    {
        var t = (float)Math.Clamp(progress, 0.0, 1.0);
        return new SKRect(
            from.Left + (to.Left - from.Left) * t,
            from.Top + (to.Top - from.Top) * t,
            from.Right + (to.Right - from.Right) * t,
            from.Bottom + (to.Bottom - from.Bottom) * t);
    }

    /// <summary>The canvas matrix that maps <paramref name="rect"/> onto <paramref name="target"/> (translate + scale).</summary>
    public static SKMatrix MapRect(SKRect rect, SKRect target)
    {
        var sx = rect.Width <= 0 ? 1 : target.Width / rect.Width;
        var sy = rect.Height <= 0 ? 1 : target.Height / rect.Height;
        return SKMatrix.CreateTranslation(-rect.Left, -rect.Top)
            .PostConcat(SKMatrix.CreateScale(sx, sy))
            .PostConcat(SKMatrix.CreateTranslation(target.Left, target.Top));
    }
}
