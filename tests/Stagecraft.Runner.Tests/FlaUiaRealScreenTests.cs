using System.Diagnostics;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Resolution;
using Stagecraft.Timeline;
using Xunit;

/// <summary>
/// Opt-in (Category=RealScreen): opens our own TargetApp and queries it through FlaUI. It reads UI Automation only:
/// it never moves the mouse or presses keys, and it only closes the process it started.
/// </summary>
public class FlaUiaRealScreenTests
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
    public async Task Query_backend_resolves_a_named_button_without_snapshotting_the_tree()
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
            await Task.Delay(800);

            using var uia = new FlaUiaBackend();
            var roots = uia.GetSearchRoots(app.MainWindowHandle);
            Assert.NotEmpty(roots);
            Assert.Equal(app.Id, roots[0].ProcessId);

            var found = uia.FindAll(roots[0], childrenOnly: false, new UiaQuery(["Button"], "Merge Into"));
            var merge = Assert.Single(found);
            Assert.Equal("Merge Into", merge.Name);
            Assert.False(string.IsNullOrEmpty(merge.RuntimeId));
            Assert.True(merge.Bounds.Width > 0);
            Assert.True(uia.BelongsToWindow(merge, app.MainWindowHandle));

            var clock = new QpcTakeClock();
            clock.Start();
            var ctx = new ResolveContext("s1", "TargetApp", 2.0, roots[0].Bounds, 96, new PixelPoint(0, 0),
                new Dictionary<string, Stagecraft.Lang.Checking.MarkerDecl>(), _ => null, app.MainWindowHandle);
            var selector = new SimpleSelector("button", new ExactName(StringLiteral.Constant("Merge Into")), new Dictionary<string, NameMatch>(), null);
            var resolved = await new LiveTargetResolver(uia, clock).ResolveAsync(new SelectorTarget(selector), ctx);
            Assert.Equal(merge.Bounds, resolved.ScreenRect);

            var snapshot = uia.GetWindowRoot(app.MainWindowHandle);
            Assert.Contains(snapshot!.EnumerateDescendants(), n => n.IsSameElement(merge));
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
