using Stagecraft.Cli;
using Xunit;

/// <summary>The .stage scripts the RealScreen TargetApp tests run. Their syntax is checked by default test runs.</summary>
static class TargetAppScripts
{
    /// <summary>Launch our own TargetApp, place it, wait until it is ready, close it after; record only its window.</summary>
    static string TargetBlock(string exe, string extra = "") => $$"""
        target "app" {
          launch r"{{exe}}"
          window title = "Stagecraft TargetApp" process "Stagecraft.TargetApp.exe"
          place on monitor primary at (40, 40) size 960x640
          ready when ui[id="ReadyBanner"] visible timeout 15s
          close on finish
        {{extra}}
        }
        capture window "app"

        """;

    public static string Drag(string exe) => TargetBlock(exe) + """
        scene "drag" {
          drag from ui[id="DraggableChip"] to ui[id="DropZoneB"] 0.6s pause-after 300ms
          wait until ui[id="DropStatus"] text = "Dropped on Zone B" timeout 3s
          click ui[id="RunActionButton"]
          wait until ui[id="StatusText"] text = "Action executed" timeout 3s
          click ui[id="CommandInput"]
          type "hello"
        }
        """;

    public static string SyncProbe(string exe) => TargetBlock(exe) + """
        scene "sync" {
          wait 0.5s
          click ui[id="SyncPatch"]
          wait until ui[id="SyncFlipCount"] text = "1" timeout 2s
          wait 0.5s
        }
        """;

    public static string RoleOverrides(string exe) => TargetBlock(exe, """
          role pane = ui[type=Custom, id="pane:{name}"]
          part header of pane = ui[id="pane-header"]
        """) + """
        scene "roles" {
          hover pane:"worker".header 300ms
          hover pane:"web" 300ms
        }
        """;

    public static string PlaceOnly(string exe) => $$"""
        target "app" {
          launch r"{{exe}}"
          window title = "Stagecraft TargetApp"
          close on finish
        }
        """;
}

public class TargetAppScriptsTests
{
    [Theory]
    [InlineData("drag")]
    [InlineData("sync")]
    [InlineData("roles")]
    [InlineData("place")]
    public void RealScreen_scripts_check_clean(string which)
    {
        const string exe = @"C:\TargetApp\Stagecraft.TargetApp.exe";
        var text = which switch
        {
            "drag" => TargetAppScripts.Drag(exe),
            "sync" => TargetAppScripts.SyncProbe(exe),
            "roles" => TargetAppScripts.RoleOverrides(exe),
            _ => TargetAppScripts.PlaceOnly(exe),
        };
        var files = new MemoryScriptFiles();
        files.Files[Path.GetFullPath(which + ".stage")] = text;
        var stdout = new StringWriter();
        var code = CliApp.Run(["check", which + ".stage"], stdout, new StringWriter(), files);
        Assert.True(code == 0, stdout.ToString());
    }
}
