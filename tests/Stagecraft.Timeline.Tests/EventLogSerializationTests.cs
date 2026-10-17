using System.Text.Json;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Stagecraft.Timeline.Serialization;
using Xunit;

namespace Stagecraft.Timeline.Tests;

public class EventLogSerializationTests
{
    [Fact]
    public void Reader_accepts_type_anywhere_in_the_object()
    {
        var events = EventLogReader.ReadLines(new StringReader("{\"t\":1.5,\"message\":\"hi\",\"type\":\"log\"}\n")).ToList();

        var log = Assert.IsType<LogEvent>(Assert.Single(events));
        Assert.Equal("hi", log.Message);
        Assert.Equal(1.5, log.T);
    }

    [Fact]
    public void Event_log_round_trips_all_22_event_types_through_jsonl()
    {
        var args = new Dictionary<string, JsonElement>
        {
            ["text"] = JsonSerializer.SerializeToElement("drop on the middle"),
            ["style"] = JsonSerializer.SerializeToElement("lower-third"),
        };
        TakeEvent[] original =
        [
            new TakeBeginEvent { T = 0, Canvas = [1600, 960], Fps = 60 },
            new SceneBeginEvent { T = 0.01, Name = "Merge tabs", Index = 0, Hidden = false },
            new StepBeginEvent { T = 0.02, Step = "s1", Label = "glide", Verb = "move", Src = "10:3" },
            new TargetResolvedEvent
            {
                T = 0.025, Step = "s1", Selector = "tab:\"web\"", Rect = [20, 100, 120, 32], Point = [80, 116],
                Element = new ElementMetadata("web", "tab-web", "TabItem", "SidebarItem", "42.1"),
            },
            new PointerMoveEvent { T = 0.1, Step = "s1", X = 40, Y = 58, Sx = 520, Sy = 271 },
            new PointerMoveEvent { T = 0.2, Step = "s1", X = 80, Y = 116, Sx = 560, Sy = 329 },
            new StepEndEvent { T = 0.2, Step = "s1", Verb = "move", Src = "10:3", Status = "ok" },
            new PointerDownEvent { T = 0.21, Step = "s2", Button = "left", X = 80, Y = 116, Sx = 560, Sy = 329 },
            new PointerUpEvent { T = 0.25, Step = "s2", Button = "left", X = 80, Y = 116, Sx = 560, Sy = 329 },
            new PointerWheelEvent { T = 0.3, Step = "s3", Dx = 0, Dy = -120, X = 80, Y = 116, Sx = 560, Sy = 329 },
            new KeyDownEvent { T = 0.4, Step = "s4", Key = "p", Vk = 0x50, Chord = "ctrl+shift+p", Display = "Ctrl+Shift+P" },
            new KeyUpEvent { T = 0.43, Step = "s4", Key = "p", Vk = 0x50, Chord = "ctrl+shift+p", Display = "Ctrl+Shift+P" },
            new TextTypedEvent { T = 0.5, Step = "s5", Text = "merge", Display = "merge" },
            new WindowMovedEvent { T = 0.6, Rect = [480, 213, 1600, 960] },
            new DirectiveEvent { T = 0.7, Step = "s6", Name = "caption", Args = args, Duration = 2.4, Point = [80, 116] },
            new TrackRectEvent { T = 0.8, Id = "s7", Rect = [20, 100, 120, 32] },
            new WaitEvent { T = 1.0, Step = "s8", Kind = "until", Condition = "ui:\"Ready\" visible", Actual = 0.15 },
            new LogEvent { T = 1.1, Step = "s9", Message = "merged ok" },
            new WarningEvent { T = 1.2, Step = "s10", Code = "STG0301", Message = "late by 0.1s" },
            new ErrorEvent { T = 1.3, Step = "s11", Code = "STG2101", Message = "missing target" },
            new CaptureDropEvent { T = 1.4, Count = 2 },
            new SceneEndEvent { T = 1.5, Name = "Merge tabs", Index = 0 },
            new TakeEndEvent { T = 1.5, Status = TakeStatus.Complete },
        ];

        using var ms = new MemoryStream();
        using (var writer = new EventLogWriter(ms, leaveOpen: true))
        {
            foreach (var e in original) writer.Write(e);
        }

        ms.Position = 0;
        var text = new StreamReader(ms, leaveOpen: true).ReadToEnd();
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(original.Length, lines.Length);
        Assert.Contains("\"type\":\"pointer.move\"", lines[4]);

        ms.Position = 0;
        var roundTripped = EventLogReader.ReadLines(new StreamReader(ms)).ToList();
        Assert.Equal(original.Length, roundTripped.Count);
        for (var i = 0; i < original.Length; i++)
        {
            Assert.Equal(original[i].GetType(), roundTripped[i].GetType());
            Assert.Equal(original[i].T, roundTripped[i].T, 6);
            Assert.Equal(original[i].EventType, roundTripped[i].EventType);
        }

        var dir = Assert.IsType<DirectiveEvent>(roundTripped[14]);
        Assert.Equal("drop on the middle", dir.Args["text"].GetString());
        Assert.Equal(2.4, dir.Duration);
    }

    [Fact]
    public void Manifest_and_resolved_round_trip_and_reject_unknown_schema()
    {
        var manifest = new TakeManifest
        {
            StagecraftVersion = "0.1.0",
            CreatedUtc = "2026-10-16T14:32:05Z",
            Status = TakeStatus.Complete,
            Script = new ScriptRef("demo.stage", "deadbeef", "script.stage"),
            Clock = new ClockInfo("qpc", 10_000_000, 999),
            Video = new VideoInfo("raw.mkv", 1600, 960, 60, 2066, "h264_nvenc", "yuv444p", false),
            Capture = new CaptureInfo("window", "0x1F0A2C", "clockt", "clockt.exe", [4320, 500, 1600, 960],
                new MonitorInfo(2, @"\\.\DISPLAY2", [3840, 287, 2560, 1440], 96)),
            Targets = [new TargetMetadata("clockt", @"D:\Apps\clockt\clockt.exe", "0.5.27.0", 4242)],
            Duration = 34.43,
            Seed = 42,
        };

        var json = TakeIo.SerializeManifest(manifest);
        Assert.Contains("\"format\": \"stagecraft.take/1\"", json);
        Assert.Contains("\"status\": \"complete\"", json);

        var parsed = TakeIo.DeserializeManifest(json);
        Assert.Equal(manifest.Duration, parsed.Duration);
        Assert.Equal(TakeStatus.Complete, parsed.Status);
        Assert.Equal("clockt.exe", parsed.Capture!.Process);

        var badJson = json.Replace("stagecraft.take/1", "stagecraft.take/99");
        Assert.Throws<FormatException>(() => TakeIo.DeserializeManifest(badJson));
    }
}
