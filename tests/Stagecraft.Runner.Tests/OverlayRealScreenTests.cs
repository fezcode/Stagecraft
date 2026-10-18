using Stagecraft.Runner.Win32;
using Stagecraft.Timeline;
using Xunit;

/// <summary>
/// Opt-in (Category=RealScreen): briefly shows click-through overlay windows. No input is injected and nothing is
/// captured.
/// </summary>
public class OverlayRealScreenTests
{
    [Fact]
    [Trait("Category", "RealScreen")]
    public async Task Overlay_windows_are_created_and_destroyed_on_the_overlay_thread()
    {
        using var thread = new OverlayThread();
        var hwnd = await thread.InvokeAsync(() =>
            OverlayWindows.CreateFrame(OverlayWindows.SolidClass(OverlayWindows.Violet), new PixelRect(200, 200, 300, 120), 3));
        Assert.NotEqual(0, hwnd);
        var bar = await thread.InvokeAsync(() => OverlayWindows.CreateBar(OverlayWindows.SolidClass(OverlayWindows.Cyan), new PixelRect(180, 180, 41, 2)));
        Assert.NotEqual(0, bar);
        await Task.Delay(150);
        await thread.InvokeAsync(() =>
        {
            OverlayWindows.Destroy(hwnd);
            OverlayWindows.Destroy(bar);
            return true;
        });

        using var overlay = new Win32HighlightOverlay();
        await overlay.HighlightAsync(new PixelRect(220, 220, 100, 40), "probe", 0.1);
    }
}
