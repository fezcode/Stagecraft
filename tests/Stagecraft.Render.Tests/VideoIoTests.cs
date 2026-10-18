using Stagecraft.Render.Tests.Support;
using Stagecraft.Render.VideoIo;
using Xunit;

namespace Stagecraft.Render.Tests;

/// <summary>Decoder and encoder against the real FFmpeg (the tests return early when FFmpeg is not installed).</summary>
public class VideoIoTests
{
    const int W = 640, H = 360, Fps = 30, Frames = 180;

    /// <summary>Frame i shows its index as 10 black/white blocks, robust to lossy compression.</summary>
    static void Fill(int index, byte[] px)
    {
        for (var i = 0; i < px.Length; i += 4)
        {
            px[i] = 90;
            px[i + 1] = 90;
            px[i + 2] = 90;
            px[i + 3] = 255;
        }
        for (var bit = 0; bit < 10; bit++)
        {
            var on = ((index >> bit) & 1) == 1;
            for (var y = 8; y < 56; y++)
            {
                for (var x = 8 + bit * 60; x < 56 + bit * 60; x++)
                {
                    var o = (y * W + x) * 4;
                    var v = on ? (byte)250 : (byte)5;
                    px[o] = v;
                    px[o + 1] = v;
                    px[o + 2] = v;
                }
            }
        }
    }

    static int ReadIndex(RawCanvasFrame f)
    {
        var n = 0;
        for (var bit = 0; bit < 10; bit++)
        {
            if (f.GetPixel(32 + bit * 60, 32).R > 128) n |= 1 << bit;
        }
        return n;
    }

    static string MakeTake(string tag)
    {
        var dir = TestFfmpeg.NewTempDir(tag);
        var path = Path.Combine(dir, "raw.mkv");
        TestFfmpeg.WriteRawTake(path, W, H, Fps, Frames, Fill);
        return path;
    }

    [Fact]
    public void Decoder_streams_with_a_bounded_ring_and_seeks_exactly_both_ways()
    {
        if (TestFfmpeg.Exe is null) return;
        var path = MakeTake("decode");
        using var source = new FfmpegVideoFrameSource(TestFfmpeg.Exe, path, W, H, Fps, Frames, ringFrames: 12);

        for (var i = 0; i < Frames; i++)
        {
            using var lease = source.Lease(i);
            Assert.Equal(i, ReadIndex(lease.Frame));
        }
        Assert.Equal(1, source.SpawnCount);
        Assert.InRange(source.BufferCount, 1, 12);

        foreach (var i in new[] { 100, 10, 11, 179, 0, 150, 37 })
        {
            using var lease = source.Lease(i);
            Assert.Equal(i, ReadIndex(lease.Frame));
        }
        Assert.InRange(source.BufferCount, 1, 12);
        Assert.Equal(Frames - 1, ReadIndex(source.GetFrameAtIndex(Frames + 50)));
        Assert.Equal(45, ReadIndex(((IVideoFrameSource)source).GetFrameAtTime(1.5)));
    }

    [Fact]
    public void Leased_frames_are_never_recycled_while_held()
    {
        if (TestFfmpeg.Exe is null) return;
        var path = MakeTake("lease");
        using var source = new FfmpegVideoFrameSource(TestFfmpeg.Exe, path, W, H, Fps, Frames, ringFrames: 4);
        var held = Enumerable.Range(0, 8).Select(source.Lease).ToList();
        for (var i = 8; i < 40; i++)
        {
            using var lease = source.Lease(i);
        }
        for (var i = 0; i < held.Count; i++) Assert.Equal(i, ReadIndex(held[i].Frame));
        held.ForEach(l => l.Dispose());
    }

    [Fact]
    public void A_missing_or_corrupt_video_is_an_input_error_with_ffmpegs_message()
    {
        if (TestFfmpeg.Exe is null) return;
        var dir = TestFfmpeg.NewTempDir("bad");
        var missing = Assert.Throws<RenderException>(() => new FfmpegVideoFrameSource(TestFfmpeg.Exe, Path.Combine(dir, "raw.mkv"), W, H, Fps, 10));
        Assert.Equal(RenderErrorKind.Input, missing.Kind);

        var corrupt = Path.Combine(dir, "corrupt.mkv");
        File.WriteAllBytes(corrupt, [.. Enumerable.Range(0, 4096).Select(i => (byte)(i * 37))]);
        var ex = Assert.Throws<RenderException>(() => new FfmpegVideoFrameSource(TestFfmpeg.Exe, corrupt, W, H, Fps, 10));
        Assert.Equal(RenderErrorKind.Input, ex.Kind);
        Assert.Contains("FFmpeg said", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("(FFmpeg printed nothing)", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mp4_is_h264_yuv420p_bt709_with_faststart_and_chapters()
    {
        if (TestFfmpeg.Exe is null || TestFfmpeg.Probe is null) return;
        var dir = TestFfmpeg.NewTempDir("mp4");
        var output = Path.Combine(dir, "render.mp4");
        await using var sink = new FfmpegRenderVideoSink(TestFfmpeg.Exe, "mp4", draft: true);
        sink.Configure(new RenderOutputOptions { Chapters = [new("Intro", 0), new("Merge", 1)], DurationSeconds = 2, Codec = "x264" });
        await sink.StartAsync(W, H, Fps, output);
        var px = new byte[W * H * 4];
        for (var i = 0; i < 60; i++)
        {
            Fill(i, px);
            await sink.WriteFrameAsync(new RawCanvasFrame(W, H, px));
        }
        await sink.CompleteAsync();

        var stream = TestFfmpeg.RunProbe("-v", "error", "-select_streams", "v:0", "-show_entries",
            "stream=codec_name,pix_fmt,color_space,color_primaries,color_transfer,width,height", "-of", "default=nw=1", output);
        Assert.Contains("codec_name=h264", stream, StringComparison.Ordinal);
        Assert.Contains("pix_fmt=yuv420p", stream, StringComparison.Ordinal);
        Assert.Contains("color_space=bt709", stream, StringComparison.Ordinal);
        Assert.Contains("color_primaries=bt709", stream, StringComparison.Ordinal);
        var chapters = TestFfmpeg.RunProbe("-v", "error", "-show_chapters", "-of", "csv", output);
        Assert.Equal(2, chapters.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Contains("Merge", chapters, StringComparison.Ordinal);
        Assert.False(File.Exists(output + ".chapters.ffmeta"));
    }

    [Theory]
    [InlineData("apng", "render.png", "apng")]
    [InlineData("gif", "render.gif", "gif")]
    [InlineData("webm", "render.webm", "vp9")]
    public async Task Other_formats_produce_a_real_file(string format, string name, string codec)
    {
        if (TestFfmpeg.Exe is null || TestFfmpeg.Probe is null) return;
        var dir = TestFfmpeg.NewTempDir(format);
        var output = Path.Combine(dir, name);
        await using var sink = new FfmpegRenderVideoSink(TestFfmpeg.Exe, format, draft: true);
        await sink.StartAsync(320, 180, 15, output);
        var frame = RawCanvasFrame.CreateSolid(320, 180, 200, 120, 40);
        for (var i = 0; i < 10; i++) await sink.WriteFrameAsync(frame);
        await sink.CompleteAsync();
        Assert.True(new FileInfo(output).Length > 100);
        Assert.Contains($"codec_name={codec}", TestFfmpeg.RunProbe("-v", "error", "-show_entries", "stream=codec_name", "-of", "default=nw=1", output),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_encoder_failure_is_an_error_with_ffmpegs_message_not_a_silent_empty_file()
    {
        if (TestFfmpeg.Exe is null) return;
        var dir = TestFfmpeg.NewTempDir("fail");
        var output = Path.Combine(dir, "render.gif");
        Directory.CreateDirectory(output); // FFmpeg cannot open a directory as its output file
        var sink = new FfmpegRenderVideoSink(TestFfmpeg.Exe, "gif");
        var frame = RawCanvasFrame.CreateSolid(320, 180, 1, 2, 3);
        var ex = await Assert.ThrowsAsync<RenderException>(async () =>
        {
            await sink.StartAsync(320, 180, 15, output);
            for (var i = 0; i < 200; i++) await sink.WriteFrameAsync(frame);
            await sink.CompleteAsync();
        });
        Assert.Equal(RenderErrorKind.Encoder, ex.Kind);
        Assert.Contains("FFmpeg said", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("(FFmpeg printed nothing)", ex.Message, StringComparison.Ordinal);
        await sink.DisposeAsync();
    }

    [Fact]
    public void Encoder_arguments_follow_spec_11()
    {
        var caps = new FfmpegCapabilities(Nvenc: false, X264: true, Vp9: true, SvtAv1: true);
        var mp4 = string.Join(' ', EncoderArgs.Build("mp4", 1920, 1080, 60, false, "o.mp4", caps));
        Assert.Contains("-c:v libx264 -preset slow -crf 18", mp4, StringComparison.Ordinal);
        Assert.Contains("out_color_matrix=bt709", mp4, StringComparison.Ordinal);
        Assert.Contains("format=yuv420p", mp4, StringComparison.Ordinal);
        Assert.Contains("-movflags +faststart", mp4, StringComparison.Ordinal);
        Assert.Contains("-colorspace bt709", mp4, StringComparison.Ordinal);
        var nvenc = string.Join(' ', EncoderArgs.Build("mp4", 1920, 1080, 60, false, "o.mp4", caps with { Nvenc = true }));
        Assert.Contains("h264_nvenc", nvenc, StringComparison.Ordinal);
        var vp9 = string.Join(' ', EncoderArgs.Build("webm", 1920, 1080, 60, false, "o.webm", caps));
        Assert.Contains("-c:v libvpx-vp9 -crf 30 -b:v 0", vp9, StringComparison.Ordinal);
        var av1 = string.Join(' ', EncoderArgs.Build("webm", 1920, 1080, 60, false, "o.webm", caps, new RenderOutputOptions { Codec = "av1" }));
        Assert.Contains("libsvtav1", av1, StringComparison.Ordinal);
        var gif = string.Join(' ', EncoderArgs.Build("gif", 960, 540, 15, false, "o.gif", caps));
        Assert.Contains("palettegen=stats_mode=diff", gif, StringComparison.Ordinal);
        Assert.Contains("paletteuse", gif, StringComparison.Ordinal);
        Assert.Throws<RenderException>(() => EncoderArgs.Build("avi", 10, 10, 1, false, "o", caps));
    }
}
