using System.Globalization;
using System.Text.Json;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Render.Directives;

/// <summary>A JSON transition value as DirectiveLogger writes it: <c>{ name, seconds, color }</c>.</summary>
public sealed record TransitionValue(string Name, double? Seconds, string? Color);

/// <summary>Typed reads of a directive's <c>args</c>, in the exact shapes DirectiveLogger serialises.</summary>
public readonly struct ArgReader(DirectiveEvent directive)
{
    readonly IReadOnlyDictionary<string, JsonElement> args = directive.Args;

    public bool Has(string key) => args.ContainsKey(key);

    public string? String(string key) =>
        args.TryGetValue(key, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    public double? Number(string key) =>
        args.TryGetValue(key, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out var v) ? v : null;

    public bool? Bool(string key) =>
        args.TryGetValue(key, out var el) && el.ValueKind is JsonValueKind.True or JsonValueKind.False ? el.GetBoolean() : null;

    /// <summary>A flag option (<c>hold</c>, <c>over</c>, <c>sensitive</c>, <c>fade</c>) is written as <c>true</c> when present.</summary>
    public bool Flag(string key) => Bool(key) ?? false;

    /// <summary>A resolved target, written as the capture-space point <c>[x, y]</c>.</summary>
    public FractionalPoint? Point(string key)
    {
        if (!args.TryGetValue(key, out var el) || el.ValueKind != JsonValueKind.Array || el.GetArrayLength() < 2) return null;
        var x = el[0];
        var y = el[1];
        return x.ValueKind == JsonValueKind.Number && y.ValueKind == JsonValueKind.Number
            ? new FractionalPoint(x.GetDouble(), y.GetDouble())
            : null;
    }

    /// <summary>A dimension written as <c>{ value, unit }</c> (px or dp), or a plain number of px.</summary>
    public double? Dimension(string key)
    {
        if (!args.TryGetValue(key, out var el)) return null;
        if (el.ValueKind == JsonValueKind.Number) return el.GetDouble();
        if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Number)
        {
            return v.GetDouble();
        }
        return null;
    }

    public TransitionValue? Transition(string key)
    {
        if (!args.TryGetValue(key, out var el)) return null;
        if (el.ValueKind == JsonValueKind.String && el.GetString() is { Length: > 0 } s) return new TransitionValue(s, null, null);
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty("name", out var n) || n.ValueKind != JsonValueKind.String) return null;
        double? seconds = el.TryGetProperty("seconds", out var sec) && sec.ValueKind == JsonValueKind.Number ? sec.GetDouble() : null;
        string? color = el.TryGetProperty("color", out var col) && col.ValueKind == JsonValueKind.String ? col.GetString() : null;
        return new TransitionValue(n.GetString()!, seconds, color);
    }

    /// <summary>Unbound trailing words (<c>effect vignette 0.4 scene</c> → <c>["0.4", "scene"]</c>).</summary>
    public IReadOnlyList<string> Rest()
    {
        if (!args.TryGetValue(LoggerKeys.Rest, out var el) || el.ValueKind != JsonValueKind.Array) return [];
        return [.. el.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() ?? "" : e.GetRawText())];
    }

    /// <summary>A value that is either a boolean or one of a few words (<c>tilt on|off|full</c>, <c>hide-when-idle 2s|off</c>).</summary>
    public string? BoolOrWord(string key)
    {
        if (!args.TryGetValue(key, out var el)) return null;
        return el.ValueKind switch
        {
            JsonValueKind.True => "on",
            JsonValueKind.False => "off",
            JsonValueKind.String => el.GetString(),
            JsonValueKind.Number => el.GetDouble().ToString(CultureInfo.InvariantCulture),
            _ => null,
        };
    }
}
