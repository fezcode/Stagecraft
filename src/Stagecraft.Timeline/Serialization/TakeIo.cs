using System.Text;
using System.Text.Json;

namespace Stagecraft.Timeline.Serialization;

/// <summary>Reads and writes <c>take.json</c> and <c>resolved.json</c> (spec 02 §6.2, §6.4).</summary>
public static class TakeIo
{
    static readonly UTF8Encoding Utf8NoBom = new(false);

    public static string SerializeManifest(TakeManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return JsonSerializer.Serialize(manifest, TimelineJsonContext.PrettyOptions);
    }

    public static TakeManifest DeserializeManifest(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        var manifest = JsonSerializer.Deserialize<TakeManifest>(json, TimelineJsonContext.PrettyOptions)
                       ?? throw new FormatException("Empty take.json manifest.");
        if (!string.Equals(manifest.Format, TakeManifest.CurrentFormat, StringComparison.Ordinal))
        {
            throw new FormatException($"Unsupported take format '{manifest.Format}'; expected '{TakeManifest.CurrentFormat}'.");
        }
        return manifest;
    }

    public static void WriteManifest(string path, TakeManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(path);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, SerializeManifest(manifest) + "\n", Utf8NoBom);
    }

    public static TakeManifest ReadManifest(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return DeserializeManifest(File.ReadAllText(path, Encoding.UTF8));
    }

    public static string SerializeResolved(IEnumerable<ResolvedTargetRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        return JsonSerializer.Serialize(records, TimelineJsonContext.PrettyOptions);
    }

    public static IReadOnlyList<ResolvedTargetRecord> DeserializeResolved(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return JsonSerializer.Deserialize<List<ResolvedTargetRecord>>(json, TimelineJsonContext.PrettyOptions) ?? [];
    }

    public static void WriteResolved(string path, IEnumerable<ResolvedTargetRecord> records)
    {
        ArgumentNullException.ThrowIfNull(path);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, SerializeResolved(records) + "\n", Utf8NoBom);
    }

    public static IReadOnlyList<ResolvedTargetRecord> ReadResolved(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return DeserializeResolved(File.ReadAllText(path, Encoding.UTF8));
    }
}
