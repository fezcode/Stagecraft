using System.Text;

namespace Stagecraft.Capture;

/// <summary>Binary reader and writer for <c>frames.bin</c> (<c>--frame-index</c>, spec 02 §4).</summary>
public static class FrameIndexFile
{
    static readonly byte[] Magic = Encoding.ASCII.GetBytes("STGFRM01");

    public static void Write(Stream stream, IReadOnlyList<FrameIndexEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(entries);

        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(Magic);
        writer.Write(entries.Count);
        foreach (var entry in entries)
        {
            writer.Write(entry.FrameNumber);
            writer.Write(entry.SourceQpc);
            writer.Write(entry.TargetTimeSeconds);
        }
        writer.Flush();
    }

    public static IReadOnlyList<FrameIndexEntry> Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        var header = reader.ReadBytes(Magic.Length);
        if (!header.SequenceEqual(Magic))
        {
            throw new InvalidDataException("Invalid frames.bin header magic.");
        }

        var count = reader.ReadInt32();
        var list = new List<FrameIndexEntry>(count);
        for (var i = 0; i < count; i++)
        {
            var frameNo = reader.ReadInt32();
            var sourceQpc = reader.ReadInt64();
            var targetTime = reader.ReadDouble();
            list.Add(new FrameIndexEntry(frameNo, sourceQpc, targetTime));
        }

        return list;
    }
}
