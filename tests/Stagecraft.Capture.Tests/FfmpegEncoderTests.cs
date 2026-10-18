using Stagecraft.Capture.Ffmpeg;
using Stagecraft.Runner.Execution;
using Xunit;

public class FfmpegEncoderTests
{
    internal sealed class FakeFfmpegProbeBackend : IFfmpegProbeBackend
    {
        public HashSet<string> ExistingFiles { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Env { get; } = new(StringComparer.OrdinalIgnoreCase);
        public string? ConfigFfmpegPath { get; set; }
        public string VersionOutput { get; set; } = "ffmpeg version 6.1.1-full_build Copyright (c) 2000-2023 the FFmpeg developers";
        public (int ExitCode, string Stderr)? VersionFailure { get; set; }
        public int? VersionTimeoutMs { get; private set; }

        /// <summary>Encoders whose 1-frame test encode succeeds (with yuv420p).</summary>
        public HashSet<string> WorkingEncoders { get; } = new(["libx264", "h264_nvenc"], StringComparer.OrdinalIgnoreCase);

        /// <summary>Encoders that also accept yuv444p.</summary>
        public HashSet<string> Yuv444Encoders { get; } = new(["libx264", "h264_nvenc"], StringComparer.OrdinalIgnoreCase);

        public List<string> Invocations { get; } = [];
        public DateTime LastWrite { get; set; } = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public bool FileExists(string path) => ExistingFiles.Contains(path);
        public string? GetEnvironmentVariable(string name) => Env.TryGetValue(name, out var val) ? val : null;
        public string? ReadConfigFfmpegPath() => ConfigFfmpegPath;
        public DateTime GetLastWriteTimeUtc(string path) => LastWrite;

        public (int ExitCode, string Stdout, string Stderr) RunProcess(string exePath, string arguments, int timeoutMs = 5000)
        {
            Invocations.Add(arguments);
            if (arguments.Contains("-version", StringComparison.Ordinal))
            {
                VersionTimeoutMs = timeoutMs;
                return VersionFailure is { } f ? (f.ExitCode, "", f.Stderr) : (0, VersionOutput, "");
            }
            if (arguments.Contains("-f null", StringComparison.Ordinal))
            {
                var enc = ArgAfter(arguments, "-c:v");
                var pix = ArgAfter(arguments, "-pix_fmt");
                var ok = WorkingEncoders.Contains(enc) && (pix != "yuv444p" || Yuv444Encoders.Contains(enc));
                return ok ? (0, "", "") : (1, "", $"Cannot load {enc} (pix_fmt {pix})");
            }
            return (1, "", "unexpected");
        }

        static string ArgAfter(string args, string flag)
        {
            var parts = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var i = Array.IndexOf(parts, flag);
            return i >= 0 && i + 1 < parts.Length ? parts[i + 1] : "";
        }
    }

    static FakeFfmpegProbeBackend BackendWith(string path = @"C:\bin\ffmpeg.exe")
    {
        var backend = new FakeFfmpegProbeBackend();
        backend.ExistingFiles.Add(path);
        return backend;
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
    public void Locate_never_falls_back_to_a_developer_install_path()
    {
        var backend = BackendWith(@"D:\Apps\msys64\mingw64\bin\ffmpeg.exe");

        var ex = Assert.Throws<RunnerException>(() => new FfmpegLocator(backend).Locate());

        Assert.Equal("STG2401", ex.Code);
        Assert.Contains("settings.json", ex.Message);
    }

    [Fact]
    public void Version_check_allows_a_slow_cold_start_and_reports_why_it_failed()
    {
        // An msys2 FFmpeg can take over 5 s to load its DLLs the first time.
        var backend = BackendWith();
        new FfmpegLocator(backend).Locate(@"C:\bin\ffmpeg.exe");
        Assert.True(backend.VersionTimeoutMs >= 30_000, $"timeout was {backend.VersionTimeoutMs} ms");

        var failing = BackendWith();
        failing.VersionFailure = (-1, "FFmpeg timed out after 30000 ms");
        var ex = Assert.Throws<RunnerException>(() => new FfmpegLocator(failing).Locate(@"C:\bin\ffmpeg.exe"));
        Assert.Equal("STG2401", ex.Code);
        Assert.Contains("timed out after 30000 ms", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Locate_with_a_missing_explicit_path_names_it()
    {
        var backend = BackendWith();

        var ex = Assert.Throws<RunnerException>(() => new FfmpegLocator(backend).Locate(@"C:\nope\ffmpeg.exe"));

        Assert.Equal("STG2401", ex.Code);
        Assert.Contains(@"C:\nope\ffmpeg.exe", ex.Message);
    }

    [Fact]
    public void Settings_file_ffmpegPath_is_read_from_the_stagecraft_settings_json()
    {
        var dir = Path.Combine(Path.GetTempPath(), "stg-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var settings = Path.Combine(dir, "settings.json");
            File.WriteAllText(settings, """{ "ffmpegPath": "C:\\tools\\ffmpeg.exe", "other": 1 }""");
            Assert.Equal(@"C:\tools\ffmpeg.exe", SystemFfmpegProbeBackend.ReadFfmpegPathFromSettings(settings));

            File.WriteAllText(settings, """{ "ffmpeg": "C:\\old\\ffmpeg.exe" }""");
            Assert.Null(SystemFfmpegProbeBackend.ReadFfmpegPathFromSettings(settings));

            File.WriteAllText(settings, "not json");
            Assert.Null(SystemFfmpegProbeBackend.ReadFfmpegPathFromSettings(settings));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
        Assert.EndsWith(Path.Combine("fezcode", "Stagecraft", "settings.json"), SystemFfmpegProbeBackend.DefaultSettingsPath());
    }

    [Fact]
    public void Locate_rejects_ffmpeg_older_than_6_0_with_STG2401()
    {
        var backend = BackendWith();
        backend.VersionOutput = "ffmpeg version 5.1.2 Copyright (c) 2000-2022 the FFmpeg developers";

        var locator = new FfmpegLocator(backend);
        var ex = Assert.Throws<RunnerException>(() => locator.Locate(@"C:\bin\ffmpeg.exe"));
        Assert.Equal("STG2401", ex.Code);
        Assert.Contains("6.0", ex.Message);
    }

    [Fact]
    public void Locate_probes_each_encoder_with_a_real_test_encode_not_the_encoder_list()
    {
        var backend = BackendWith();
        backend.WorkingEncoders.Clear();
        backend.WorkingEncoders.Add("h264_qsv");
        backend.WorkingEncoders.Add("libx264");
        backend.Yuv444Encoders.Clear();
        backend.Yuv444Encoders.Add("libx264");

        var info = new FfmpegLocator(backend).Locate(@"C:\bin\ffmpeg.exe");

        Assert.Equal(["h264_qsv", "libx264"], info.AvailableEncoders.OrderBy(e => e, StringComparer.Ordinal));
        Assert.Contains("libx264", info.Yuv444Encoders!);
        Assert.DoesNotContain("h264_qsv", info.Yuv444Encoders!);
        Assert.DoesNotContain(backend.Invocations, a => a.Contains("-encoders", StringComparison.Ordinal));
        Assert.Contains(backend.Invocations, a => a.Contains("-f lavfi", StringComparison.Ordinal) && a.Contains("-c:v h264_nvenc", StringComparison.Ordinal));
        Assert.Contains("Cannot load h264_nvenc", info.ProbeErrors!["h264_nvenc"]);
    }

    [Fact]
    public void Probe_results_are_cached_per_path_and_file_version()
    {
        var backend = BackendWith();
        var cache = new FfmpegProbeCache();
        var locator = new FfmpegLocator(backend, cache);

        locator.Locate(@"C:\bin\ffmpeg.exe");
        var probesAfterFirst = backend.Invocations.Count(a => a.Contains("-f null", StringComparison.Ordinal));
        locator.Locate(@"C:\bin\ffmpeg.exe");
        var probesAfterSecond = backend.Invocations.Count(a => a.Contains("-f null", StringComparison.Ordinal));
        Assert.True(probesAfterFirst > 0);
        Assert.Equal(probesAfterFirst, probesAfterSecond);

        backend.LastWrite = backend.LastWrite.AddDays(1); // ffmpeg.exe was replaced: probe again
        locator.Locate(@"C:\bin\ffmpeg.exe");
        Assert.True(backend.Invocations.Count(a => a.Contains("-f null", StringComparison.Ordinal)) > probesAfterSecond);
    }

    [Fact]
    public void Locate_fails_with_STG2406_when_no_encoder_works()
    {
        var backend = BackendWith();
        backend.WorkingEncoders.Clear();

        var ex = Assert.Throws<RunnerException>(() => new FfmpegLocator(backend).Locate(@"C:\bin\ffmpeg.exe"));

        Assert.Equal("STG2406", ex.Code);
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

        var amfAndQsv = new HashSet<string>(["h264_qsv", "h264_amf", "libx264"], StringComparer.OrdinalIgnoreCase);
        Assert.Equal("h264_amf", FfmpegEncoderSelector.Select("auto", amfAndQsv, 1600, 960, 60, "raw.mkv").EncoderName);
    }

    [Fact]
    public void EncoderSelector_uses_the_probed_yuv444_support()
    {
        var info = new FfmpegInfo(@"C:\bin\ffmpeg.exe", "6.1", new HashSet<string>(["h264_nvenc"]))
        {
            Yuv444Encoders = new HashSet<string>(),
        };

        var choice = FfmpegEncoderSelector.Select("auto", info, 1600, 960, 60, "raw.mkv");

        Assert.Equal("yuv420p", choice.PixelFormat);
        Assert.Contains("-pix_fmt yuv420p", choice.ArgumentsString);
    }

    [Theory]
    [InlineData(60, 30)]
    [InlineData(30, 15)]
    [InlineData(120, 30)]
    [InlineData(1, 1)]
    public void Raw_takes_use_a_short_gop_for_seeking(double fps, int expectedGop)
    {
        var all = new HashSet<string>(["libx264", "h264_nvenc", "h264_amf", "h264_qsv"]);
        foreach (var mode in new[] { "x264", "nvenc", "amf", "qsv" })
        {
            var choice = FfmpegEncoderSelector.Select(mode, all, 640, 480, fps, "raw.mkv");
            Assert.Contains($"-g {expectedGop} ", choice.ArgumentsString);
            Assert.Contains("-bf 0", choice.ArgumentsString);
        }
    }

    [Fact]
    public void Unknown_encoder_mode_is_an_error_listing_valid_values()
    {
        Assert.True(FfmpegEncoderSelector.IsKnownMode("auto"));
        Assert.True(FfmpegEncoderSelector.IsKnownMode("NVENC"));
        Assert.True(FfmpegEncoderSelector.IsKnownMode("h264_qsv"));
        Assert.False(FfmpegEncoderSelector.IsKnownMode("hevc"));
        Assert.Contains("x264", FfmpegEncoderSelector.KnownModes);

        var ex = Assert.Throws<RunnerException>(() =>
            FfmpegEncoderSelector.Select("hevc", new HashSet<string>(["libx264"]), 640, 480, 60, "raw.mkv"));
        Assert.Equal("STG2406", ex.Code);
        Assert.Contains("auto", ex.Message);
        Assert.Contains("x264", ex.Message);
    }

    [Fact]
    public void Explicit_encoder_that_failed_the_probe_is_an_error_with_the_probe_output()
    {
        var info = new FfmpegInfo(@"C:\bin\ffmpeg.exe", "6.1", new HashSet<string>(["libx264"]))
        {
            ProbeErrors = new Dictionary<string, string> { ["h264_nvenc"] = "Cannot load nvcuda.dll" },
        };

        var ex = Assert.Throws<RunnerException>(() => FfmpegEncoderSelector.Select("nvenc", info, 640, 480, 60, "raw.mkv"));

        Assert.Equal("STG2406", ex.Code);
        Assert.Contains("nvcuda.dll", ex.Message);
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
