using SkiaSharp;
using Stagecraft.Slides.Model;

namespace Stagecraft.Slides.Animations;

public sealed record MorphedElementPair(
    string MatchKey,
    SlideElement FromElement,
    SlideElement ToElement,
    SKRect FromRect,
    SKRect ToRect);

/// <summary>
/// Matches elements between consecutive slides for Keynote "Magic Move" style <c>morph</c> continuity (spec 04 §4):
/// matches by explicit <c>id</c> first, or by identical <c>(Verb, Text)</c>.
/// </summary>
public static class SlideMorpher
{
    public static IReadOnlyList<(SlideElement From, SlideElement To, string Key)> MatchElements(
        SlideDefinition previousSlide,
        SlideDefinition currentSlide)
    {
        ArgumentNullException.ThrowIfNull(previousSlide);
        ArgumentNullException.ThrowIfNull(currentSlide);

        var matches = new List<(SlideElement From, SlideElement To, string Key)>();
        var usedPrev = new HashSet<SlideElement>();

        foreach (var curr in currentSlide.Elements)
        {
            SlideElement? match = null;
            string? key = null;

            if (!string.IsNullOrWhiteSpace(curr.Id))
            {
                match = previousSlide.Elements.FirstOrDefault(p =>
                    !usedPrev.Contains(p) &&
                    string.Equals(p.Id, curr.Id, StringComparison.OrdinalIgnoreCase));
                if (match is not null) key = $"id:{curr.Id}";
            }

            if (match is null && !string.IsNullOrWhiteSpace(curr.Text))
            {
                match = previousSlide.Elements.FirstOrDefault(p =>
                    !usedPrev.Contains(p) &&
                    string.Equals(p.Verb, curr.Verb, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(p.Text, curr.Text, StringComparison.Ordinal));
                if (match is not null) key = $"{curr.Verb}:{curr.Text}";
            }

            if (match is not null && key is not null)
            {
                usedPrev.Add(match);
                matches.Add((match, curr, key));
            }
        }

        return matches;
    }

    public static SKRect InterpolateRect(SKRect from, SKRect to, double progress)
    {
        var t = SmoothStep(Math.Clamp(progress, 0.0, 1.0));
        return new SKRect(
            (float)(from.Left + (to.Left - from.Left) * t),
            (float)(from.Top + (to.Top - from.Top) * t),
            (float)(from.Right + (to.Right - from.Right) * t),
            (float)(from.Bottom + (to.Bottom - from.Bottom) * t));
    }

    static double SmoothStep(double x) => x * x * (3.0 - 2.0 * x);
}
