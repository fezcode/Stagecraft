using System.Text;
using System.Text.Json;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Timeline.Serialization;

/// <summary>Streaming reader for <c>events.jsonl</c> (spec 02 §6.3).</summary>
public static class EventLogReader
{
    public static IEnumerable<TakeEvent> ReadLines(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var evt = JsonSerializer.Deserialize<TakeEvent>(line, TimelineJsonContext.EventLineOptions)
                      ?? throw new FormatException("Null event in events.jsonl");
            yield return evt;
        }
    }

    public static IReadOnlyList<TakeEvent> ReadFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(fs, Encoding.UTF8);
        return [.. ReadLines(reader)];
    }
}
