namespace Stagecraft.Slides.Model;

/// <summary>Builds one <see cref="SlideElement"/> from its verb, positional values and option tokens.</summary>
static class SlideElementBuilder
{
    public static SlideElement Build(
        string verb,
        string? text,
        IReadOnlyList<string>? items,
        string? icon,
        IReadOnlyList<string> tokens,
        IReadOnlyList<SlideElement> children,
        List<string> warnings)
    {
        var s = new State { Text = text ?? "", Items = items?.ToList() ?? [], Icon = icon };
        if (verb is "image" or "video" && !string.IsNullOrEmpty(s.Text))
        {
            s.Media = new SlideMediaSpec { Kind = verb, Path = s.Text, Rounded = 18f };
        }

        for (var i = 0; i < tokens.Count; i++)
        {
            var tok = tokens[i];
            var w = tok.ToLowerInvariant();
            var hasNext = i + 1 < tokens.Count;
            var next = hasNext ? tokens[i + 1] : "";

            if (verb == "media" && i == 0 && w is "frame" or "screenshot" or "clip" or "image" or "video")
            {
                s.Media = new SlideMediaSpec { Kind = w, Shadow = "soft" };
                if (w == "screenshot") s.Media = s.Media with { Rounded = 16f };
                continue;
            }

            switch (w)
            {
                case "id" when hasNext:
                    s.Id = SlideTokens.Unquote(next);
                    i++;
                    continue;
                case "label" when hasNext:
                    s.Label = SlideTokens.Unquote(next);
                    i++;
                    continue;
                case "lang" when hasNext:
                    s.Lang = SlideTokens.Unquote(next).ToLowerInvariant();
                    i++;
                    continue;
                case "highlight" when hasNext:
                    s.Highlight.AddRange(ParseLines(next));
                    i++;
                    continue;
                case "at" when hasNext && SlideTokens.TryPair(next, out var px, out var py):
                    s.Placement = s.Placement with { XPercent = px, YPercent = py };
                    i++;
                    continue;
                case "at" when hasNext && string.Equals(next, "take", StringComparison.OrdinalIgnoreCase) && i + 2 < tokens.Count:
                    s.MediaOrDefault(verb);
                    s.Media = s.Media! with { TakeSeconds = SlideTokens.Seconds(tokens[i + 2]) };
                    i += 2;
                    continue;
                case "at" when hasNext && SlideTokens.IsDuration(next):
                    s.MediaOrDefault(verb);
                    s.Media = s.Media! with { TakeSeconds = SlideTokens.Seconds(next) };
                    i++;
                    continue;
                case "from" when hasNext && verb == "stat":
                    s.CountFrom = SlideTokens.Number(next, 0);
                    i++;
                    continue;
                case "from" when hasNext:
                {
                    var j = string.Equals(next, "take", StringComparison.OrdinalIgnoreCase) ? i + 2 : i + 1;
                    if (j < tokens.Count)
                    {
                        s.MediaOrDefault(verb);
                        s.Media = s.Media! with { TakeSeconds = SlideTokens.Seconds(tokens[j]) };
                    }
                    i = j;
                    continue;
                }
                case "to" when hasNext:
                {
                    var j = string.Equals(next, "take", StringComparison.OrdinalIgnoreCase) ? i + 2 : i + 1;
                    if (j < tokens.Count)
                    {
                        s.MediaOrDefault(verb);
                        s.Media = s.Media! with { TakeEndSeconds = SlideTokens.Seconds(tokens[j]) };
                    }
                    i = j;
                    continue;
                }
                case "of" when hasNext:
                    s.MediaOrDefault(verb);
                    s.Media = s.Media! with { CropTarget = next };
                    i++;
                    continue;
                case "crop" when hasNext:
                    s.MediaOrDefault(verb);
                    s.Media = ParseCrop(next, s.Media!, warnings);
                    i++;
                    continue;
                case "rounded" when hasNext:
                    s.MediaOrDefault(verb);
                    s.Media = s.Media! with { Rounded = (float)SlideTokens.Number(next, 14) };
                    i++;
                    continue;
                case "shadow" when hasNext:
                    s.MediaOrDefault(verb);
                    s.Media = s.Media! with { Shadow = next.ToLowerInvariant() };
                    i++;
                    continue;
                case "fit" when hasNext:
                    s.MediaOrDefault(verb);
                    s.Media = s.Media! with { Fit = next.ToLowerInvariant() };
                    i++;
                    continue;
                case "speed" when hasNext:
                    s.MediaOrDefault(verb);
                    s.Media = s.Media! with { Speed = Math.Max(0.05, SlideTokens.Number(next, 1)) };
                    i++;
                    continue;
                case "size" when hasNext && SlideTokens.TryPair(next, out var pw, out var ph):
                    s.Placement = s.Placement with { WidthPercent = pw, HeightPercent = ph };
                    i++;
                    continue;
                case "align" when hasNext:
                    s.Placement = s.Placement with { Align = next.ToLowerInvariant() };
                    i++;
                    continue;
                case "rotate" when hasNext:
                    s.Placement = s.Placement with { RotateDegrees = (float)SlideTokens.Number(next, 0) };
                    i++;
                    continue;
                case "z" when hasNext:
                    s.Placement = s.Placement with { Z = (int)SlideTokens.Number(next, 0) };
                    i++;
                    continue;
                case "fill" when hasNext:
                    s.Fill = SlideTokens.Unquote(next);
                    i++;
                    continue;
                case "stroke" when hasNext:
                    s.Stroke = SlideTokens.Unquote(next);
                    i++;
                    continue;
                case "width" when hasNext:
                    s.StrokeWidth = (float)SlideTokens.Number(next, 3);
                    i++;
                    continue;
                case "style" when hasNext:
                    s.SizeRole = next.ToLowerInvariant();
                    i++;
                    continue;
                case "color" when hasNext:
                    s.Color = SlideTokens.Unquote(next);
                    i++;
                    continue;
                case "trim" or "blur" when hasNext:
                    s.Flags.Add(w + "=" + next);
                    i++;
                    continue;
                case "loop" or "muted":
                    if (s.Media is not null) s.Media = w == "loop" ? s.Media with { Loop = true } : s.Media with { Muted = true };
                    s.Flags.Add(w);
                    continue;
                case "cover" or "contain":
                    s.MediaOrDefault(verb);
                    s.Media = s.Media! with { Fit = w };
                    continue;
                case "rect" or "circle" or "line" or "arrow" when verb == "shape":
                    s.ShapeKind = w;
                    continue;
            }

            if (tok.StartsWith("keys:", StringComparison.OrdinalIgnoreCase))
            {
                s.Keys = SlideTokens.Unquote(tok["keys:".Length..]);
            }
            else if (SlideElementParser.IsIconToken(tok))
            {
                s.Icon ??= SlideElementParser.NormalizeIcon(tok);
            }
            else if (SlideTokens.IsString(tok) && string.IsNullOrEmpty(s.Text))
            {
                s.Text = SlideTokens.Unquote(tok);
                if (verb is "image" or "video") s.Media = new SlideMediaSpec { Kind = verb, Path = s.Text, Rounded = 18f };
                else if (s.Media is { Kind: "image" or "video", Path: null }) s.Media = s.Media with { Path = s.Text };
            }
            else if (SlideTokens.IsList(tok) && s.Items.Count == 0)
            {
                s.Items = SlideTokens.ListItems(tok);
            }
            else if (SlideElementParser.IsKnownFlag(w))
            {
                s.Flags.Add(w);
            }
            else
            {
                warnings.Add($"slide `{verb}`: ignored `{tok}`.");
            }
        }

        if (verb is "image" or "video" or "logo" && string.IsNullOrEmpty(s.Text) && s.Media?.Path is null)
        {
            warnings.Add($"slide `{verb}` has no file.");
        }

        return new SlideElement
        {
            Verb = verb,
            Id = s.Id,
            Text = s.Text,
            Items = s.Items,
            Label = s.Label,
            Icon = s.Icon,
            KeysChord = s.Keys,
            CodeLanguage = s.Lang,
            HighlightLines = s.Highlight,
            Media = s.Media,
            Placement = s.Placement == new SlidePlacement() ? null : s.Placement,
            ShapeKind = s.ShapeKind,
            FillColor = s.Fill,
            StrokeColor = s.Stroke,
            StrokeWidth = s.StrokeWidth,
            Color = s.Color,
            SizeRole = s.SizeRole,
            CountFrom = s.CountFrom,
            Flags = s.Flags,
            Children = children,
        };
    }

    static SlideMediaSpec ParseCrop(string tok, SlideMediaSpec media, List<string> warnings)
    {
        if (!SlideTokens.TryCall(tok, "rect", out var inner))
        {
            warnings.Add($"`crop` expects rect(<target>) or rect(x, y, w, h), got `{tok}`.");
            return media;
        }
        var parts = inner.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 4 && parts.All(SlideTokens.IsNumber))
        {
            return media with { CropRect = parts.Select(p => (int)SlideTokens.Number(p, 0)).ToList() };
        }
        return media with { CropTarget = inner };
    }

    static IEnumerable<int> ParseLines(string tok)
    {
        var raw = SlideTokens.IsList(tok) ? SlideTokens.ListItems(tok) : [SlideTokens.Unquote(tok)];
        foreach (var part in raw.SelectMany(r => r.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)))
        {
            var range = part.Split(["..", "-"], StringSplitOptions.TrimEntries);
            if (range.Length == 2 && SlideTokens.TryNumber(range[0], out var a) && SlideTokens.TryNumber(range[1], out var b))
            {
                for (var n = (int)a; n <= (int)b; n++) yield return n;
            }
            else if (SlideTokens.TryNumber(part, out var single))
            {
                yield return (int)single;
            }
        }
    }

    sealed class State
    {
        public string Text = "";
        public List<string> Items = [];
        public string? Icon;
        public string? Id;
        public string? Label;
        public string? Keys;
        public string? Lang;
        public readonly List<int> Highlight = [];
        public SlideMediaSpec? Media;
        public SlidePlacement Placement = new();
        public string? ShapeKind;
        public string? Fill;
        public string? Stroke;
        public float StrokeWidth = 3f;
        public string? Color;
        public string? SizeRole;
        public double? CountFrom;
        public readonly List<string> Flags = [];

        public void MediaOrDefault(string verb) =>
            Media ??= new SlideMediaSpec { Kind = verb is "image" or "video" ? verb : "frame" };
    }
}
