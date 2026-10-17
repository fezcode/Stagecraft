using Stagecraft.Capture.Ffmpeg;
using Xunit;

/// <summary>
/// Probes a real ffmpeg.exe when one is available on this machine (STAGECRAFT_FFMPEG, or the test machine's known
/// install). Only ffmpeg child processes are started; nothing touches the screen. Returns early when none exists.
/// </summary>
public class FfmpegRealProbeTests
{
    static string? FindTestFfmpeg()
    {
        var env = Environment.GetEnvironmentVariable("STAGECRAFT_FFMPEG");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return env;
        const string devMachine = @"D:\Apps\msys64\mingw64\bin\ffmpeg.exe";
        return File.Exists(devMachine) ? devMachine : null;
    }

    [Fact]
    [Trait("Category", "RealFfmpeg")]
    public void Real_ffmpeg_test_encode_finds_a_working_encoder()
    {
        if (FindTestFfmpeg() is not { } exe) return;

        var info = new FfmpegLocator(new SystemFfmpegProbeBackend(), new FfmpegProbeCache()).Locate(exe);

        Assert.NotEmpty(info.AvailableEncoders);
        var choice = FfmpegEncoderSelector.Select("auto", info, 640, 480, 60, "raw.mkv");
        Assert.Contains(choice.EncoderName, info.AvailableEncoders);
    }
}
