using System.Text;
using System.Text.Json;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Timeline.Serialization;

/// <summary>Thread-safe streaming writer for <c>events.jsonl</c> (spec 02 §6.3).</summary>
public sealed class EventLogWriter : IDisposable
{
    readonly TextWriter writer;
    readonly bool leaveOpen;
    readonly Lock sync = new();

    public EventLogWriter(Stream stream, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        this.leaveOpen = leaveOpen;
        writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, leaveOpen);
    }

    public EventLogWriter(TextWriter writer, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(writer);
        this.writer = writer;
        this.leaveOpen = leaveOpen;
    }

    public static EventLogWriter CreateFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        return new EventLogWriter(fs, leaveOpen: false);
    }

    public void Write(TakeEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        var line = JsonSerializer.Serialize<TakeEvent>(evt, TimelineJsonContext.EventLineOptions);
        lock (sync)
        {
            writer.Write(line);
            writer.Write('\n');
        }
    }

    public void Flush()
    {
        lock (sync)
        {
            writer.Flush();
        }
    }

    public void Dispose()
    {
        lock (sync)
        {
            writer.Flush();
            if (!leaveOpen) writer.Dispose();
        }
    }
}
