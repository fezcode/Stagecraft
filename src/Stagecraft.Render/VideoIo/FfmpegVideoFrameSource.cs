using System.Globalization;
using System.Text.RegularExpressions;

namespace Stagecraft.Render.VideoIo;

/// <summary>
/// Streaming FFmpeg decoder (spec 03 §2): one child process writes BGRA frames sequentially into a small ring of
/// reusable buffers; a request behind the ring (or far ahead) re-spawns FFmpeg with <c>-ss</c> before <c>-i</c>, which
/// seeks to the nearest keyframe (raw takes use short GOPs) and decodes forward to the exact frame. Memory is bounded
/// by the ring, never by the take length. Leased buffers are never recycled, so parallel workers can read safely.
/// </summary>
public sealed partial class FfmpegVideoFrameSource : IVideoFrameSource
{
    sealed class Slot(RawCanvasFrame frame)
    {
        public int Index = -1;
        public int Leases;
        public long Stamp;
        public RawCanvasFrame Frame { get; } = frame;
    }

    readonly string exe;
    readonly string path;
    readonly int frameBytes;
    readonly int capacity;
    readonly int forwardLimit;
    readonly List<Slot> slots = [];
    readonly Lock sync = new();
    FfmpegProcess? decoder;
    int nextIndex;
    int knownLast = -1;
    bool sawEnd;
    long stamp;

    public FfmpegVideoFrameSource(string ffmpegExePath, string videoFilePath, int width, int height, double fps, int expectedFrames = 0)
        : this(ffmpegExePath, videoFilePath, width, height, fps, expectedFrames, ringFrames: 0)
    {
    }

    /// <param name="ringFrames">Buffers kept in the ring; 0 picks a size from a ~300 MB budget (8–64 frames).</param>
    public FfmpegVideoFrameSource(string ffmpegExePath, string videoFilePath, int width, int height, double fps, int expectedFrames, int ringFrames)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ffmpegExePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(videoFilePath);
        if (width <= 0 || height <= 0) throw new RenderException(RenderErrorKind.Input, $"Invalid video size {width}x{height} in the take manifest");
        if (!File.Exists(videoFilePath)) throw new RenderException(RenderErrorKind.Input, $"The take's video '{videoFilePath}' does not exist");

        exe = ffmpegExePath;
        path = videoFilePath;
        Width = width;
        Height = height;
        Fps = fps > 0 ? fps : 60;
        frameBytes = width * height * 4;
        capacity = ringFrames > 0 ? ringFrames : (int)Math.Clamp(300L * 1024 * 1024 / frameBytes, 8, 64);
        forwardLimit = Math.Max(8, (int)Math.Ceiling(Fps * 1.5));
        FrameCount = expectedFrames > 0 ? expectedFrames : ProbeFrameCount();

        // Decode the first frame now: a missing codec or a corrupt file fails here with FFmpeg's own words.
        using var first = Lease(0);
    }

    public int Width { get; }
    public int Height { get; }
    public double Fps { get; }
    public int FrameCount { get; private set; }

    /// <summary>How many times FFmpeg was (re)started; sequential reads start it once.</summary>
    public int SpawnCount { get; private set; }

    /// <summary>Ring buffers currently allocated.</summary>
    public int BufferCount
    {
        get
        {
            lock (sync) return slots.Count;
        }
    }

    public RawCanvasFrame GetFrameAtIndex(int frameIndex)
    {
        using var lease = Lease(frameIndex);
        return lease.Frame.CopyPixels();
    }

    public FrameLease Lease(int frameIndex)
    {
        lock (sync)
        {
            var index = Math.Clamp(frameIndex, 0, Math.Max(0, FrameCount - 1));
            var slot = Find(index) ?? DecodeTo(index);
            slot.Leases++;
            return new FrameLease(slot.Frame, () =>
            {
                lock (sync) slot.Leases--;
            });
        }
    }

    Slot? Find(int index)
    {
        foreach (var s in slots)
        {
            if (s.Index != index) continue;
            s.Stamp = ++stamp;
            return s;
        }
        return null;
    }

    Slot DecodeTo(int index)
    {
        if (sawEnd && knownLast >= 0 && index > knownLast) return Find(knownLast) ?? DecodeTo(knownLast);
        if (decoder is null || index < nextIndex || index - nextIndex > forwardLimit) Spawn(index);

        while (true)
        {
            var slot = FreeSlot();
            if (!ReadFrame(slot.Frame.BgraPixels))
            {
                slot.Index = -1;
                if (knownLast < 0) throw DecodeFailure("produced no frames");
                FrameCount = Math.Min(FrameCount, knownLast + 1);
                return Find(knownLast) ?? DecodeTo(knownLast);
            }
            slot.Index = nextIndex;
            slot.Stamp = ++stamp;
            knownLast = Math.Max(knownLast, nextIndex);
            nextIndex++;
            if (slot.Index >= index) return slot;
        }
    }

    Slot FreeSlot()
    {
        if (slots.Count < capacity) return Add();
        Slot? oldest = null;
        foreach (var s in slots)
        {
            if (s.Leases == 0 && (oldest is null || s.Stamp < oldest.Stamp)) oldest = s;
        }
        return oldest ?? Add();

        Slot Add()
        {
            var s = new Slot(new RawCanvasFrame(Width, Height, new byte[frameBytes]));
            slots.Add(s);
            return s;
        }
    }

    bool ReadFrame(byte[] buffer)
    {
        var stdout = decoder!.Stdout!;
        var read = 0;
        while (read < buffer.Length)
        {
            var n = stdout.Read(buffer, read, buffer.Length - read);
            if (n <= 0) break;
            read += n;
        }
        if (read == buffer.Length) return true;

        decoder.WaitForExit(10_000);
        var failed = decoder.HasExited && decoder.ExitCode != 0;
        if (failed && knownLast < 0) throw DecodeFailure($"exited with code {decoder.ExitCode}");
        sawEnd = true;
        return false;
    }

    RenderException DecodeFailure(string what)
    {
        var tail = decoder?.StderrTail() ?? "";
        return new RenderException(RenderErrorKind.Input,
            $"FFmpeg could not decode '{path}' ({what}). FFmpeg said:{Environment.NewLine}{tail}");
    }

    void Spawn(int index)
    {
        decoder?.Dispose();
        var args = new List<string> { "-hide_banner", "-loglevel", "error", "-nostdin" };
        if (index > 0)
        {
            // -ss before -i: jump to the keyframe before, then decode forward; half a frame early so frame `index` is first.
            args.AddRange(["-ss", ((index - 0.5) / Fps).ToString("0.######", CultureInfo.InvariantCulture)]);
        }
        args.AddRange(["-i", path, "-map", "0:v:0", "-an", "-sn", "-fps_mode", "passthrough",
            "-s", $"{Width}x{Height}", "-pix_fmt", "bgra", "-f", "rawvideo", "-"]);
        decoder = FfmpegProcess.Start(exe, args, stdin: false, stdout: true);
        nextIndex = index;
        sawEnd = false;
        SpawnCount++;
    }

    int ProbeFrameCount()
    {
        using var probe = FfmpegProcess.Start(exe, ["-hide_banner", "-nostdin", "-i", path], stdin: false, stdout: false);
        probe.WaitForExit(15_000);
        var match = DurationPattern().Match(probe.StderrTail());
        if (!match.Success) return int.MaxValue;
        var seconds = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) * 3600
                      + int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) * 60
                      + double.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
        return Math.Max(1, (int)Math.Round(seconds * Fps));
    }

    [GeneratedRegex(@"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)")]
    private static partial Regex DurationPattern();

    public void Dispose()
    {
        lock (sync)
        {
            decoder?.Dispose();
            decoder = null;
        }
    }
}
