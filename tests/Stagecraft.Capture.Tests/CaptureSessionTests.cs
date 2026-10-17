using Stagecraft.Capture;
using Stagecraft.Capture.Ffmpeg;
using Stagecraft.Runner.Fakes;
using Stagecraft.Timeline;
using Xunit;

public class CaptureSessionTests
{
    sealed class SyntheticFrameCaptureBackend : IFrameCaptureBackend
    {
        readonly Queue<RawBgraFrame> frames = new();
        RawBgraFrame? lastFrame;

        public PixelRect CaptureBounds { get; set; } = new(100, 100, 4, 4);

        public void Enqueue(long qpc, int width, int height, byte marker)
        {
            var pixels = new byte[width * height * 4];
            pixels[0] = marker;
            pixels[3] = 255;
            frames.Enqueue(new RawBgraFrame(qpc, width, height, pixels));
        }

        public RawBgraFrame? TryCaptureFrame()
        {
            if (frames.Count > 0)
            {
                lastFrame = frames.Dequeue();
                CaptureBounds = new PixelRect(CaptureBounds.X, CaptureBounds.Y, lastFrame.Width, lastFrame.Height);
            }
            return lastFrame;
        }

        public void Dispose()
        {
        }
    }

    [Fact]
    public void PreflightSnapshot_writes_valid_png_signature_and_chunks()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "stagecraft-png-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var pixels = new byte[4 * 4 * 4];
            for (var i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = 200;     // B
                pixels[i + 1] = 100; // G
                pixels[i + 2] = 50;  // R
                pixels[i + 3] = 255; // A
            }
            var frame = new RawBgraFrame(12345, 4, 4, pixels);
            var pngPath = Path.Combine(tempDir, "preflight.png");

            PreflightSnapshot.SavePng(frame, pngPath);
            Assert.True(File.Exists(pngPath));

            var bytes = File.ReadAllBytes(pngPath);
            Assert.True(bytes.Length > 32);
            // PNG signature: 89 50 4E 47 0D 0A 1A 0A
            Assert.Equal(0x89, bytes[0]);
            Assert.Equal((byte)'P', bytes[1]);
            Assert.Equal((byte)'N', bytes[2]);
            Assert.Equal((byte)'G', bytes[3]);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public async Task CaptureSession_sets_first_frame_t0_and_emits_cfr_frames_and_frame_index()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "stagecraft-cap-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var clock = new FakeClock();
            var backend = new SyntheticFrameCaptureBackend();
            backend.Enqueue(qpc: 5000, width: 4, height: 4, marker: 11);

            var encoder = new MemoryVideoEncoder("libx264", "yuv444p");
            await using var session = new CaptureSession(
                backend,
                encoder,
                clock,
                new CaptureSessionOptions(
                    OutputDirectory: tempDir,
                    Fps: 10.0,
                    WriteFrameIndex: true,
                    BackgroundPump: false));

            var first = await session.StartAndWaitFirstFrameAsync();
            Assert.Equal(5000, first.QpcTimestamp);
            Assert.Equal(4, first.Width);
            Assert.Equal(4, first.Height);

            clock.Start(first.QpcTimestamp);
            await clock.DelayAsync(0.20); // 200 ms at 10 fps -> ticks at 0.0, 0.1, 0.2 (3 frames)

            await session.StopAsync();

            Assert.NotNull(session.CompletedVideo);
            Assert.Equal(3, session.CompletedVideo!.Frames);
            Assert.Equal(3, encoder.FramesWritten);
            Assert.False(session.CompletedVideo.CursorCaptured);

            var indexFile = Path.Combine(tempDir, "frames.bin");
            Assert.True(File.Exists(indexFile));
            using var fs = File.OpenRead(indexFile);
            var entries = FrameIndexFile.Read(fs);
            Assert.Equal(3, entries.Count);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public async Task CaptureSession_letterboxes_and_warns_STG0702_when_window_resizes_mid_take()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "stagecraft-resize-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var clock = new FakeClock();
            var backend = new SyntheticFrameCaptureBackend();
            backend.Enqueue(qpc: 1000, width: 4, height: 4, marker: 1);
            backend.Enqueue(qpc: 1000 + clock.Frequency / 10, width: 8, height: 6, marker: 2); // Resized!

            var encoder = new MemoryVideoEncoder("libx264", "yuv444p");
            await using var session = new CaptureSession(
                backend,
                encoder,
                clock,
                new CaptureSessionOptions(
                    OutputDirectory: tempDir,
                    Fps: 10.0,
                    WriteFrameIndex: false,
                    BackgroundPump: false));

            var first = await session.StartAndWaitFirstFrameAsync();
            clock.Start(first.QpcTimestamp);
            await clock.DelayAsync(0.10);
            session.PumpOnce(); // Captures the resized 8x6 frame and letterboxes to 4x4
            await session.StopAsync();

            Assert.Equal(2, encoder.FramesWritten);
            Assert.All(encoder.Frames, f => Assert.Equal(4 * 4 * 4, f.Length));
            Assert.Contains(session.CaptureWarnings, w => w.Code == "STG0702");
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { /* ignore */ }
        }
    }
}
