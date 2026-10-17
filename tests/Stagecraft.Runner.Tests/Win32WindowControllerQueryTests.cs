using Stagecraft.Lang.Semantics;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;
using Stagecraft.Runner.Win32;
using Stagecraft.Timeline;
using Xunit;

namespace Stagecraft.Runner.Tests;

public class Win32WindowControllerQueryTests
{
    sealed class Interop : IWindowInterop
    {
        public List<TopLevelWindowRecord> Windows { get; } = [];
        public List<MonitorDescriptor> Monitors { get; } =
        [
            new(1, @"\\.\DISPLAY1", IsPrimary: true, new PixelRect(0, 0, 2560, 1440), new PixelRect(0, 0, 2560, 1392), 96),
            new(2, @"\\.\DISPLAY2", IsPrimary: false, new PixelRect(2560, 0, 1920, 1080), new PixelRect(2560, 0, 1920, 1040), 120),
        ];
        public nint ForegroundHwnd { get; set; }

        public IReadOnlyList<TopLevelWindowRecord> EnumTopLevelWindows() => [.. Windows];
        public IReadOnlyList<MonitorDescriptor> GetMonitors() => [.. Monitors];
        public int StartProcess(string exePath, string? arguments, string? workingDirectory, IReadOnlyDictionary<string, string> env) => 1;
        public IReadOnlySet<int> GetProcessTreePids(int rootPid) => new HashSet<int> { rootPid };
        public bool IsCurrentProcessElevated() => false;
        public bool IsProcessElevated(int pid) => false;
        public PixelRect GetWindowRect(nint hwnd) => Windows.First(w => w.Hwnd == hwnd).ExtendedBounds;
        public PixelRect GetExtendedFrameBounds(nint hwnd) => Windows.First(w => w.Hwnd == hwnd).ExtendedBounds;
        public int GetWindowDpi(nint hwnd) => 96;
        public bool IsMinimized(nint hwnd) => false;
        public bool IsMaximized(nint hwnd) => false;
        public void ShowWindow(nint hwnd, WindowShowCommand command) { }
        public void SetWindowPos(nint hwnd, PixelRect outerWindowRect)
        {
            var i = Windows.FindIndex(w => w.Hwnd == hwnd);
            Windows[i] = Windows[i] with { ExtendedBounds = outerWindowRect };
        }
        public nint GetForegroundWindow() => ForegroundHwnd;
        public bool TryForceForeground(nint hwnd) => false;
        public void PostCloseMessage(nint hwnd) { }
        public bool WaitForProcessExit(int pid, int timeoutMs) => true;
        public void KillProcessTree(int pid) { }
    }

    static async Task<(Win32WindowController Controller, Interop Api)> AttachedAsync()
    {
        var api = new Interop();
        api.Windows.Add(new TopLevelWindowRecord(0x10, "clockt", "Win", "clockt.exe", null, null, 7, new PixelRect(0, 0, 800, 600), 96));
        api.Windows.Add(new TopLevelWindowRecord(0x20, "Merge workspaces", "Dlg", "clockt.exe", null, null, 7, new PixelRect(10, 10, 300, 200), 96));
        api.Windows.Add(new TopLevelWindowRecord(0x30, "", "Tray", "explorer.exe", null, null, 9, new PixelRect(0, 0, 1, 1), 96));
        var clock = new FakeClock();
        clock.Start();
        var controller = new Win32WindowController(api, clock);
        var script = Win32TestScripts.Parse("target \"clockt\" {\n  attach\n  window title = \"clockt\"\n}\n");
        await controller.LaunchOrAttachAsync(script.Targets[0], _ => null);
        return (controller, api);
    }

    [Fact]
    public async Task Lists_the_titles_of_visible_top_level_windows()
    {
        var (controller, _) = await AttachedAsync();
        Assert.Equal(["clockt", "Merge workspaces"], controller.GetTopLevelWindowTitles());
    }

    [Fact]
    public async Task Knows_whether_the_target_is_the_foreground_window()
    {
        var (controller, api) = await AttachedAsync();
        api.ForegroundHwnd = 0x20;
        Assert.False(controller.IsForeground("clockt"));
        api.ForegroundHwnd = 0x10;
        Assert.True(controller.IsForeground("clockt"));
        Assert.False(controller.IsForeground("unknown"));
    }

    [Theory]
    [InlineData(3, null)]
    [InlineData(null, @"\\.\DISPLAY9")]
    public async Task Placing_on_a_monitor_that_does_not_exist_is_STG2109_not_a_silent_fallback(int? index, string? device)
    {
        var (controller, api) = await AttachedAsync();
        var ex = await Assert.ThrowsAsync<RunnerException>(() =>
            controller.PlaceAsync("clockt", new MonitorRef(index, false, device), new WindowPointTarget(new Coord(0, CoordUnit.Px), new Coord(0, CoordUnit.Px)), null));
        Assert.Equal("STG2109", ex.Code);
        Assert.Contains(@"\\.\DISPLAY2", ex.Message);
        Assert.Equal(new PixelRect(0, 0, 800, 600), api.Windows[0].ExtendedBounds);
    }

    [Fact]
    public void Process_metadata_is_loaded_once_per_process_instance()
    {
        var loads = 0;
        long started = 100;
        var cache = new ProcessMetadataCache(
            pid => started,
            pid =>
            {
                loads++;
                return new ProcessMetadata($"p{pid}.exe", $@"C:\p{pid}.exe", "1.0");
            });

        for (var i = 0; i < 20; i++) Assert.Equal("p7.exe", cache.Get(7).ProcessName);
        Assert.Equal(1, loads);

        started = 200; // the pid was reused by a new process
        Assert.Equal("p7.exe", cache.Get(7).ProcessName);
        Assert.Equal(2, loads);

        cache.Prune([]);
        _ = cache.Get(7);
        Assert.Equal(3, loads);
    }
}
