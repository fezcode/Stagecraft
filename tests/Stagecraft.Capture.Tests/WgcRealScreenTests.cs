using System.Diagnostics;
using Stagecraft.Capture;
using Stagecraft.Capture.Ffmpeg;
using Stagecraft.Capture.Wgc;
using Stagecraft.Runner.Abstractions;
using Xunit;

/// <summary>
/// Opt-in (Category=RealScreen): records our own TargetApp window with Windows.Graphics.Capture. It opens a window
/// but never moves the mouse or presses keys, and it only closes the process it started.
/// </summary>
public class WgcRealScreenTests
{
    static string TargetAppExe()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Stagecraft.sln"))) dir = dir.Parent;
        var exe = Directory.GetFiles(Path.Combine(dir!.FullName, "samples", "TargetApp", "bin"), "Stagecraft.TargetApp.exe", SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        return exe ?? throw new InvalidOperationException("Build samples/TargetApp first.");
    }

    [Fact]
    [Trait("Category", "RealScreen")]
    public async Task Window_capture_records_only_that_window_on_the_qpc_clock()
    {
        using var app = Process.Start(new ProcessStartInfo(TargetAppExe()) { UseShellExecute = false })!;
        try
        {
            var watch = Stopwatch.StartNew();
            while (app.MainWindowHandle == 0 && watch.Elapsed < TimeSpan.FromSeconds(15))
            {
                await Task.Delay(100);
                app.Refresh();
            }
            Assert.NotEqual(0, app.MainWindowHandle);
            await Task.Delay(800); // let it paint

            var bounds = DisplayInfo.WindowBounds(app.MainWindowHandle);
            var encoder = new MemoryVideoEncoder();
            var clock = new QpcTakeClock();
            var dir = Path.Combine(Path.GetTempPath(), "stagecraft-wgc-" + Guid.NewGuid().ToString("N")[..8]);
            await using (var session = new CaptureSession(
                new WgcCaptureBackend(WgcCaptureTarget.ForWindow(app.MainWindowHandle)),
                encoder,
                clock,
                new CaptureSessionOptions(dir, Fps: 30)))
            {
                var first = await session.StartAndWaitFirstFrameAsync();
                clock.Start(first.QpcTimestamp);
                await Task.Delay(1000);
                await session.StopAsync();

                Assert.Equal(bounds.Width, first.Width);
                Assert.Equal(bounds.Height, first.Height);
                Assert.InRange(encoder.FramesWritten, 25, 40);
                Assert.Equal(0, session.DroppedFrames);
                Assert.Null(session.Fault);
                var info = session.Describe()!;
                Assert.Equal("window", info.Kind);
                Assert.NotNull(info.Monitor);
            }

            // Real content, not a black or uniform frame.
            var pixels = encoder.Frames[^1];
            var distinct = new HashSet<int>();
            for (var i = 0; i < pixels.Length; i += 4 * 97) distinct.Add(pixels[i] | pixels[i + 1] << 8 | pixels[i + 2] << 16);
            Assert.True(distinct.Count > 8, $"only {distinct.Count} distinct colours: is the capture blank?");
            if (Environment.GetEnvironmentVariable("STAGECRAFT_CAPTURE_DUMP") is { Length: > 0 } dump)
            {
                PreflightSnapshot.SavePng(new RawBgraFrame(0, bounds.Width, bounds.Height, pixels), dump);
            }
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
        finally
        {
            if (!app.HasExited)
            {
                app.CloseMainWindow();
                if (!app.WaitForExit(3000)) app.Kill();
            }
        }
    }
}
