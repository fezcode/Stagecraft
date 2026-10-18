using Stagecraft.Capture.Ffmpeg;
using Stagecraft.Cli;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Semantics;
using Stagecraft.Render.Plain;
using Stagecraft.Render.VideoIo;
using Stagecraft.Runner.Win32;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Stagecraft.Timeline.Serialization;
using Xunit;
using Xunit.Abstractions;

/// <summary>
/// Opt-in end-to-end tests against <c>samples/TargetApp</c> on the real desktop (spec 02 §8). They are excluded by
/// <c>--filter "Category!=RealScreen"</c> and must be run deliberately, announced first, with hands off the mouse:
/// <c>dotnet test tests/Stagecraft.Cli.Tests --filter "Category=RealScreen&amp;FullyQualifiedName~TargetAppRealScreen"</c>.
/// Each test launches its own TargetApp and only closes what it launched (<c>close on finish</c>).
/// </summary>
public sealed class TargetAppRealScreenTests(ITestOutputHelper output) : IDisposable
{
    readonly string workDir = Directory.CreateTempSubdirectory("stagecraft-realscreen-").FullName;

    static string TargetAppExe()
    {
        var bin = Path.Combine(RepoPathsCli.Root, "samples", "TargetApp", "bin");
        var exe = Directory.Exists(bin)
            ? Directory.GetFiles(bin, "Stagecraft.TargetApp.exe", SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            : null;
        return exe ?? throw new InvalidOperationException("Build samples/TargetApp first.");
    }

    string WriteScript(string name, string body)
    {
        var path = Path.Combine(workDir, name);
        File.WriteAllText(path, body);
        return path;
    }

    int Cli(params string[] args)
    {
        output.WriteLine("NOTICE: this RealScreen test moves the real mouse and injects input into TargetApp.");
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        // TargetApp (launched by the run, inheriting this variable) logs what it received.
        var appLog = Path.Combine(workDir, "targetapp.log");
        Environment.SetEnvironmentVariable("STAGECRAFT_TARGETAPP_LOG", appLog);
        int code;
        try
        {
            code = CliApp.Run(args, stdout, stderr, new PhysicalScriptFiles());
        }
        finally
        {
            Environment.SetEnvironmentVariable("STAGECRAFT_TARGETAPP_LOG", null);
        }
        output.WriteLine(stdout.ToString());
        output.WriteLine(stderr.ToString());
        output.WriteLine("TargetApp received:");
        output.WriteLine(File.Exists(appLog) ? File.ReadAllText(appLog) : "(nothing logged)");
        // Where the runner resolved targets and pressed, in the take's own words (the folder is deleted afterwards).
        var takes = Path.Combine(workDir, "takes");
        if (Directory.Exists(takes))
        {
            foreach (var take in Directory.GetDirectories(takes))
            {
                foreach (var name in new[] { "run.log", "events.jsonl" })
                {
                    var file = Path.Combine(take, name);
                    if (!File.Exists(file)) continue;
                    output.WriteLine($"{name}:");
                    foreach (var line in File.ReadLines(file))
                    {
                        if (name == "run.log" || !line.Contains("\"pointer.move\"", StringComparison.Ordinal)) output.WriteLine("  " + line);
                    }
                }
                var manifest = Path.Combine(take, "take.json");
                if (File.Exists(manifest)) output.WriteLine("take.json: " + File.ReadAllText(manifest));
            }
        }
        return code;
    }

    [Fact]
    [Trait("Category", "RealScreen")]
    public void Real_drag_drops_the_chip_on_zone_B_and_the_app_reports_it()
    {
        var script = WriteScript("drag.stage", TargetAppScripts.Drag(TargetAppExe()));

        Assert.Equal(0, Cli("rehearse", script, "--yes"));
    }

    [Fact]
    [Trait("Category", "RealScreen")]
    public void Sync_probe_shows_video_and_events_on_one_clock()
    {
        var script = WriteScript("sync.stage", TargetAppScripts.SyncProbe(TargetAppExe()));
        var takes = Path.Combine(workDir, "takes");

        Assert.Equal(0, Cli("run", script, "--yes", "--out", takes, "--fps", "60"));

        var takeDir = Directory.GetDirectories(takes).Single();
        var manifest = TakeIo.ReadManifest(Path.Combine(takeDir, "take.json"));
        var events = EventLogReader.ReadFile(Path.Combine(takeDir, "events.jsonl"));
        Assert.Equal(TakeStatus.Complete, manifest.Status);
        Assert.DoesNotContain(events, e => e is CaptureDropEvent);

        var patch = events.OfType<TargetResolvedEvent>().Last(e => e.Element?.Id == "SyncPatch" || e.Selector.Contains("SyncPatch", StringComparison.Ordinal));
        Assert.NotNull(patch.Rect);
        var rect = new PixelRect(patch.Rect![0], patch.Rect[1], patch.Rect[2], patch.Rect[3]);

        var video = manifest.Video!;
        var ffmpeg = new FfmpegLocator().Locate();
        using var frames = new FfmpegVideoFrameSource(ffmpeg.ExePath, Path.Combine(takeDir, video.File), video.Width, video.Height, video.Fps, video.Frames);
        var probe = SyncProbeAnalyzer.VerifyClickPatchFlip(frames, events, rect);
        output.WriteLine($"pointer.down {probe.PointerDownTimeSeconds:0.000}s, patch changed at frame {probe.FirstChangedFrameIndex} ({probe.FirstChangedFrameTimeSeconds:0.000}s), delta {probe.DeltaSeconds * 1000:0.0} ms, allowed {probe.MaxAllowedDeltaSeconds * 1000:0.0} ms");
        // Split the delta: when TargetApp handled the press (its log carries the shared QPC clock) versus when the
        // flipped patch reached the video. A small first part means input and video share one clock.
        var appLog = Path.Combine(workDir, "targetapp.log");
        var pressLine = File.Exists(appLog) ? File.ReadLines(appLog).FirstOrDefault(l => l.Contains("window pressed", StringComparison.Ordinal)) : null;
        if (pressLine is not null && System.Text.RegularExpressions.Regex.Match(pressLine, @"qpc=(\d+)") is { Success: true } m)
        {
            var appT = (long.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) - manifest.Clock.T0Qpc) / (double)manifest.Clock.Frequency;
            var toApp = appT - probe.PointerDownTimeSeconds;
            var toVideo = probe.FirstChangedFrameTimeSeconds - appT;
            output.WriteLine($"press -> app handled it: {toApp * 1000:0.0} ms; app -> flip in video: {toVideo * 1000:0.0} ms");
            // Events are stamped right after SendInput, so the app sees the press shortly after its timestamp.
            Assert.InRange(toApp, 0, (1.0 / video.Fps) + 0.010);
            // The video shows the repaint after the app made it, within render tick + composition + rounding.
            Assert.InRange(toVideo, 0, 3.0 / video.Fps);
        }
        Assert.True(probe.Passed, $"sync probe failed: delta {probe.DeltaSeconds * 1000:0.0} ms > {probe.MaxAllowedDeltaSeconds * 1000:0.0} ms");
    }

    [Fact]
    [Trait("Category", "RealScreen")]
    public void Role_and_part_overrides_resolve_the_custom_pane_and_its_header()
    {
        var script = WriteScript("roles.stage", TargetAppScripts.RoleOverrides(TargetAppExe()));

        Assert.Equal(0, Cli("rehearse", script, "--yes"));
    }

    [Fact]
    [Trait("Category", "RealScreen")]
    public async Task Place_puts_the_window_on_the_chosen_monitor_work_area()
    {
        output.WriteLine("NOTICE: this RealScreen test opens TargetApp and moves its window (no mouse input).");
        var script = WriteScript("place.stage", TargetAppScripts.PlaceOnly(TargetAppExe()));
        var check = StageChecker.CheckFile(script, new PhysicalScriptFiles());
        Assert.False(check.HasErrors, string.Join("\n", check.Diagnostics.Select(d => d.Message)));
        var target = check.Script.Targets.Single();

        var interop = new Win32WindowInterop();
        var controller = new Win32WindowController(interop);
        var info = await controller.LaunchOrAttachAsync(target, _ => null);
        try
        {
            var monitor = interop.GetMonitors().Single(m => m.Index == 1);
            var placed = await controller.PlaceAsync(
                "app",
                new MonitorRef(1, false, null),
                new WindowPointTarget(new Coord(40, CoordUnit.Px), new Coord(30, CoordUnit.Px)),
                (900, 600));

            var hwnd = nint.Parse(info.Hwnd![2..], System.Globalization.NumberStyles.HexNumber);
            var actual = interop.GetExtendedFrameBounds(hwnd);
            output.WriteLine($"monitor 1 work area {monitor.WorkArea}, placed {placed}, actual {actual}");
            Assert.InRange(actual.X - (monitor.WorkArea.X + 40), -2, 2);
            Assert.InRange(actual.Y - (monitor.WorkArea.Y + 30), -2, 2);
            Assert.InRange(actual.Width - 900, -2, 2);
            Assert.InRange(actual.Height - 600, -2, 2);
        }
        finally
        {
            await controller.CloseAsync("app", force: false);
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(workDir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
