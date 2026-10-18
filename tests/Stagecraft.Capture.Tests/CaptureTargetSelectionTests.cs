using Stagecraft.Capture.Wgc;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Text;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Timeline;
using Xunit;

/// <summary>Privacy: capture exactly what the script declares, and fail instead of guessing a desktop rectangle.</summary>
public class CaptureTargetSelectionTests
{
    static readonly DisplayMonitor[] Monitors =
    [
        new(1, 101, @"\\.\DISPLAY1", new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1040), 96, Primary: true),
        new(2, 102, @"\\.\DISPLAY2", new PixelRect(1920, 0, 2560, 1440), new PixelRect(1920, 0, 2560, 1400), 144, Primary: false),
    ];

    static readonly WindowStateInfo Window = new("app", "0x1F0A2C", "App", "app.exe", null, null, 1, new PixelRect(100, 100, 800, 600), 96);

    static CaptureDecl Decl(CaptureKind kind, MonitorRef? monitor = null, WindowPointTarget? origin = null, (int, int)? size = null) =>
        new(kind, kind == CaptureKind.Window ? "app" : null, monitor, origin, size, default(SourceSpan));

    [Fact]
    public void Window_capture_targets_only_that_window()
    {
        var target = CaptureTargetSelection.Choose(Decl(CaptureKind.Window), Window, Monitors);
        Assert.Equal((nint)0x1F0A2C, target.Window);
        Assert.Null(target.Monitor);
    }

    [Fact]
    public void Default_capture_is_the_first_targets_window()
    {
        var target = CaptureTargetSelection.Choose(null, Window, Monitors);
        Assert.Equal((nint)0x1F0A2C, target.Window);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-handle")]
    public void A_window_capture_without_a_window_handle_fails_instead_of_grabbing_the_desktop(string? hwnd)
    {
        var window = Window with { Hwnd = hwnd! };
        var ex = Assert.Throws<RunnerException>(() => CaptureTargetSelection.Choose(Decl(CaptureKind.Window), window, Monitors));
        Assert.Equal("STG2403", ex.Code);
    }

    [Fact]
    public void Monitor_capture_uses_the_declared_monitor()
    {
        var target = CaptureTargetSelection.Choose(Decl(CaptureKind.Monitor, new MonitorRef(2, false, null)), Window, Monitors);
        Assert.Equal(0, target.Window);
        Assert.Equal(@"\\.\DISPLAY2", target.Monitor!.Device);
        Assert.Null(target.RegionOnMonitor);
    }

    [Fact]
    public void Monitor_primary_and_device_names_resolve()
    {
        Assert.Equal(1, CaptureTargetSelection.Choose(Decl(CaptureKind.Monitor, new MonitorRef(null, true, null)), Window, Monitors).Monitor!.Index);
        Assert.Equal(2, CaptureTargetSelection.Choose(Decl(CaptureKind.Monitor, new MonitorRef(null, false, @"\\.\DISPLAY2")), Window, Monitors).Monitor!.Index);
    }

    [Fact]
    public void A_missing_monitor_is_an_error_listing_what_is_connected()
    {
        var ex = Assert.Throws<RunnerException>(() => CaptureTargetSelection.Choose(Decl(CaptureKind.Monitor, new MonitorRef(3, false, null)), Window, Monitors));
        Assert.Equal("STG2404", ex.Code);
        Assert.Contains(@"\\.\DISPLAY2", ex.Message);
    }

    [Fact]
    public void Region_capture_crops_its_monitor_and_is_clamped_inside_it()
    {
        var origin = new WindowPointTarget(new Coord(100, CoordUnit.Px), new Coord(50, CoordUnit.Percent));
        var target = CaptureTargetSelection.Choose(Decl(CaptureKind.Region, new MonitorRef(2, false, null), origin, (4000, 300)), Window, Monitors);
        Assert.Equal(2, target.Monitor!.Index);
        Assert.Equal(new PixelRect(100, 720, 2460, 300), target.RegionOnMonitor);
    }
}
