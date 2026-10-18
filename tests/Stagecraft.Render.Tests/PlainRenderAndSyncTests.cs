using Stagecraft.Render;
using Stagecraft.Render.Plain;
using Stagecraft.Render.VideoIo;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Xunit;

public class PlainRenderAndSyncTests
{
    [Fact]
    public async Task PlainTakeRenderer_draws_cursor_arrow_and_click_dot_on_pointer_down()
    {
        var raw = RawCanvasFrame.CreateSolid(64, 64, 20, 20, 20);
        var source = new InMemoryVideoFrameSource(64, 64, 10.0, [raw, raw, raw]);
        var sink = new InMemoryRenderVideoSink();

        var manifest = new TakeManifest
        {
            StagecraftVersion = "0.1.0",
            CreatedUtc = "2026-10-17T00:00:00Z",
            Status = TakeStatus.Complete,
            Script = new ScriptRef("demo.stage", "abc"),
            Clock = new ClockInfo("qpc", 10_000_000, 1000),
            Duration = 0.3,
            Video = new VideoInfo("raw.mkv", 64, 64, 10.0, 3, "libx264", "yuv444p"),
        };

        TakeEvent[] events =
        [
            new PointerMoveEvent { T = 0.0, X = 10, Y = 10, Sx = 10, Sy = 10 },
            new PointerMoveEvent { T = 0.1, X = 30, Y = 30, Sx = 30, Sy = 30 },
            new PointerDownEvent { T = 0.1, Button = "left", X = 30, Y = 30 },
            new PointerUpEvent { T = 0.12, Button = "left", X = 30, Y = 30 },
            new PointerMoveEvent { T = 0.2, X = 50, Y = 50, Sx = 50, Sy = 50 },
        ];

        var count = await PlainTakeRenderer.RenderTakeAsync(manifest, events, source, sink, "");
        Assert.Equal(3, count);
        Assert.Equal(3, sink.FramesWritten);

        // Frame 1 (t = 0.1s) has a click at (30, 30) -> red click dot and white arrow drawn near (30, 30)
        var frame1 = sink.Frames[1];
        var (b, g, r, _) = frame1.GetPixel(25, 30); // inside 10px radius around (30, 30)
        Assert.True(r > 150 && r > b, $"Expected red click indicator pixel at (25,30), got R={r}, G={g}, B={b}");
    }

    [Fact]
    public void SyncProbeAnalyzer_finds_the_patch_flip_and_its_signed_delay()
    {
        var dark = RawCanvasFrame.CreateSolid(32, 32, 20, 20, 20);
        var flipped = RawCanvasFrame.CreateSolid(32, 32, 40, 220, 60); // patch turns bright green at frame 6 (t = 0.100s @ 60fps)

        var frames = new List<RawCanvasFrame>();
        for (var i = 0; i < 12; i++)
        {
            frames.Add(i >= 6 ? flipped : dark);
        }

        using var source = new InMemoryVideoFrameSource(32, 32, 60.0, frames);
        TakeEvent[] events =
        [
            new PointerDownEvent { T = 0.095, Button = "left", X = 16, Y = 16 },
            new PointerUpEvent { T = 0.120, Button = "left", X = 16, Y = 16 },
        ];

        var probe = SyncProbeAnalyzer.VerifyClickPatchFlip(source, events, new PixelRect(8, 8, 16, 16));
        Assert.True(probe.Passed);
        Assert.Equal(6, probe.FirstChangedFrameIndex);
        Assert.InRange(probe.DeltaSeconds, 0, 0.034);
    }

    static SyncProbeResult ProbeWithFlipAt(int flipFrame, double pressSeconds)
    {
        var dark = RawCanvasFrame.CreateSolid(32, 32, 20, 20, 20);
        var lit = RawCanvasFrame.CreateSolid(32, 32, 40, 220, 60);
        var frames = Enumerable.Range(0, 30).Select(i => i >= flipFrame ? lit : dark).ToList();
        using var source = new InMemoryVideoFrameSource(32, 32, 60.0, frames);
        TakeEvent[] events = [new PointerDownEvent { T = pressSeconds, Button = "left", X = 16, Y = 16 }];
        return SyncProbeAnalyzer.VerifyClickPatchFlip(source, events, new PixelRect(8, 8, 16, 16));
    }

    [Fact]
    public void SyncProbe_accepts_the_render_and_compose_latency_of_a_real_app()
    {
        // Measured on TargetApp: the app handles the press ~13 ms after it, and its repaint reaches the video ~43 ms
        // later (render tick, composition, frame-rate rounding): about 56 ms in all at 60 fps.
        var probe = ProbeWithFlipAt(flipFrame: 10, pressSeconds: 10 / 60.0 - 0.056);
        Assert.True(probe.Passed, $"delta {probe.DeltaSeconds * 1000:0.0} ms, allowed {probe.MaxAllowedDeltaSeconds * 1000:0.0} ms");
    }

    [Fact]
    public void SyncProbe_fails_when_the_video_shows_the_reaction_before_the_press()
    {
        // A reaction cannot precede its cause: the video clock would be running early against the event clock.
        var probe = ProbeWithFlipAt(flipFrame: 10, pressSeconds: 10 / 60.0 + 0.020);
        Assert.False(probe.Passed);
        Assert.True(probe.DeltaSeconds < 0);
    }

    [Fact]
    public void SyncProbe_fails_when_the_video_lags_the_events_by_several_frames()
    {
        var probe = ProbeWithFlipAt(flipFrame: 20, pressSeconds: 20 / 60.0 - 0.120);
        Assert.False(probe.Passed);
    }

    [Fact]
    public void FfmpegRenderVideoSink_builds_expected_arguments_for_mp4_webm_and_gif()
    {
        var mp4Args = FfmpegRenderVideoSink.BuildEncoderArgs(1600, 960, 60, "mp4", draft: false, "out.mp4");
        Assert.Contains("libx264", mp4Args);
        Assert.Contains("+faststart", mp4Args);

        var webmArgs = FfmpegRenderVideoSink.BuildEncoderArgs(1600, 960, 60, "webm", draft: false, "out.webm");
        Assert.Contains("libvpx-vp9", webmArgs);

        var gifArgs = FfmpegRenderVideoSink.BuildEncoderArgs(960, 540, 15, "gif", draft: false, "out.gif");
        Assert.Contains(gifArgs, a => a.Contains("palettegen", StringComparison.Ordinal));
    }
}
