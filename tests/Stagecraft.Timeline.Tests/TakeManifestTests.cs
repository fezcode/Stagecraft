using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Xunit;

namespace Stagecraft.Timeline.Tests;

public class TakeManifestTests
{
    [Fact]
    public void Folder_naming_slugifies_script_and_optional_label()
    {
        var dt = new DateTime(2026, 10, 16, 14, 32, 5, DateTimeKind.Utc);
        Assert.Equal(
            "2026-10-16_14-32-05_clockt-merge-and-drag",
            TakeFolderNaming.FormatFolderName(dt, @"D:\demos\clockt — Merge and Drag!.stage"));
        Assert.Equal(
            "2026-10-16_14-32-05_demo_take-2",
            TakeFolderNaming.FormatFolderName(dt, "demo.stage", "Take #2"));
    }

    [Fact]
    public void Manifest_defaults_to_schema_version_stagecraft_take_1()
    {
        var manifest = new TakeManifest
        {
            StagecraftVersion = "0.1.0",
            CreatedUtc = "2026-10-16T14:32:05Z",
            Status = TakeStatus.Recording,
            Script = new ScriptRef("demo.stage", "abc123", "script.stage"),
            Clock = new ClockInfo("qpc", 10_000_000, 123456789012),
        };
        Assert.Equal("stagecraft.take/1", manifest.Format);
        Assert.Equal(TakeStatus.Recording, manifest.Status);
    }

    [Fact]
    public void All_twenty_two_event_types_expose_their_spec_discriminator()
    {
        TakeEvent[] events =
        [
            new TakeBeginEvent { T = 0, Canvas = [1920, 1080], Fps = 60 },
            new SceneBeginEvent { T = 0, Name = "Intro", Index = 0 },
            new SceneEndEvent { T = 1, Name = "Intro", Index = 0 },
            new StepBeginEvent { T = 0.1, Step = "s1", Verb = "move", Src = "3:3" },
            new StepEndEvent { T = 0.5, Step = "s1", Verb = "move", Src = "3:3", Status = "ok" },
            new PointerMoveEvent { T = 0.2, X = 10, Y = 20, Sx = 110, Sy = 220 },
            new PointerDownEvent { T = 0.5, Button = "left", X = 10, Y = 20, Sx = 110, Sy = 220 },
            new PointerUpEvent { T = 0.6, Button = "left", X = 10, Y = 20, Sx = 110, Sy = 220 },
            new PointerWheelEvent { T = 0.7, Dx = 0, Dy = -120, X = 10, Y = 20, Sx = 110, Sy = 220 },
            new KeyDownEvent { T = 0.8, Key = "p", Vk = 0x50, Chord = "ctrl+shift+p", Display = "Ctrl+Shift+P" },
            new KeyUpEvent { T = 0.9, Key = "p", Vk = 0x50, Chord = "ctrl+shift+p", Display = "Ctrl+Shift+P" },
            new TextTypedEvent { T = 1.0, Text = "merge", Display = "merge" },
            new TargetResolvedEvent { T = 1.1, Step = "s2", Selector = "tab:\"web\"", Point = [50, 60], Rect = [10, 20, 80, 80] },
            new WindowMovedEvent { T = 1.2, Rect = [100, 100, 1600, 960] },
            new DirectiveEvent { T = 1.3, Name = "caption", Duration = 2.5 },
            new TrackRectEvent { T = 1.4, Id = "s3", Rect = [10, 20, 80, 80] },
            new WaitEvent { T = 1.5, Kind = "duration", Actual = 0.5 },
            new LogEvent { T = 1.6, Message = "hello" },
            new WarningEvent { T = 1.7, Code = "STG0301", Message = "late pin" },
            new ErrorEvent { T = 1.8, Code = "STG2101", Message = "not found" },
            new CaptureDropEvent { T = 1.9, Count = 1 },
            new TakeEndEvent { T = 2.0, Status = TakeStatus.Complete },
        ];
        Assert.Equal(22, events.Select(e => e.EventType).Distinct().Count());
    }
}
