using System.Globalization;
using System.Text.Json;
using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Formatting;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Slides.Model;

/// <summary>
/// Parses <see cref="SlideDefinition"/>s from either bound <c>.stage</c> AST statements or <see cref="DirectiveEvent"/>s in <c>events.jsonl</c>.
/// </summary>
public static class SlideParser
{
    public static IReadOnlyList<SlideDefinition> ExtractSlidesFromScript(BoundScript script)
    {
        ArgumentNullException.ThrowIfNull(script);
        var list = new List<SlideDefinition>();
        foreach (var scene in script.Scenes)
        {
            CollectSlidesFromStatements(scene.Children, list);
        }
        return list;
    }

    static void CollectSlidesFromStatements(IReadOnlyList<BoundStatement> statements, List<SlideDefinition> output)
    {
        foreach (var s in statements)
        {
            if (s.Verb == "slide")
            {
                output.Add(FromBoundStatement(s));
            }
            else if (s.Children.Count > 0)
            {
                CollectSlidesFromStatements(s.Children, output);
            }
        }
    }

    public static SlideDefinition FromBoundStatement(BoundStatement stmt)
    {
        ArgumentNullException.ThrowIfNull(stmt);
        var layout = stmt.Values.GetOrDefault<string>("layout") ?? "hero";
        var duration = stmt.Values.Has("duration") ? stmt.Values.Get<double>("duration") : 3.5;
        var isOver = stmt.Values.GetOrDefault<bool>("over");
        var trans = stmt.Values.GetOrDefault<TransitionSpec>("transition");
        var restTokens = stmt.Rest.Select(TermPrinter.Print).ToList();

        var overlayPos = "bottom";
        var overlayHeightPct = 34.0;
        var morph = string.Equals(trans?.Name, "morph", StringComparison.OrdinalIgnoreCase) ||
                    restTokens.Any(t => string.Equals(t, "morph", StringComparison.OrdinalIgnoreCase));

        for (var i = 0; i < restTokens.Count; i++)
        {
            if (string.Equals(restTokens[i], "position", StringComparison.OrdinalIgnoreCase) && i + 1 < restTokens.Count)
            {
                overlayPos = restTokens[++i].Trim('"');
            }
            else if (string.Equals(restTokens[i], "height", StringComparison.OrdinalIgnoreCase) && i + 1 < restTokens.Count)
            {
                overlayHeightPct = ParseNumberOrPercent(restTokens[++i], 34.0);
            }
        }

        var elements = new List<SlideElement>();
        var animations = new List<SlideAnimationRule>();
        var background = new SlideBackgroundSpec();
        string? explicitSlideId = null;

        foreach (var child in stmt.Children)
        {
            if (child.Verb == "background")
            {
                background = ParseBackgroundTokens(child.Rest.Select(TermPrinter.Print).ToList());
            }
            else if (child.Verb == "animate")
            {
                animations.Add(ParseAnimationRule(
                    child.Values.GetOrDefault<string>("element") ?? "title",
                    child.Rest.Select(TermPrinter.Print).ToList()));
            }
            else if (child.Verb == "id")
            {
                explicitSlideId = child.Values.GetOrDefault<StringLiteral>("text")?.Display;
            }
            else
            {
                var el = ParseElementFromBound(child, explicitSlideId);
                elements.Add(el);
            }
        }

        if (elements.Any(e => e.Verb == "divider" && e.Text.Contains("wipe", StringComparison.OrdinalIgnoreCase)))
        {
            animations.Add(new SlideAnimationRule("divider", "wipe", 0.7));
        }

        return new SlideDefinition
        {
            Layout = layout.ToLowerInvariant(),
            DurationSeconds = Math.Max(0.5, duration),
            TransitionKind = trans?.Name,
            TransitionDurationSeconds = trans?.Seconds ?? 0.4,
            IsOverlay = isOver,
            OverlayPosition = overlayPos,
            OverlayHeightPercent = overlayHeightPct,
            MorphFromPrevious = morph,
            Background = background,
            Elements = elements,
            Animations = animations,
        };
    }

    static SlideElement ParseElementFromBound(BoundStatement child, string? defaultId)
    {
        var text = child.Values.GetOrDefault<StringLiteral>("text")?.Display ?? "";
        var items = child.Values.GetOrDefault<IReadOnlyList<StringLiteral>>("items")?.Select(s => s.Display).ToList() ?? [];
        var iconRef = child.Values.GetOrDefault<IconRef>("icon");
        var iconStr = iconRef is not null ? $"{iconRef.Set}:{iconRef.Name}" : null;
        var rest = child.Rest.Select(TermPrinter.Print).ToList();

        var subChildren = child.Children.Select(c => ParseElementFromBound(c, null)).ToList();
        return PopulateElementRest(child.Verb, defaultId, text, items, iconStr, rest, subChildren);
    }

    public static SlideDefinition FromDirectiveEvent(DirectiveEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        var args = evt.Args;
        var layout = TryString(args, "layout") ?? "hero";
        var duration = evt.Duration ?? 3.5;
        var isOver = TryBool(args, "over") ?? false;
        string? transName = null;
        var transDur = 0.4;

        if (args.TryGetValue("transition", out var trEl))
        {
            if (trEl.ValueKind == JsonValueKind.String)
            {
                transName = trEl.GetString();
            }
            else if (trEl.ValueKind == JsonValueKind.Object)
            {
                if (trEl.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String) transName = n.GetString();
                if (trEl.TryGetProperty("seconds", out var s) && s.TryGetDouble(out var sd)) transDur = sd;
            }
        }

        var rest = TryStringArray(args, "rest");
        var overlayPos = TryString(args, "position") ?? "bottom";
        var overlayHeightPct = 34.0;
        var morph = string.Equals(transName, "morph", StringComparison.OrdinalIgnoreCase) ||
                    rest.Any(r => string.Equals(r, "morph", StringComparison.OrdinalIgnoreCase));

        for (var i = 0; i < rest.Count; i++)
        {
            if (string.Equals(rest[i], "position", StringComparison.OrdinalIgnoreCase) && i + 1 < rest.Count)
            {
                overlayPos = rest[++i].Trim('"');
            }
            else if (string.Equals(rest[i], "height", StringComparison.OrdinalIgnoreCase) && i + 1 < rest.Count)
            {
                overlayHeightPct = ParseNumberOrPercent(rest[++i], 34.0);
            }
        }

        var elements = new List<SlideElement>();
        var animations = new List<SlideAnimationRule>();
        var background = new SlideBackgroundSpec();

        if (args.TryGetValue("elements", out var elArr) && elArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in elArr.EnumerateArray())
            {
                ParseJsonElementNode(item, elements, animations, ref background);
            }
        }

        // Also support shorthand top-level args (e.g. from unit tests or synthetic events)
        foreach (var slot in new[] { "kicker", "title", "subtitle", "body", "quote", "author", "code", "qr", "logo", "stat" })
        {
            if (TryString(args, slot) is { } val && !elements.Any(e => e.Verb == slot))
            {
                elements.Add(new SlideElement { Verb = slot, Text = val });
            }
        }
        if (args.TryGetValue("bullets", out var bEl) && bEl.ValueKind == JsonValueKind.Array && !elements.Any(e => e.Verb == "bullets"))
        {
            var bItems = bEl.EnumerateArray()
                .Where(x => x.ValueKind == JsonValueKind.String)
                .Select(x => x.GetString() ?? "")
                .ToList();
            elements.Add(new SlideElement { Verb = "bullets", Items = bItems });
        }

        return new SlideDefinition
        {
            Layout = layout.ToLowerInvariant(),
            DurationSeconds = Math.Max(0.5, duration),
            TransitionKind = transName,
            TransitionDurationSeconds = transDur,
            IsOverlay = isOver,
            OverlayPosition = overlayPos,
            OverlayHeightPercent = overlayHeightPct,
            MorphFromPrevious = morph,
            Background = background,
            Elements = elements,
            Animations = animations,
        };
    }

    static void ParseJsonElementNode(
        JsonElement node,
        List<SlideElement> elements,
        List<SlideAnimationRule> animations,
        ref SlideBackgroundSpec background)
    {
        if (node.ValueKind != JsonValueKind.Object) return;
        var verb = node.TryGetProperty("verb", out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "text") : "text";
        var text = node.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? (t.GetString() ?? "") : "";
        var icon = node.TryGetProperty("icon", out var ic) && ic.ValueKind == JsonValueKind.String ? ic.GetString() : null;
        var items = new List<string>();
        if (node.TryGetValueArray("items", out var itArr)) items.AddRange(itArr);
        var rest = new List<string>();
        if (node.TryGetValueArray("rest", out var rArr)) rest.AddRange(rArr);

        if (verb == "background")
        {
            background = ParseBackgroundTokens(rest);
            return;
        }
        if (verb == "animate")
        {
            var elemTarget = node.TryGetProperty("element", out var elProp) && elProp.ValueKind == JsonValueKind.String
                ? (elProp.GetString() ?? "title")
                : "title";
            animations.Add(ParseAnimationRule(elemTarget, rest));
            return;
        }

        var subChildren = new List<SlideElement>();
        if (node.TryGetProperty("children", out var chArr) && chArr.ValueKind == JsonValueKind.Array)
        {
            var dummyAnim = new List<SlideAnimationRule>();
            var dummyBg = background;
            foreach (var ch in chArr.EnumerateArray())
            {
                ParseJsonElementNode(ch, subChildren, dummyAnim, ref dummyBg);
            }
        }

        elements.Add(PopulateElementRest(verb, null, text, items, icon, rest, subChildren));
    }

    static SlideElement PopulateElementRest(
        string verb,
        string? explicitId,
        string text,
        List<string> items,
        string? icon,
        List<string> rest,
        List<SlideElement> children)
    {
        string? label = null;
        string? keysChord = null;
        string? codeLang = null;
        var highlightLines = new List<int>();
        double? takeTime = null;
        float rounded = 12f;
        var softShadow = true;
        double? freeX = null;
        double? freeY = null;
        double? freeW = null;
        double? freeH = null;
        var rotateDeg = 0f;
        string? id = explicitId;
        string? shapeKind = null;
        string? fillColor = null;
        string? strokeColor = null;

        for (var i = 0; i < rest.Count; i++)
        {
            var tok = rest[i].Trim('"');
            if (string.Equals(tok, "label", StringComparison.OrdinalIgnoreCase) && i + 1 < rest.Count)
            {
                label = rest[++i].Trim('"');
            }
            else if (string.Equals(tok, "id", StringComparison.OrdinalIgnoreCase) && i + 1 < rest.Count)
            {
                id = rest[++i].Trim('"');
            }
            else if (tok.StartsWith("keys:", StringComparison.OrdinalIgnoreCase))
            {
                keysChord = tok["keys:".Length..].Trim('"');
            }
            else if (tok.StartsWith("lucide:", StringComparison.OrdinalIgnoreCase) || tok.StartsWith("phosphor:", StringComparison.OrdinalIgnoreCase))
            {
                icon ??= tok.Replace("\"", "", StringComparison.Ordinal);
            }
            else if (string.Equals(tok, "lang", StringComparison.OrdinalIgnoreCase) && i + 1 < rest.Count)
            {
                codeLang = rest[++i].Trim('"');
            }
            else if (string.Equals(tok, "highlight", StringComparison.OrdinalIgnoreCase) && i + 1 < rest.Count)
            {
                var lineSpec = rest[++i].Trim('[', ']', '"');
                foreach (var p in lineSpec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (int.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ln)) highlightLines.Add(ln);
                }
            }
            else if (string.Equals(tok, "take", StringComparison.OrdinalIgnoreCase) && i + 1 < rest.Count)
            {
                takeTime = ParseDurationSeconds(rest[++i]);
            }
            else if (string.Equals(tok, "rounded", StringComparison.OrdinalIgnoreCase) && i + 1 < rest.Count)
            {
                rounded = (float)ParseNumberOrPercent(rest[++i], 12.0);
            }
            else if (string.Equals(tok, "rotate", StringComparison.OrdinalIgnoreCase) && i + 1 < rest.Count)
            {
                rotateDeg = (float)ParseNumberOrPercent(rest[++i].Replace("deg", "", StringComparison.OrdinalIgnoreCase), 0.0);
            }
            else if (string.Equals(tok, "at", StringComparison.OrdinalIgnoreCase) && i + 1 < rest.Count)
            {
                if (TryParsePercentPair(rest[i + 1], out var px, out var py))
                {
                    freeX = px;
                    freeY = py;
                    i++;
                }
            }
            else if (string.Equals(tok, "size", StringComparison.OrdinalIgnoreCase) && i + 1 < rest.Count)
            {
                if (TryParsePercentPair(rest[i + 1], out var pw, out var ph))
                {
                    freeW = pw;
                    freeH = ph;
                    i++;
                }
            }
            else if (verb == "shape" && shapeKind is null && tok is "rect" or "circle" or "line")
            {
                shapeKind = tok;
            }
            else if (string.Equals(tok, "fill", StringComparison.OrdinalIgnoreCase) && i + 1 < rest.Count)
            {
                fillColor = rest[++i].Trim('"');
            }
            else if (string.Equals(tok, "stroke", StringComparison.OrdinalIgnoreCase) && i + 1 < rest.Count)
            {
                strokeColor = rest[++i].Trim('"');
            }
            else if (string.IsNullOrEmpty(text) && i == 0 && verb is "text" or "divider" or "chip")
            {
                text = tok;
            }
        }

        if (verb == "divider" && rest.Count > 0)
        {
            text = string.Join(' ', rest);
        }

        return new SlideElement
        {
            Verb = verb,
            Id = id,
            Text = text,
            Items = items,
            Label = label,
            Icon = icon,
            KeysChord = keysChord,
            CodeLanguage = codeLang,
            HighlightLines = highlightLines,
            TakeTimeSeconds = takeTime,
            RoundedRadius = rounded,
            SoftShadow = softShadow,
            FreeXPercent = freeX,
            FreeYPercent = freeY,
            FreeWidthPercent = freeW,
            FreeHeightPercent = freeH,
            RotateDegrees = rotateDeg,
            ShapeKind = shapeKind,
            FillColor = fillColor,
            StrokeColor = strokeColor,
            Children = children,
        };
    }

    static SlideBackgroundSpec ParseBackgroundTokens(List<string> tokens)
    {
        if (tokens.Count == 0) return new SlideBackgroundSpec();
        var kind = tokens[0].Trim('"').ToLowerInvariant();
        var colors = new List<string>();
        string? anim = null;
        var angle = 135.0;
        var count = 28;
        var speed = 1.0;

        for (var i = 1; i < tokens.Count; i++)
        {
            var t = tokens[i].Trim('"');
            if (string.Equals(t, "animate", StringComparison.OrdinalIgnoreCase) && i + 1 < tokens.Count)
            {
                anim = tokens[++i].Trim('"');
            }
            else if (string.Equals(t, "angle", StringComparison.OrdinalIgnoreCase) && i + 1 < tokens.Count)
            {
                angle = ParseNumberOrPercent(tokens[++i].Replace("deg", "", StringComparison.OrdinalIgnoreCase), 135.0);
            }
            else if (string.Equals(t, "count", StringComparison.OrdinalIgnoreCase) && i + 1 < tokens.Count)
            {
                count = (int)ParseNumberOrPercent(tokens[++i], 28);
            }
            else if (string.Equals(t, "speed", StringComparison.OrdinalIgnoreCase) && i + 1 < tokens.Count)
            {
                speed = ParseNumberOrPercent(tokens[++i].TrimEnd('x'), 1.0);
            }
            else if (t is not ("linear" or "radial" or "lines" or "grain" or "blurred"))
            {
                colors.Add(t);
            }
            else if (kind == "footage" && t == "blurred")
            {
                kind = "footage-blurred";
            }
        }

        return new SlideBackgroundSpec(
            Kind: kind,
            Colors: colors.Count > 0 ? colors : null,
            AnimationMode: anim,
            AngleDegrees: angle,
            ParticleCount: count,
            Speed: speed);
    }

    static SlideAnimationRule ParseAnimationRule(string target, List<string> tokens)
    {
        var kind = tokens.Count > 0 ? tokens[0].Trim('"').ToLowerInvariant() : "rise";
        var duration = 0.55;
        var delay = 0.0;
        var staggerMode = "none";
        var staggerStep = 0.08;
        var easing = "cubic-out";

        for (var i = 1; i < tokens.Count; i++)
        {
            var t = tokens[i].Trim('"');
            if (string.Equals(t, "delay", StringComparison.OrdinalIgnoreCase) && i + 1 < tokens.Count)
            {
                delay = ParseDurationSeconds(tokens[++i]);
            }
            else if (string.Equals(t, "stagger", StringComparison.OrdinalIgnoreCase) && i + 1 < tokens.Count)
            {
                var next = tokens[i + 1].Trim('"');
                if (next is "words" or "lines" or "chars" or "items")
                {
                    staggerMode = next;
                    i++;
                    if (i + 1 < tokens.Count && IsDurationToken(tokens[i + 1]))
                    {
                        staggerStep = ParseDurationSeconds(tokens[++i]);
                    }
                }
                else
                {
                    staggerMode = "items";
                    staggerStep = ParseDurationSeconds(tokens[++i]);
                }
            }
            else if (string.Equals(t, "ease", StringComparison.OrdinalIgnoreCase) && i + 1 < tokens.Count)
            {
                easing = tokens[++i].Trim('"');
            }
            else if (IsDurationToken(t))
            {
                duration = ParseDurationSeconds(t);
            }
        }

        return new SlideAnimationRule(target, kind, duration, delay, staggerMode, staggerStep, easing);
    }

    static bool IsDurationToken(string tok) =>
        tok.EndsWith("ms", StringComparison.OrdinalIgnoreCase) ||
        tok.EndsWith('s') ||
        double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    static double ParseDurationSeconds(string tok)
    {
        var s = tok.Trim().Trim('"');
        if (s.EndsWith("ms", StringComparison.OrdinalIgnoreCase) &&
            double.TryParse(s[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out var ms))
        {
            return ms / 1000.0;
        }
        if (s.EndsWith('s') &&
            double.TryParse(s[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var sec))
        {
            return sec;
        }
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var raw) ? raw : 0.4;
    }

    static double ParseNumberOrPercent(string tok, double fallback)
    {
        var s = tok.Trim().Trim('"', '%');
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;
    }

    static bool TryParsePercentPair(string tok, out double a, out double b)
    {
        a = 0;
        b = 0;
        var inner = tok.Trim().Trim('(', ')');
        var parts = inner.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2) return false;
        a = ParseNumberOrPercent(parts[0], 0);
        b = ParseNumberOrPercent(parts[1], 0);
        return true;
    }

    static string? TryString(IReadOnlyDictionary<string, JsonElement> args, string key) =>
        args.TryGetValue(key, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    static bool? TryBool(IReadOnlyDictionary<string, JsonElement> args, string key) =>
        args.TryGetValue(key, out var el) && el.ValueKind is JsonValueKind.True or JsonValueKind.False ? el.GetBoolean() : null;

    static List<string> TryStringArray(IReadOnlyDictionary<string, JsonElement> args, string key)
    {
        if (!args.TryGetValue(key, out var el) || el.ValueKind != JsonValueKind.Array) return [];
        return el.EnumerateArray()
            .Where(x => x.ValueKind == JsonValueKind.String)
            .Select(x => x.GetString() ?? "")
            .ToList();
    }

    static bool TryGetValueArray(this JsonElement obj, string propName, out List<string> values)
    {
        values = [];
        if (!obj.TryGetProperty(propName, out var arr) || arr.ValueKind != JsonValueKind.Array) return false;
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String) values.Add(item.GetString() ?? "");
        }
        return true;
    }
}
