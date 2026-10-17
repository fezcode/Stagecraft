using System.Runtime.CompilerServices;
using SkiaSharp;
using Stagecraft.Render.Directives;
using Stagecraft.Timeline.Events;
using Stagecraft.Timeline.Queries;

namespace Stagecraft.Render.Effects;

/// <summary>Entry points kept for other components (the slides engine redacts footage it embeds).</summary>
public static class EffectsRenderer
{
    static readonly ConditionalWeakTable<IReadOnlyList<TakeEvent>, TakeDirectives> Read = new();

    /// <summary>
    /// Applies the take's active <c>blur</c>/<c>redact</c> regions (tracked, interpolated) to footage pixels before
    /// framing. <paramref name="activeDirectives"/> is ignored: activity is decided from the typed directives so the
    /// result matches the main renderer exactly.
    /// </summary>
    public static void ApplyFootageSpaceRedactions(
        SKCanvas footageCanvas,
        SKBitmap rawFootageBitmap,
        double sourceTime,
        IReadOnlyList<DirectiveSlice> activeDirectives,
        IReadOnlyList<TakeEvent> allEvents)
    {
        ArgumentNullException.ThrowIfNull(footageCanvas);
        ArgumentNullException.ThrowIfNull(rawFootageBitmap);
        ArgumentNullException.ThrowIfNull(allEvents);
        var directives = Read.GetValue(allEvents, DirectiveReader.Read);
        if (!RedactionRenderer.AnyActive(directives.Regions, sourceTime)) return;
        using var image = SKImage.FromBitmap(rawFootageBitmap);
        RedactionRenderer.Apply(footageCanvas, image, directives.Regions, sourceTime);
    }
}
