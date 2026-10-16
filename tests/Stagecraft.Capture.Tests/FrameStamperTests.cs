using Stagecraft.Capture;
using Stagecraft.Timeline;
using Xunit;

public class FrameStamperTests
{
    static RawBgraFrame MakeFrame(long qpc, int width, int height, byte markerByte)
    {
        var pixels = new byte[width * height * 4];
        pixels[0] = markerByte;
        pixels[1] = markerByte;
        pixels[2] = markerByte;
        pixels[3] = 255;
        return new RawBgraFrame(qpc, width, height, pixels);
    }

    [Fact]
    public void Duplicates_latest_frame_across_static_ticks_at_60fps()
    {
        const long freq = 10_000_000; // 100 ns ticks
        const long t0 = 1_000_000_000;
        var stamper = new FrameStamper(t0, freq, fps: 60.0);

        // Submit initial frame at t = 0
        var f0 = MakeFrame(t0, 4, 4, markerByte: 10);
        Assert.True(stamper.TrySubmitFrame(f0, out var dropped0));
        Assert.Equal(0, dropped0);

        // Advance to t = 0.05s (3 ticks: k=0 at 0.0s, k=1 at 0.01667s, k=2 at 0.03333s, k=3 at 0.05s)
        var emitted = stamper.EmitFramesUpTo(t0 + (long)(0.05 * freq));
        Assert.Equal(4, emitted.Count);
        Assert.All(emitted, e => Assert.Equal(10, e.Frame.Pixels[0]));
        Assert.Equal(0, emitted[0].FrameNumber);
        Assert.Equal(3, emitted[3].FrameNumber);
    }

    [Fact]
    public void Picks_latest_frame_with_timestamp_at_or_before_each_tick()
    {
        const long freq = 1_000; // 1 ms ticks for easy math
        const long t0 = 10_000;
        var stamper = new FrameStamper(t0, freq, fps: 10.0); // ticks every 100 ms (0, 100, 200, 300)

        stamper.TrySubmitFrame(MakeFrame(t0 + 0, 2, 2, 1), out _);
        stamper.TrySubmitFrame(MakeFrame(t0 + 40, 2, 2, 2), out _);   // superseded before tick 100
        stamper.TrySubmitFrame(MakeFrame(t0 + 90, 2, 2, 3), out _);   // latest for tick 100 & 200
        stamper.TrySubmitFrame(MakeFrame(t0 + 250, 2, 2, 4), out _);  // latest for tick 300

        var emitted = stamper.EmitFramesUpTo(t0 + 300);
        Assert.Equal(4, emitted.Count);
        Assert.Equal(1, emitted[0].Frame.Pixels[0]); // tick 0 ms -> frame @ 0
        Assert.Equal(3, emitted[1].Frame.Pixels[0]); // tick 100 ms -> frame @ 90
        Assert.Equal(3, emitted[2].Frame.Pixels[0]); // tick 200 ms -> frame @ 90 (duplicated)
        Assert.Equal(4, emitted[3].Frame.Pixels[0]); // tick 300 ms -> frame @ 250
    }

    [Fact]
    public void Reports_drop_when_pending_queue_exceeds_max_depth()
    {
        var stamper = new FrameStamper(t0Qpc: 0, qpcFrequency: 1000, fps: 60.0, maxQueueDepth: 3);
        Assert.True(stamper.TrySubmitFrame(MakeFrame(0, 2, 2, 1), out _));
        Assert.True(stamper.TrySubmitFrame(MakeFrame(10, 2, 2, 2), out _));
        Assert.True(stamper.TrySubmitFrame(MakeFrame(20, 2, 2, 3), out _));

        // 4th frame without draining overflows maxQueueDepth=3
        Assert.False(stamper.TrySubmitFrame(MakeFrame(30, 2, 2, 4), out var dropped));
        Assert.Equal(1, dropped);
        Assert.Equal(1, stamper.DroppedFrames);
    }

    [Fact]
    public void LetterboxTo_preserves_dimensions_and_centers_resized_frame()
    {
        var src = MakeFrame(100, 2, 2, markerByte: 99);
        var same = src.LetterboxTo(2, 2);
        Assert.Same(src, same);

        var boxed = src.LetterboxTo(4, 4);
        Assert.Equal(4, boxed.Width);
        Assert.Equal(4, boxed.Height);
        Assert.Equal(4 * 4 * 4, boxed.Pixels.Length);
    }

    [Fact]
    public void Crop_extracts_requested_subrectangle()
    {
        var pixels = new byte[4 * 4 * 4];
        // Put a distinctive pixel at (2, 1)
        var offset = (1 * 4 + 2) * 4;
        pixels[offset] = 42;
        pixels[offset + 1] = 43;
        pixels[offset + 2] = 44;
        pixels[offset + 3] = 255;

        var src = new RawBgraFrame(123, 4, 4, pixels);
        var cropped = src.Crop(new PixelRect(2, 1, 2, 2));
        Assert.Equal(2, cropped.Width);
        Assert.Equal(2, cropped.Height);
        Assert.Equal(42, cropped.Pixels[0]);
        Assert.Equal(43, cropped.Pixels[1]);
        Assert.Equal(44, cropped.Pixels[2]);
    }

    [Fact]
    public void FrameIndexFile_round_trips_binary_entries()
    {
        var entries = new[]
        {
            new FrameIndexEntry(0, 1000L, 0.0),
            new FrameIndexEntry(1, 1016L, 1.0 / 60.0),
            new FrameIndexEntry(2, 1016L, 2.0 / 60.0),
        };

        using var ms = new MemoryStream();
        FrameIndexFile.Write(ms, entries);
        ms.Position = 0;

        var read = FrameIndexFile.Read(ms);
        Assert.Equal(3, read.Count);
        Assert.Equal(entries[0], read[0]);
        Assert.Equal(entries[1], read[1]);
        Assert.Equal(entries[2], read[2]);
    }
}
