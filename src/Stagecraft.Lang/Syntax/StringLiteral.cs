using System.Text;
using Stagecraft.Lang.Text;

namespace Stagecraft.Lang.Syntax;

public enum StringStyle { Normal, Raw, Triple }

public abstract record StringPart;

public sealed record TextPart(string Text) : StringPart;

/// <summary><c>{name}</c> inside a string: a <c>let</c>, a define parameter or a runtime value (<c>{take}</c>).</summary>
public sealed record InterpolationPart(string Name, SourceSpan Span) : StringPart;

/// <summary>A string value with its interpolations still unresolved. Compares by content.</summary>
public sealed record StringLiteral(IReadOnlyList<StringPart> Parts, StringStyle Style)
{
    public bool IsConstant => Parts.All(p => p is TextPart);

    /// <summary>The text parts only; meaningful when <see cref="IsConstant"/>.</summary>
    public string ConstantText => string.Concat(Parts.OfType<TextPart>().Select(p => p.Text));

    public IEnumerable<InterpolationPart> Interpolations => Parts.OfType<InterpolationPart>();

    /// <summary>The text with interpolations shown as <c>{name}</c>.</summary>
    public string Display => Render(_ => null);

    public static StringLiteral Constant(string text) => new([new TextPart(text)], StringStyle.Normal);

    /// <summary>Resolves interpolations; names the resolver does not know stay as <c>{name}</c>.</summary>
    public string Render(Func<string, string?> resolve)
    {
        ArgumentNullException.ThrowIfNull(resolve);
        var sb = new StringBuilder();
        foreach (var part in Parts)
        {
            sb.Append(part switch
            {
                TextPart t => t.Text,
                InterpolationPart i => resolve(i.Name) ?? "{" + i.Name + "}",
                _ => "",
            });
        }
        return sb.ToString();
    }

    /// <summary>The literal written as a normal <c>"…"</c> string (escapes and <c>{{ }}</c> where needed).</summary>
    public string ToSource()
    {
        var sb = new StringBuilder("\"");
        foreach (var part in Parts)
        {
            if (part is InterpolationPart i)
            {
                sb.Append('{').Append(i.Name).Append('}');
                continue;
            }
            foreach (var c in ((TextPart)part).Text)
            {
                sb.Append(c switch
                {
                    '\\' => @"\\",
                    '"' => "\\\"",
                    '\n' => @"\n",
                    '\t' => @"\t",
                    '{' => "{{",
                    '}' => "}}",
                    _ => c.ToString(),
                });
            }
        }
        return sb.Append('"').ToString();
    }

    /// <summary>Replaces interpolations the lookup knows with the parts of the returned literal.</summary>
    public StringLiteral Substitute(Func<string, StringLiteral?> lookup)
    {
        ArgumentNullException.ThrowIfNull(lookup);
        var parts = new List<StringPart>();
        foreach (var part in Parts)
        {
            if (part is InterpolationPart i && lookup(i.Name) is { } value) parts.AddRange(value.Parts);
            else parts.Add(part);
        }
        return this with { Parts = Merge(parts) };
    }

    internal static IReadOnlyList<StringPart> Merge(IEnumerable<StringPart> parts)
    {
        var merged = new List<StringPart>();
        foreach (var part in parts)
        {
            if (part is TextPart t && merged.Count > 0 && merged[^1] is TextPart last) merged[^1] = new TextPart(last.Text + t.Text);
            else if (part is not TextPart { Text.Length: 0 }) merged.Add(part);
        }
        if (merged.Count == 0) merged.Add(new TextPart(""));
        return merged;
    }

    public bool Equals(StringLiteral? other) =>
        other is not null && Style == other.Style && Parts.SequenceEqual(other.Parts, PartComparer.Instance);

    public override int GetHashCode() => HashCode.Combine(Style, Display);

    sealed class PartComparer : IEqualityComparer<StringPart>
    {
        public static readonly PartComparer Instance = new();

        // Interpolation spans are positions, not content: two "{take}" parts are equal wherever they are.
        public bool Equals(StringPart? x, StringPart? y) => (x, y) switch
        {
            (TextPart a, TextPart b) => a.Text == b.Text,
            (InterpolationPart a, InterpolationPart b) => a.Name == b.Name,
            _ => false,
        };

        public int GetHashCode(StringPart obj) => obj switch
        {
            TextPart t => t.Text.GetHashCode(StringComparison.Ordinal),
            InterpolationPart i => i.Name.GetHashCode(StringComparison.Ordinal),
            _ => 0,
        };
    }
}
