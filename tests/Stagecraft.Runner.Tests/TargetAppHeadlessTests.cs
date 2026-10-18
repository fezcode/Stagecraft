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
    public void TargetApp_exposes_automation_names_buttons_drop_zones_and_sync_patch()
    {
        var window = new MainWindow(slowReady: false);
        window.Show();

        Assert.Equal("Stagecraft TargetApp", window.Title);
        Assert.Equal("Run Action", AutomationProperties.GetName(window.ActionButton));
        Assert.Equal("Merge", AutomationProperties.GetName(window.MergeButton));
        Assert.Equal("SyncPatch", AutomationProperties.GetName(window.SyncPatch));
        Assert.True(window.ReadyBanner.IsVisible);

        window.ActionButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Assert.Equal("Action executed", window.StatusText.Text);

        window.CompleteDropOn("Zone A");
        Assert.Equal("Zone A", window.LastDropTarget);
        Assert.Equal("Dropped on Zone A", window.DropStatus.Text);

        window.Close();
    }
}
