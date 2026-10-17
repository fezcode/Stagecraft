namespace Stagecraft.Slides.Model;

/// <summary>A slide-body statement before interpretation: the same shape from a bound statement or a logged directive.</summary>
sealed record RawSlideNode(
    string Verb,
    string? Text,
    IReadOnlyList<string>? Items,
    string? Icon,
    string? AnimateTarget,
    IReadOnlyList<string> Rest,
    IReadOnlyList<RawSlideNode> Children);

/// <summary>What a slide body yields: elements, animation rules, an optional background.</summary>
sealed class SlideBodyBuilder
{
    public List<SlideElement> Elements { get; } = [];
    public List<SlideAnimationRule> Animations { get; } = [];
    public List<string> Warnings { get; } = [];
    public SlideBackgroundSpec? Background { get; set; }
    public string? SlideId { get; set; }
}

/// <summary>
/// Interprets slide-body statements (spec 04 §2). Elements written on one line without <c>;</c>
/// (<c>left { label "Before"  media frame at take 1.0s }</c>) arrive as one statement whose rest terms hold the
/// following element; a known element verb that is not an option of the current element starts a new one.
/// </summary>
static class SlideElementParser
{
    /// <summary>Options that consume the next token as their value (so a value like <c>style title</c> never starts an element).</summary>
    static readonly IReadOnlySet<string> ValueOptions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "id", "lang", "highlight", "rounded", "rotate", "size", "align", "z", "fill", "stroke", "width", "style", "color",
        "crop", "fit", "shadow", "speed", "from", "to", "of", "trim", "blur",
    };

    /// <summary>Verbs for which <c>label</c> is an option rather than a separate element.</summary>
    static readonly IReadOnlySet<string> LabelOwners = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "chip", "stat", "qr", "icon", "logo", "media", "image", "video",
    };

    static readonly IReadOnlySet<string> KnownFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "loop", "muted", "cover", "contain", "diff", "wipe", "soft", "hard", "none", "dashed", "numbered", "outline",
    };

    public static void Add(RawSlideNode node, SlideBodyBuilder body)
    {
        var segments = node.Verb is "background" or "animate" ? [node.Rest.ToList()] : Split(node.Verb, node.Rest);
        AddSegment(node.Verb, node.Text, node.Items, node.Icon, node.AnimateTarget, segments[0], node.Children, body);
        for (var i = 1; i < segments.Count; i++)
        {
            AddRecovered(segments[i], body);
        }
    }

    static void AddRecovered(List<string> seg, SlideBodyBuilder body)
    {
        var verb = seg[0].ToLowerInvariant();
        var rest = seg.Skip(1).ToList();
        string? text = null;
        IReadOnlyList<string>? items = null;
        string? icon = null;
        string? target = null;
        if (rest.Count > 0 && SlideTokens.TextVerbs.Contains(verb) && SlideTokens.IsString(rest[0]))
        {
            text = SlideTokens.Unquote(rest[0]);
            rest.RemoveAt(0);
        }
        else if (rest.Count > 0 && verb == "bullets" && SlideTokens.IsList(rest[0]))
        {
            items = SlideTokens.ListItems(rest[0]);
            rest.RemoveAt(0);
        }
        else if (rest.Count > 0 && verb == "icon" && IsIconToken(rest[0]))
        {
            icon = NormalizeIcon(rest[0]);
            rest.RemoveAt(0);
        }
        else if (rest.Count > 0 && verb == "animate")
        {
            target = rest[0];
            rest.RemoveAt(0);
        }
        AddSegment(verb, text, items, icon, target, rest, [], body);
    }

    /// <summary>Splits rest tokens at element verbs that cannot be read as an option of the element being parsed.</summary>
    static List<List<string>> Split(string verb, IReadOnlyList<string> rest)
    {
        var segments = new List<List<string>> { new() };
        var current = verb;
        for (var i = 0; i < rest.Count; i++)
        {
            var tok = rest[i];
            var lower = tok.ToLowerInvariant();
            var startsElement = SlideTokens.ElementVerbs.Contains(lower) &&
                                !(lower == "label" && LabelOwners.Contains(current)) &&
                                !(lower is "image" or "video" && current == "media" && segments[^1].Count == 0) &&
                                lower != "animate";
            if (startsElement && current != "animate")
            {
                segments.Add([tok]);
                current = lower;
                continue;
            }
            segments[^1].Add(tok);
            if (ValueOptions.Contains(lower) && i + 1 < rest.Count)
            {
                segments[^1].Add(rest[++i]);
            }
        }
        return segments;
    }

    static void AddSegment(
        string verb,
        string? text,
        IReadOnlyList<string>? items,
        string? icon,
        string? animateTarget,
        IReadOnlyList<string> rest,
        IReadOnlyList<RawSlideNode> children,
        SlideBodyBuilder body)
    {
        switch (verb)
        {
            case "background":
                body.Background = SlideBackgroundParser.Parse(rest, body.Warnings);
                return;
            case "animate":
            {
                var target = animateTarget ?? "title";
                body.Animations.Add(SlideAnimationParser.Parse(target, rest, body.Warnings));
                return;
            }
            case "id":
            {
                var id = text ?? (rest.Count > 0 ? SlideTokens.Unquote(rest[0]) : null);
                if (id is null) return;
                if (body.Elements.Count > 0 && body.Elements[^1].Id is null)
                {
                    body.Elements[^1] = body.Elements[^1] with { Id = id };
                }
                else
                {
                    body.SlideId ??= id;
                }
                return;
            }
        }

        // An element's own `animate <kind> …` (e.g. `divider animate wipe`) becomes a rule targeting it.
        var animateAt = IndexOf(rest, "animate");
        var own = animateAt >= 0 ? rest.Take(animateAt).ToList() : rest.ToList();

        var childBody = new SlideBodyBuilder();
        foreach (var child in children)
        {
            Add(child, childBody);
        }
        body.Animations.AddRange(childBody.Animations);
        body.Warnings.AddRange(childBody.Warnings);
        if (childBody.Background is not null)
        {
            body.Warnings.Add($"`background` inside `{verb}` is ignored; put it directly in the slide body.");
        }

        var element = SlideElementBuilder.Build(verb, text, items, icon, own, childBody.Elements, body.Warnings);
        body.Elements.Add(element);

        if (animateAt >= 0)
        {
            body.Animations.Add(SlideAnimationParser.Parse(element.Id ?? verb, rest.Skip(animateAt + 1).ToList(), body.Warnings));
        }
    }

    static int IndexOf(IReadOnlyList<string> tokens, string word)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            if (string.Equals(tokens[i], word, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return -1;
    }

    internal static bool IsIconToken(string tok) =>
        tok.StartsWith("lucide:", StringComparison.OrdinalIgnoreCase) ||
        tok.StartsWith("phosphor:", StringComparison.OrdinalIgnoreCase) ||
        tok.StartsWith("svg:", StringComparison.OrdinalIgnoreCase);

    /// <summary><c>lucide:"git-merge"</c> → <c>lucide:git-merge</c>.</summary>
    internal static string NormalizeIcon(string tok)
    {
        var colon = tok.IndexOf(':', StringComparison.Ordinal);
        return colon < 0 ? tok : tok[..colon].ToLowerInvariant() + ":" + SlideTokens.Unquote(tok[(colon + 1)..]);
    }

    internal static bool IsKnownFlag(string word) => KnownFlags.Contains(word);
}
