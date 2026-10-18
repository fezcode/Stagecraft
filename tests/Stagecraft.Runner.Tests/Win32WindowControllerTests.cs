using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;
using Stagecraft.Runner.Win32;
using Stagecraft.Timeline;
using Xunit;

namespace Stagecraft.Runner.Tests;

public class Win32WindowControllerTests
{
    sealed class FakeWindowInterop : IWindowInterop
    {
        public List<TopLevelWindowRecord> Windows { get; } = [];
        public List<MonitorDescriptor> Monitors { get; } =
        [
            new(1, @"\\.\DISPLAY1", IsPrimary: true, new PixelRect(0, 0, 2560, 1440), new PixelRect(0, 0, 2560, 1392), 96),
            new(2, @"\\.\DISPLAY2", IsPrimary: false, new PixelRect(2560, 0, 1920, 1080), new PixelRect(2560, 0, 1920, 1040), 120),
        ];

        public Dictionary<int, HashSet<int>> ProcessTrees { get; } = [];
        public HashSet<int> ElevatedPids { get; } = [];
        public bool CurrentProcessElevated { get; set; }
        public nint ForegroundHwnd { get; set; }
        public bool RefuseForeground { get; set; }
        public PixelMargins DwmShadowMargins { get; set; } = new(Left: 7, Top: 0, Right: 7, Bottom: 7);
        public List<string> Calls { get; } = [];
        public (string Exe, string? Args, string? Cwd, IReadOnlyDictionary<string, string>? Env)? LastLaunch { get; private set; }
        public int NextLaunchedPid { get; set; } = 5000;

        public IReadOnlyList<TopLevelWindowRecord> EnumTopLevelWindows() => [.. Windows];
        public IReadOnlyList<MonitorDescriptor> GetMonitors() => [.. Monitors];

        public int StartProcess(string exePath, string? arguments, string? workingDirectory, IReadOnlyDictionary<string, string> env)
        {
            LastLaunch = (exePath, arguments, workingDirectory, env);
            Calls.Add($"start:{exePath}");
            return NextLaunchedPid;
        }

        public IReadOnlySet<int> GetProcessTreePids(int rootPid) =>
            ProcessTrees.TryGetValue(rootPid, out var set) ? set : new HashSet<int> { rootPid };

        public bool IsCurrentProcessElevated() => CurrentProcessElevated;
        public bool IsProcessElevated(int pid) => ElevatedPids.Contains(pid);

        public PixelRect GetWindowRect(nint hwnd)
        {
            var w = Windows.First(x => x.Hwnd == hwnd);
            return new PixelRect(
                w.ExtendedBounds.X - DwmShadowMargins.Left,
                w.ExtendedBounds.Y - DwmShadowMargins.Top,
                w.ExtendedBounds.Width + DwmShadowMargins.Left + DwmShadowMargins.Right,
                w.ExtendedBounds.Height + DwmShadowMargins.Top + DwmShadowMargins.Bottom);
        }

        public PixelRect GetExtendedFrameBounds(nint hwnd) =>
            Windows.First(x => x.Hwnd == hwnd).ExtendedBounds;

        public int GetWindowDpi(nint hwnd) =>
            Windows.FirstOrDefault(x => x.Hwnd == hwnd)?.Dpi ?? 96;

        public bool IsMinimized(nint hwnd) =>
            Windows.FirstOrDefault(x => x.Hwnd == hwnd)?.Minimized ?? false;

        public bool IsMaximized(nint hwnd) =>
            Windows.FirstOrDefault(x => x.Hwnd == hwnd)?.Maximized ?? false;

        public void ShowWindow(nint hwnd, WindowShowCommand command)
        {
            Calls.Add($"show:{hwnd}:{command}");
            var idx = Windows.FindIndex(x => x.Hwnd == hwnd);
            if (idx >= 0 && command == WindowShowCommand.Restore)
            {
                Windows[idx] = Windows[idx] with { Minimized = false, Maximized = false };
            }
        }

        public void SetWindowPos(nint hwnd, PixelRect outerWindowRect)
        {
            Calls.Add($"pos:{hwnd}:{outerWindowRect.X},{outerWindowRect.Y},{outerWindowRect.Width}x{outerWindowRect.Height}");
            var idx = Windows.FindIndex(x => x.Hwnd == hwnd);
            if (idx >= 0)
            {
                var ext = new PixelRect(
                    outerWindowRect.X + DwmShadowMargins.Left,
                    outerWindowRect.Y + DwmShadowMargins.Top,
                    outerWindowRect.Width - DwmShadowMargins.Left - DwmShadowMargins.Right,
                    outerWindowRect.Height - DwmShadowMargins.Top - DwmShadowMargins.Bottom);
                Windows[idx] = Windows[idx] with { ExtendedBounds = ext };
            }
        }

        public nint GetForegroundWindow() => ForegroundHwnd;

        public bool TryForceForeground(nint hwnd)
        {
            Calls.Add($"focus:{hwnd}");
            if (RefuseForeground) return false;
            ForegroundHwnd = hwnd;
            return true;
        }

        public void PostCloseMessage(nint hwnd)
        {
            Calls.Add($"wm_close:{hwnd}");
        }

        public bool WaitForProcessExit(int pid, int timeoutMs)
        {
            Calls.Add($"wait_exit:{pid}");
            return false; // Simulate still running so launched process tree kill is exercised
        }

        public void KillProcessTree(int pid)
        {
            Calls.Add($"kill_tree:{pid}");
        }

        public (nint RootHwnd, int Pid) WindowOnTop { get; set; }

        public (nint RootHwnd, int Pid) RootWindowAtPoint(PixelPoint screenPoint) => WindowOnTop;

        public string? ProcessNameOf(int pid) => pid == 777 ? "ChatGPT" : null;
    }

    static BoundScript ParseScript(string text)
    {
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = text });
        var check = StageChecker.Check(StageParser.Parse(text, "demo.stage"), fs);
        Assert.False(check.HasErrors, string.Join("\n", check.Diagnostics));
        return check.Script;
    }

    [Fact]
    public async Task LaunchOrAttach_starts_process_with_interpolated_env_and_matches_descendant_pid()
    {
        var script = ParseScript("""
            target "clockt" {
              launch r"D:\Apps\clockt\clockt.exe" cwd r"D:\clockt-demo"
              env CLOCKT_HOME = "{take}/clockt-home"
              window title ~ "^clockt" process "clockt.exe"
            }
            """);

        var interop = new FakeWindowInterop { NextLaunchedPid = 5000 };
        interop.ProcessTrees[5000] = [5000, 5001];
        interop.Windows.Add(new TopLevelWindowRecord(
            Hwnd: 0x2001,
            Title: "clockt — main",
            ClassName: "AvaloniaWindow",
            ProcessName: "clockt.exe",
            ExePath: @"D:\Apps\clockt\clockt.exe",
            FileVersion: "0.5.27.0",
            Pid: 5001,
            ExtendedBounds: new PixelRect(100, 100, 1200, 800),
            Dpi: 96));

        var clock = new FakeClock();
        clock.Start();
        var controller = new Win32WindowController(interop, clock);

        var info = await controller.LaunchOrAttachAsync(
            script.Targets[0],
            v => v == "take" ? "C:/takes/take1" : null);

        Assert.Equal("0x2001", info.Hwnd);
        Assert.Equal(5001, info.Pid);
        Assert.Equal("C:/takes/take1/clockt-home", interop.LastLaunch?.Env?["CLOCKT_HOME"]);
    }

    [Fact]
    public async Task Hit_test_tells_the_targets_windows_from_other_programs()
    {
        var script = ParseScript("""
            target "clockt" {
              launch r"D:\Apps\clockt\clockt.exe"
              window title ~ "^clockt" process "clockt.exe"
            }
            """);
        var interop = new FakeWindowInterop { NextLaunchedPid = 5000 };
        interop.ProcessTrees[5000] = [5000, 5001, 5002];
        interop.Windows.Add(new TopLevelWindowRecord(0x2001, "clockt", "AvaloniaWindow", "clockt.exe", null, null, 5001, new PixelRect(100, 100, 800, 600), 96));
        var clock = new FakeClock();
        clock.Start();
        var controller = new Win32WindowController(interop, clock);
        var point = new PixelPoint(300, 300);

        Assert.False(controller.HitTest(point).Known); // no targets yet: nothing to protect
        await controller.LaunchOrAttachAsync(script.Targets[0], _ => null);

        interop.WindowOnTop = (0x2001, 5001);
        Assert.Equal("clockt", controller.HitTest(point).Target);
        interop.WindowOnTop = (0x3003, 5002); // a popup of a child process it launched
        Assert.Equal("clockt", controller.HitTest(point).Target);
        interop.WindowOnTop = (0x9009, 777);
        Assert.Equal(new Stagecraft.Runner.Abstractions.PointerHit(true, null, "ChatGPT"), controller.HitTest(point));
        interop.WindowOnTop = (0, 0);
        Assert.False(controller.HitTest(point).Known);
    }

    [Fact]
    public async Task Attach_fails_with_STG2105_on_ambiguous_windows_and_STG2104_when_none_found()
    {
        var script = ParseScript("""
            target "clockt" {
              attach
              window title ~ "clockt"
            }
            """);

        var clock = new FakeClock();
        clock.Start();
        var interop = new FakeWindowInterop();
        var controller = new Win32WindowController(interop, clock);

        var notFound = await Assert.ThrowsAsync<RunnerException>(() =>
            controller.LaunchOrAttachAsync(script.Targets[0], _ => null));
        Assert.Equal("STG2104", notFound.Code);

        interop.Windows.Add(new TopLevelWindowRecord(0x101, "clockt - 1", "Win", "clockt.exe", null, null, 10, new PixelRect(0, 0, 800, 600), 96));
        interop.Windows.Add(new TopLevelWindowRecord(0x102, "clockt - 2", "Win", "clockt.exe", null, null, 11, new PixelRect(0, 0, 800, 600), 96));

        var ambiguous = await Assert.ThrowsAsync<RunnerException>(() =>
            controller.LaunchOrAttachAsync(script.Targets[0], _ => null));
        Assert.Equal("STG2105", ambiguous.Code);
        Assert.Contains("clockt - 1", ambiguous.Message);
        Assert.Contains("clockt - 2", ambiguous.Message);
    }

    [Fact]
    public async Task LaunchOrAttach_detects_UIPI_when_target_is_elevated_and_stagecraft_is_not()
    {
        var script = ParseScript("""
            target "adminApp" {
              attach
              window title = "Admin Tool"
            }
            """);

        var clock = new FakeClock();
        clock.Start();
        var interop = new FakeWindowInterop { CurrentProcessElevated = false };
        interop.ElevatedPids.Add(999);
        interop.Windows.Add(new TopLevelWindowRecord(0x301, "Admin Tool", "Win", "admin.exe", null, null, 999, new PixelRect(0, 0, 800, 600), 96));

        var controller = new Win32WindowController(interop, clock);
        var ex = await Assert.ThrowsAsync<RunnerException>(() =>
            controller.LaunchOrAttachAsync(script.Targets[0], _ => null));
        Assert.Equal("STG2204", ex.Code);
        Assert.Contains("elevated", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PlaceAsync_compensates_for_dwm_shadow_margins_and_restores_maximized_window()
    {
        var script = ParseScript("""
            target "clockt" {
              attach
              window title = "clockt"
              place on monitor 2 at (240, 120) size 1600x960
            }
            """);

        var clock = new FakeClock();
        clock.Start();
        var interop = new FakeWindowInterop();
        interop.Windows.Add(new TopLevelWindowRecord(
            Hwnd: 0x401,
            Title: "clockt",
            ClassName: "Win",
            ProcessName: "clockt.exe",
            ExePath: null,
            FileVersion: null,
            Pid: 42,
            ExtendedBounds: new PixelRect(0, 0, 1000, 700),
            Dpi: 120,
            Minimized: false,
            Maximized: true));

        var controller = new Win32WindowController(interop, clock);
        await controller.LaunchOrAttachAsync(script.Targets[0], _ => null);

        var place = script.Targets[0].Place!;
        var resultingBounds = await controller.PlaceAsync("clockt", place.Monitor, place.At, place.Size);

        // Monitor 2 work area starts at (2560, 0); + (240, 120) = (2800, 120), size 1600x960
        Assert.Equal(new PixelRect(2800, 120, 1600, 960), resultingBounds);
        Assert.Contains("show:1025:Restore", interop.Calls);
        // SetWindowPos was passed outer rect: X = 2800 - 7 = 2793, Y = 120, W = 1600 + 14 = 1614, H = 960 + 7 = 967
        Assert.Contains("pos:1025:2793,120,1614x967", interop.Calls);
    }

    [Fact]
    public async Task FocusAsync_throws_STG2203_when_foreground_lock_refuses_activation()
    {
        var script = ParseScript("""
            target "clockt" {
              attach
              window title = "clockt"
            }
            """);

        var clock = new FakeClock();
        clock.Start();
        var interop = new FakeWindowInterop { RefuseForeground = true };
        interop.Windows.Add(new TopLevelWindowRecord(0x501, "clockt", "Win", "clockt.exe", null, null, 50, new PixelRect(0, 0, 800, 600), 96));

        var controller = new Win32WindowController(interop, clock);
        await controller.LaunchOrAttachAsync(script.Targets[0], _ => null);

        var ex = await Assert.ThrowsAsync<RunnerException>(() => controller.FocusAsync("clockt"));
        Assert.Equal("STG2203", ex.Code);
        Assert.Contains("foreground lock", ex.Message);
    }

    [Fact]
    public async Task CloseAsync_kills_launched_process_tree_but_never_kills_attached_process()
    {
        var script = ParseScript("""
            target "launchedApp" {
              launch "app1.exe"
              window title = "App 1"
            }
            target "attachedApp" {
              attach
              window title = "App 2"
            }
            """);

        var clock = new FakeClock();
        clock.Start();
        var interop = new FakeWindowInterop { NextLaunchedPid = 700 };
        interop.Windows.Add(new TopLevelWindowRecord(0x701, "App 1", "Win", "app1.exe", "app1.exe", null, 700, new PixelRect(0, 0, 800, 600), 96));
        interop.Windows.Add(new TopLevelWindowRecord(0x702, "App 2", "Win", "app2.exe", "app2.exe", null, 800, new PixelRect(0, 0, 800, 600), 96));

        var controller = new Win32WindowController(interop, clock);
        await controller.LaunchOrAttachAsync(script.Targets[0], _ => null);
        await controller.LaunchOrAttachAsync(script.Targets[1], _ => null);

        await controller.CloseAsync("launchedApp", force: false);

        Assert.Contains("kill_tree:700", interop.Calls);
        Assert.DoesNotContain("kill_tree:800", interop.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Closing_an_attached_window_is_refused_and_touches_nothing(bool force)
    {
        var script = ParseScript("""
            target "attachedApp" {
              attach
              window title = "App 2"
            }
            """);
        var clock = new FakeClock();
        clock.Start();
        var interop = new FakeWindowInterop();
        interop.Windows.Add(new TopLevelWindowRecord(0x702, "App 2", "Win", "app2.exe", "app2.exe", null, 800, new PixelRect(0, 0, 800, 600), 96));
        var controller = new Win32WindowController(interop, clock);
        await controller.LaunchOrAttachAsync(script.Targets[0], _ => null);

        var ex = await Assert.ThrowsAsync<RunnerException>(() => controller.CloseAsync("attachedApp", force));

        Assert.Equal("STG2207", ex.Code);
        Assert.DoesNotContain(interop.Calls, c => c.StartsWith("wm_close", StringComparison.Ordinal) || c.StartsWith("kill_tree", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProcessShellRunner_executes_command_and_captures_stdout()
    {
        var runner = new ProcessShellRunner();
        var res = await runner.RunAsync("echo stagecraft-shell-ok", shell: "cmd", wait: true, timeoutSeconds: 5.0);
        Assert.Equal(0, res.ExitCode);
        Assert.Contains("stagecraft-shell-ok", res.StdOut);
    }
}
