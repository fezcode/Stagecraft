using Avalonia;
using Avalonia.Automation;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Stagecraft.TargetApp;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(TargetAppHeadlessTests.TestAppBuilder))]

public class TargetAppHeadlessTests
{
    public static class TestAppBuilder
    {
        public static AppBuilder BuildAvaloniaApp() =>
            AppBuilder.Configure<App>()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions
                {
                    UseHeadlessDrawing = true,
                });
    }

    [AvaloniaFact]
    public void TargetApp_exposes_automation_names_buttons_tabs_drop_zones_and_sync_patch()
    {
        var window = new MainWindow(slowReady: false);
        window.Show();

        Assert.Equal("Run Action", AutomationProperties.GetName(window.ActionButton));
        Assert.Equal("Merge Into", AutomationProperties.GetName(window.MergeButton));
        Assert.Equal("SyncPatch", AutomationProperties.GetName(window.SyncPatch));
        Assert.True(window.ReadyBanner.IsVisible);

        window.ActionButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Assert.Equal("Action executed", window.StatusText.Text);

        window.ActivateSyncPatch();
        Assert.True(window.IsSyncPatchActive);
        Assert.Equal("SyncPatch active", window.StatusText.Text);

        window.CompleteDropOn("Drop Middle");
        Assert.Equal("Drop Middle", window.LastDropTarget);
        Assert.Equal("Dropped on Drop Middle", window.StatusText.Text);

        window.Close();
    }
}
