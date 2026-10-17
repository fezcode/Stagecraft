using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Text;
using Stagecraft.Studio.Workspace;
using Xunit;

public sealed class WorkspaceTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "stagecraft-studio-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void New_project_has_config_gitignore_folders_and_a_script_from_the_template()
    {
        var project = StudioProject.CreateNew(root, ScriptTemplates.FeatureDemo, "demo.stage");

        Assert.True(File.Exists(Path.Combine(root, "stagecraft.json")));
        Assert.Equal("takes/\nout/\nrender-cache/\n", File.ReadAllText(Path.Combine(root, ".gitignore")));
        Assert.True(Directory.Exists(Path.Combine(root, "takes")));
        Assert.Equal([Path.Combine(root, "demo.stage")], project.Scripts());
    }

    [Theory]
    [InlineData("feature-demo")]
    [InlineData("before-after")]
    [InlineData("readme-gif")]
    public void Every_template_checks_clean(string id)
    {
        var template = ScriptTemplates.All.Single(t => t.Id == id);
        var result = StageChecker.Check(Stagecraft.Lang.Syntax.StageParser.Parse(template.Text, "t.stage"), new InMemoryFileSystem(new Dictionary<string, string>()));
        Assert.False(result.HasErrors, string.Join("\n", result.Diagnostics.Select(d => d.Format())));
    }

    [Fact]
    public void Opening_a_folder_without_config_uses_defaults_and_does_not_write()
    {
        Directory.CreateDirectory(root);
        var project = StudioProject.Open(root);
        Assert.Equal(Path.GetFileName(root), project.Config.Name);
        Assert.False(File.Exists(Path.Combine(root, "stagecraft.json")));
    }

    [Fact]
    public void Script_document_keeps_crlf_and_bom_when_saving()
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "a.stage");
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. "wait 1s\r\nwait 2s\r\n"u8.ToArray()]);

        var doc = ScriptDocument.Load(path);
        Assert.Equal("wait 1s\nwait 2s\n", doc.Text); // the editor works with \n
        Assert.False(doc.IsDirty);
        doc.Text = "wait 1s\nwait 3s\n";
        Assert.True(doc.IsDirty);
        doc.Save();

        Assert.Equal([0xEF, 0xBB, 0xBF, .. "wait 1s\r\nwait 3s\r\n"u8.ToArray()], File.ReadAllBytes(path));
        Assert.False(doc.IsDirty);
    }

    [Fact]
    public void Script_document_notices_changes_made_outside_the_studio()
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "a.stage");
        File.WriteAllText(path, "wait 1s\n");
        var doc = ScriptDocument.Load(path);
        Assert.False(doc.ChangedOnDisk());
        File.WriteAllText(path, "wait 9s\n");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(5));
        Assert.True(doc.ChangedOnDisk());
    }

    [Fact]
    public async Task Analysis_is_debounced_and_reports_only_the_latest_text()
    {
        var analysis = new ScriptAnalysis(TimeSpan.FromMilliseconds(80));
        var results = new List<AnalysisSnapshot>();
        analysis.Completed += s => { lock (results) results.Add(s); };

        analysis.Request("x.stage", "wait 1");
        analysis.Request("x.stage", "wait 1s\n");
        await Task.Delay(600);

        lock (results)
        {
            var snapshot = Assert.Single(results);
            Assert.DoesNotContain(snapshot.Diagnostics, d => d.Severity == Stagecraft.Lang.Diagnostics.Severity.Error);
            Assert.Equal("wait 1s\n", snapshot.Text);
        }
    }

    [Fact]
    public void Analysis_builds_an_outline_of_scenes_and_statements()
    {
        var snapshot = ScriptAnalysis.Analyze("x.stage", "target \"a\" { attach }\nscene \"Intro\" {\n  wait 1s\n  click (1, 1)\n}\n");
        var scene = Assert.Single(snapshot.Outline);
        Assert.Equal("Intro", scene.Title);
        Assert.Equal(2, scene.Line);
        Assert.Equal(["wait 1s", "click (1, 1)"], scene.Children.Select(c => c.Title));
    }

    [Fact]
    public void Settings_round_trip_and_survive_a_corrupt_file()
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "studio.json");
        var settings = new StudioSettings { FfmpegPath = @"C:\ffmpeg\ffmpeg.exe" };
        settings.Remember(root);
        settings.Save(path);
        var loaded = StudioSettings.Load(path);
        Assert.Equal(@"C:\ffmpeg\ffmpeg.exe", loaded.FfmpegPath);
        Assert.Equal([Path.GetFullPath(root)], loaded.RecentProjects);

        File.WriteAllText(path, "{ not json");
        Assert.Empty(StudioSettings.Load(path).RecentProjects);
    }

    [Fact]
    public void Takes_are_listed_newest_first_and_broken_folders_are_skipped()
    {
        var project = StudioProject.CreateNew(root, ScriptTemplates.ReadmeGif, "demo.stage");
        WriteTake("2026-10-17_10-00-00_demo", "complete", 12.5);
        WriteTake("2026-10-18_09-00-00_demo", "failed", 3);
        Directory.CreateDirectory(Path.Combine(root, "takes", "not-a-take"));

        var takes = project.Takes();

        Assert.Equal(["2026-10-18_09-00-00_demo", "2026-10-17_10-00-00_demo"], takes.Select(t => t.Name));
        Assert.Equal(Stagecraft.Timeline.TakeStatus.Failed, takes[0].Status);
    }

    void WriteTake(string name, string status, double duration)
    {
        var dir = Path.Combine(root, "takes", name);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "take.json"), $$"""
            {"format":"stagecraft.take/1","stagecraftVersion":"0.1.0","createdUtc":"2026-10-17T10:00:00Z","status":"{{status}}",
             "script":{"path":"demo.stage","sha256":"x","copy":"script.stage"},"clock":{"kind":"qpc","frequency":10000000,"t0Qpc":0},
             "duration":{{duration.ToString(System.Globalization.CultureInfo.InvariantCulture)}},"seed":42,"warnings":[]}
            """);
    }
}
