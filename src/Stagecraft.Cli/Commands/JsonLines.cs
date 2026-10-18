using System.Text;
using System.Text.Json;
using Stagecraft.Render.Compositor;

namespace Stagecraft.Cli.Commands;

/// <summary>The <c>render --progress json</c> protocol: one JSON object per line on stdout.</summary>
sealed class JsonLines(TextWriter stdout, bool enabled)
{
    readonly Lock sync = new();

    void Write(Action<Utf8JsonWriter> body)
    {
        if (!enabled) return;
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            body(w);
            w.WriteEndObject();
        }
        var line = Encoding.UTF8.GetString(buffer.ToArray());
        lock (sync)
        {
            stdout.WriteLine(line);
            stdout.Flush();
        }
    }

    public void Start(int frames, double fps, string output, string format) => Write(w =>
    {
        w.WriteString("type", "start");
        w.WriteNumber("frames", frames);
        w.WriteNumber("fps", Math.Round(fps, 3));
        w.WriteString("output", output);
        w.WriteString("format", format);
    });

    public void Progress(RenderProgress p) => Write(w =>
    {
        w.WriteString("type", "progress");
        w.WriteNumber("frame", p.Frame);
        w.WriteNumber("frames", p.Frames);
        w.WriteNumber("fraction", Math.Round(p.Frames > 0 ? (double)p.Frame / p.Frames : 0, 4));
        w.WriteNumber("fps", Math.Round(p.FramesPerSecond, 1));
    });

    public void Done(string output, double seconds, IReadOnlyList<string> warnings) => Write(w =>
    {
        w.WriteString("type", "done");
        w.WriteNumber("exitCode", 0);
        w.WriteString("output", output);
        w.WriteNumber("seconds", Math.Round(seconds, 3));
        w.WriteStartArray("warnings");
        foreach (var warning in warnings) w.WriteStringValue(warning);
        w.WriteEndArray();
    });

    public void Error(int exitCode, string code, string message) => Write(w =>
    {
        w.WriteString("type", "error");
        w.WriteNumber("exitCode", exitCode);
        w.WriteString("code", code);
        w.WriteString("message", message);
    });
}
