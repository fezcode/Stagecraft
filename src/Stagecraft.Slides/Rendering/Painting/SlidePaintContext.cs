using SkiaSharp;
using Stagecraft.Render.VideoIo;
using Stagecraft.Slides.Animations;
using Stagecraft.Slides.Model;
using Stagecraft.Slides.Theming;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Slides.Rendering;

/// <summary>Everything a painter needs for one frame of one slide.</summary>
public sealed class SlidePaintContext
{
    readonly HashSet<string> warned = new(StringComparer.Ordinal);

    public required SKCanvas Canvas { get; init; }
    public required SlideTheme Theme { get; init; }
    public required SlideDefinition Slide { get; init; }

    /// <summary>Seconds since the slide started.</summary>
    public required double Time { get; init; }

    public required double Duration { get; init; }

    /// <summary>Take time of the footage under the slide (for <c>footage blurred</c>).</summary>
    public double FootageTime { get; init; }

    public IVideoFrameSource? Frames { get; init; }
    public IReadOnlyList<TakeEvent>? Events { get; init; }
    public List<string> Warnings { get; init; } = [];
    public bool SuppressExit { get; init; }

    /// <summary>Nodes whose entrance is replaced by a morph from the previous slide.</summary>
    public IReadOnlySet<SlideNode> Morphed { get; init; } = new HashSet<SlideNode>();

    public float Unit => Theme.Unit;

    public ElementAnimationState State(SlideNode node, StaggerIndex index) =>
        SlideAnimationEngine.Evaluate(Slide, node.Target, Time, Duration, index, Unit, SuppressExit, Morphed.Contains(node));

    public ElementAnimationState State(SlideNode node) => State(node, node.Index);

    /// <summary>Adds a warning once per frame-independent message (painters run every frame).</summary>
    public void WarnOnce(string message)
    {
        if (warned.Add(message)) Warnings.Add(message);
    }
}
