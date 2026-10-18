using System.Runtime.InteropServices;
using SkiaSharp;
using Stagecraft.Render.Timing;
using Stagecraft.Render.VideoIo;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Stagecraft.Timeline.Serialization;

namespace Stagecraft.Render.Tests.Support;

/// <summary>Paints <see cref="FakeApp"/> frames on demand: a deterministic "recording" without a decoder.</summary>
public sealed class ProceduralFrameSource(FakeApp app, double fps, int frames) : IVideoFrameSource
{
    public int Width => app.Width;
    public int Height => app.Height;
    public double Fps { get; } = fps;
    public int FrameCount { get; } = frames;

    public RawCanvasFrame GetFrameAtIndex(int frameIndex)
    {
        var frame = new RawCanvasFrame(Width, Height, new byte[Width * Height * 4]);
        Paint(frame, Math.Clamp(frameIndex, 0, FrameCount - 1));
        return frame;
    }

    public void Paint(RawCanvasFrame frame, int index)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var handle = GCHandle.Alloc(frame.BgraPixels, GCHandleType.Pinned);
        try
        {
            var info = new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info, handle.AddrOfPinnedObject(), info.RowBytes)!;
            app.Paint(surface.Canvas, index / Fps);
            surface.Flush();
        }
        finally
        {
            handle.Free();
        }
    }

    public void Dispose()
    {
    }
}

/// <summary>A complete take — real runner events for a script, plus the fake app's frames — in memory or on disk.</summary>
public sealed class SyntheticTake
{
    public const string Showcase = """
        title "Orbit — search, save, stay private"
        target "app" { attach }
        cursor arrow-modern
        scene "Search" {
          move to field:"Search"
          click field:"Search"
          type "merge tabs" 70ms/char
          wait 500ms
          keys ctrl+k
          caption "Find anything with Ctrl+K" 2.4s
          wait 600ms
        }
        scene "Save" {
          move to button:"Save"
          together {
            zoom to button:"Save" 1.8x 0.8s
            sequence {
              wait 900ms
              click button:"Save"
            }
          }
          highlight button:"Save" 1.2s style ring
          wait 1.2s
          zoom out 0.6s
        }
        scene "Private" {
          redact pane:"secrets" style pixelate scene
          callout "Your token never shows" pointing pane:"secrets" 2s
          wait 2.2s
          drag from tab:"web" to tab:"tests" 0.9s pause-after 300ms
          wait 1s
        }
        """;

    public required IReadOnlyList<TakeEvent> Events { get; init; }
    public required TakeManifest Manifest { get; init; }
    public required ProceduralFrameSource Source { get; init; }
    public required string Script { get; init; }

    public ScriptInfo Info => ScriptInfo.FromText(Script);

    public static SyntheticTake Create(string script = Showcase, int width = 960, int height = 600, double fps = 30)
    {
        var bounds = new PixelRect(RealTake.CaptureBounds.X, RealTake.CaptureBounds.Y, width, height);
        var events = RealTake.Run(script, (r, clock) => FakeApp.Register(r, clock, width), bounds);
        var duration = events.Max(e => e.T) + 0.4;
        var frames = (int)Math.Ceiling(duration * fps);
        var manifest = new TakeManifest
        {
            StagecraftVersion = "0.1.0",
            CreatedUtc = "2026-10-18T10:00:00Z",
            Status = TakeStatus.Complete,
            Script = new ScriptRef("demo.stage", "", "script.stage"),
            Clock = new ClockInfo("qpc", 10_000_000, 0),
            Video = new VideoInfo("raw.mkv", width, height, fps, frames, "libx264", "yuv444p"),
            Duration = duration,
        };
        return new SyntheticTake { Events = events, Manifest = manifest, Source = new ProceduralFrameSource(new FakeApp(events, width, height), fps, frames), Script = script };
    }

    /// <summary>Writes a take folder (take.json, events.jsonl, script.stage, raw.mkv) that <c>stagecraft render</c> accepts.</summary>
    public void WriteTo(string folder)
    {
        Directory.CreateDirectory(folder);
        TakeIo.WriteManifest(Path.Combine(folder, "take.json"), Manifest);
        using (var w = EventLogWriter.CreateFile(Path.Combine(folder, "events.jsonl")))
        {
            foreach (var e in Events) w.Write(e);
        }
        File.WriteAllText(Path.Combine(folder, "script.stage"), Script);
        var frame = new RawCanvasFrame(Source.Width, Source.Height, new byte[Source.Width * Source.Height * 4]);
        TestFfmpeg.WriteRawTake(Path.Combine(folder, "raw.mkv"), Source.Width, Source.Height, Source.Fps, Source.FrameCount, (i, px) =>
        {
            Source.Paint(frame, i);
            Buffer.BlockCopy(frame.BgraPixels, 0, px, 0, px.Length);
        });
    }
}
