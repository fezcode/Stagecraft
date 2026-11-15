using Stagecraft.Lang.Registry;

namespace Stagecraft.Render.Directives;

/// <summary>
/// The exact <c>directive.name</c> values the runner writes: the statement's verb full name from the language
/// catalog (<c>Catalog.Render.cs</c>), e.g. <c>"zoom to"</c>, <c>"pan"</c>, <c>"effect"</c>. Every name is checked
/// against <see cref="StatementRegistry.Default"/> when the class is first used, so a renamed verb fails loudly.
/// </summary>
public static class DirectiveNames
{
    // Declared first: static initialisers run in textual order.
    /// <summary>The catalog's render verbs by full name.</summary>
    internal static IReadOnlyDictionary<string, VerbSpec> RenderVerbs { get; } = StatementRegistry.Default.Verbs
        .Where(v => v.Kind == StatementKind.Render)
        .GroupBy(v => v.FullName, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

    public static readonly string Cursor = Verb("cursor");
    public static readonly string CursorHide = Verb("cursor hide");
    public static readonly string CursorShow = Verb("cursor show");
    public static readonly string ZoomTo = Verb("zoom to");
    public static readonly string ZoomOut = Verb("zoom out");
    public static readonly string ZoomBy = Verb("zoom by");
    public static readonly string ZoomPunch = Verb("zoom punch");
    public static readonly string ZoomDrift = Verb("zoom drift");
    public static readonly string ZoomPulse = Verb("zoom pulse");
    public static readonly string FollowCursor = Verb("follow cursor");
    public static readonly string FollowOff = Verb("follow off");
    public static readonly string Pan = Verb("pan");
    public static readonly string Shake = Verb("shake");
    public static readonly string Caption = Verb("caption");
    public static readonly string Callout = Verb("callout");
    public static readonly string Keycast = Verb("keycast");
    public static readonly string TitleCard = Verb("title-card");
    public static readonly string Highlight = Verb("highlight");
    public static readonly string Spotlight = Verb("spotlight");
    public static readonly string Blur = Verb("blur");
    public static readonly string Redact = Verb("redact");
    public static readonly string Magnify = Verb("magnify");
    public static readonly string AnnotateArrow = Verb("annotate arrow");
    public static readonly string AnnotateBox = Verb("annotate box");
    public static readonly string AnnotateCircle = Verb("annotate circle");
    public static readonly string Confetti = Verb("confetti");
    public static readonly string Transition = Verb("transition");
    public static readonly string Effect = Verb("effect");
    public static readonly string Chapter = Verb("chapter");
    public static readonly string Beat = Verb("beat");
    public static readonly string Cut = Verb("cut");
    public static readonly string SpeedRamp = Verb("speed-ramp");
    public static readonly string Deck = Verb("deck");
    public static readonly string Slide = Verb("slide");

    /// <summary>Every directive name the renderer understands.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Cursor, CursorHide, CursorShow, ZoomTo, ZoomOut, ZoomBy, ZoomPunch, ZoomDrift, ZoomPulse, FollowCursor, FollowOff, Pan, Shake, Caption, Callout,
        Keycast, TitleCard, Highlight, Spotlight, Blur, Redact, Magnify, AnnotateArrow, AnnotateBox, AnnotateCircle,
        Confetti, Transition, Effect, Chapter, Beat, Cut, SpeedRamp, Deck, Slide,
    ];

    static string Verb(string fullName) =>
        RenderVerbs.ContainsKey(fullName)
            ? fullName
            : throw new InvalidOperationException($"`{fullName}` is not a render directive in the language catalog");

    /// <summary>
    /// The argument key the runner writes for <paramref name="name"/> of <paramref name="verb"/>; throws when the
    /// catalog has no such positional or option, so the reader can never look for a key the runner never writes.
    /// </summary>
    public static string Arg(string verb, string name)
    {
        if (!RenderVerbs.TryGetValue(verb, out var spec))
        {
            throw new InvalidOperationException($"`{verb}` is not a render directive in the language catalog");
        }
        var known = spec.Positionals.Concat(spec.Options).Any(a => a.Name == name);
        return known ? name : throw new InvalidOperationException($"`{verb}` has no argument `{name}` in the language catalog");
    }
}

/// <summary>Keys DirectiveLogger adds itself (not catalog arguments).</summary>
public static class LoggerKeys
{
    /// <summary>Seconds of a <c>&lt;d&gt;</c> lifespan (blur, redact), already speed-scaled.</summary>
    public const string LifespanSeconds = "lifespanSeconds";

    /// <summary><c>scene</c> or <c>take</c> lifespan scope.</summary>
    public const string Scope = "scope";

    /// <summary>Unbound trailing words (e.g. the parameters of <c>effect</c>).</summary>
    public const string Rest = "rest";

    /// <summary>Slide body elements.</summary>
    public const string Elements = "elements";

    /// <summary>Take-unique id that <c>track.rect</c> updates use as their <c>id</c>.</summary>
    public const string TrackId = "trackId";

    /// <summary>Suffix of a time option meaning "from the take start" (e.g. <c>untilFromTake</c>).</summary>
    public const string FromTakeSuffix = "FromTake";
}
