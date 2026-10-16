using Stagecraft.Capture.Ffmpeg;
using Stagecraft.Runner.Execution;
using Xunit;

public class FfmpegEncoderTests
{
    sealed class FakeFfmpegProbeBackend : IFfmpegProbeBackend
    {
        public HashSet<string> ExistingFiles { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Env { get; } = new(StringComparer.OrdinalIgnoreCase);
        public string? ConfigFfmpegPath { get; set; }
        public string VersionOutput { get; set; } = "ffmpeg version 6.1.1-full_build Copyright (c) 2000-2023 the FFmpeg developers";
        public string EncodersOutput { get; set; } = """
            Encoders:
             V..... = Video
             V....D libx264              libx264 H.264 / AVC / MPEG-4 AVC / MPEG-4 part 10 (codec h264)
             V....D h264_nvenc           NVIDIA NVENC H.264 encoder (codec h264)
            """;

        public bool FileExists(string path) => ExistingFiles.Contains(path);
        public string? GetEnvironmentVariable(string name) => Env.TryGetValue(name, out var val) ? val : null;
        public string? ReadConfigFfmpegPath() => ConfigFfmpegPath;

        public (int ExitCode, string Stdout, string Stderr) RunProcess(string exePath, string arguments, int timeoutMs = 5000)
        {
            if (arguments.Contains("-version", StringComparison.Ordinal))
            {
                return (0, VersionOutput, "");
            }
            if (arguments.Contains("-encoders", StringComparison.Ordinal))
            {
                return (0, EncodersOutput, "");
            }
            return (0, "", "");
        }
    }

    [Fact]
    public void Locate_respects_priority_explicit_then_env_then_config_then_path()
    {
        var backend = new FakeFfmpegProbeBackend();
        backend.ExistingFiles.Add(@"C:\explicit\ffmpeg.exe");
        backend.ExistingFiles.Add(@"C:\env\ffmpeg.exe");
        backend.ExistingFiles.Add(@"C:\config\ffmpeg.exe");
        backend.ExistingFiles.Add(@"C:\path\ffmpeg.exe");
        backend.Env["STAGECRAFT_FFMPEG"] = @"C:\env\ffmpeg.exe";
        backend.ConfigFfmpegPath = @"C:\config\ffmpeg.exe";
        backend.Env["PATH"] = @"C:\path";

        var locator = new FfmpegLocator(backend);

        Assert.Equal(@"C:\explicit\ffmpeg.exe", locator.Locate(@"C:\explicit\ffmpeg.exe").ExePath);
        Assert.Equal(@"C:\env\ffmpeg.exe", locator.Locate().ExePath);

        backend.Env.Remove("STAGECRAFT_FFMPEG");
        Assert.Equal(@"C:\config\ffmpeg.exe", locator.Locate().ExePath);

        backend.ConfigFfmpegPath = null;
        Assert.Equal(@"C:\path\ffmpeg.exe", locator.Locate().ExePath);
    }

    [Fact]
    public void Locate_rejects_ffmpeg_older_than_6_0_with_STG2401()
    {
        var backend = new FakeFfmpegProbeBackend
        {
            VersionOutput = "ffmpeg version 5.1.2 Copyright (c) 2000-2022 the FFmpeg developers",
        };
        backend.ExistingFiles.Add(@"C:\bin\ffmpeg.exe");

        var locator = new FfmpegLocator(backend);
        var ex = Assert.Throws<RunnerException>(() => locator.Locate(@"C:\bin\ffmpeg.exe"));
        Assert.Equal("STG2401", ex.Code);
        Assert.Contains("6.0", ex.Message);
    }

    [Fact]
    public void EncoderSelector_auto_picks_nvenc_then_amf_then_qsv_then_libx264()
    {
        var nvencAvailable = new HashSet<string>(["libx264", "h264_nvenc"], StringComparer.OrdinalIgnoreCase);
        var choice1 = FfmpegEncoderSelector.Select("auto", nvencAvailable, 1600, 960, 60, "raw.mkv");
        Assert.Equal("h264_nvenc", choice1.EncoderName);
        Assert.Equal("yuv444p", choice1.PixelFormat);
        Assert.Contains("-c:v h264_nvenc", choice1.ArgumentsString);
        Assert.Contains("-preset p4", choice1.ArgumentsString);
        Assert.Contains("-qp 16", choice1.ArgumentsString);

        var x264Only = new HashSet<string>(["libx264"], StringComparer.OrdinalIgnoreCase);
        var choice2 = FfmpegEncoderSelector.Select("auto", x264Only, 1600, 960, 60, "raw.mkv");
        Assert.Equal("libx264", choice2.EncoderName);
        Assert.Equal("yuv444p", choice2.PixelFormat);
        Assert.Contains("-c:v libx264 -preset ultrafast -crf 14", choice2.ArgumentsString);
    }

    [Fact]
    public async Task MemoryVideoEncoder_records_written_frames()
    {
        await using var enc = new MemoryVideoEncoder("libx264", "yuv444p");
        await enc.StartAsync(2, 2, 60, "raw.mkv");
        await enc.WriteFrameAsync(new byte[16]);
        await enc.WriteFrameAsync(new byte[16]);
        await enc.CompleteAsync();

        Assert.Equal(2, enc.FramesWritten);
        Assert.True(enc.Completed);
    }
}
