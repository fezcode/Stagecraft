using Stagecraft.Studio.Workspace;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Xunit;

public sealed class StudioServicesTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "stagecraft-studio-svc-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void Run_arguments_use_the_ipc_protocol_and_pass_speed_only_to_rehearse()
    {
        Assert.Equal(["run", "a.stage", "--ipc"], RunService.Arguments(RunMode.Record, "a.stage", 2));
        Assert.Equal(["dry-run", "a.stage", "--ipc"], RunService.Arguments(RunMode.DryRun, "a.stage"));
        Assert.Equal(["rehearse", "a.stage", "--ipc", "--speed", "0.5"], RunService.Arguments(RunMode.Rehearse, "a.stage", 0.5));
        Assert.Equal(["rehearse", "a.stage", "--ipc"], RunService.Arguments(RunMode.Rehearse, "a.stage", 1));
        Assert.Equal(["run", "a.stage", "--ipc", "--out", @"C:\p\takes"], RunService.Arguments(RunMode.Record, "a.stage", 1, @"C:\p\takes"));
        Assert.Equal(["rehearse", "a.stage", "--ipc"], RunService.Arguments(RunMode.Rehearse, "a.stage", 1, @"C:\p\takes"));
    }

    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData(@"..\elsewhere")]
    [InlineData(@"C:\Windows")]
    public void A_takes_folder_outside_the_project_falls_back_to_takes(string configured)
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "stagecraft.json"), System.Text.Json.JsonSerializer.Serialize(new { takesDir = configured }));
        var project = StudioProject.Open(root);
        Assert.Equal(Path.Combine(Path.GetFullPath(root), "takes"), project.TakesDirectory);
    }

    [Fact]
    public void A_takes_folder_inside_the_project_is_used()
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "stagecraft.json"), """{"takesDir":"recordings"}""");
        Assert.Equal(Path.Combine(Path.GetFullPath(root), "recordings"), StudioProject.Open(root).TakesDirectory);
    }

    [Fact]
    public void A_failed_save_leaves_the_script_as_it_was()
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "a.stage");
        File.WriteAllText(path, "wait 1s\n");
        var doc = ScriptDocument.Load(path);
        doc.Text = "wait 2s\n";
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            Assert.ThrowsAny<UnauthorizedAccessException>(doc.Save);
            Assert.Equal("wait 1s\n", File.ReadAllText(path));
            Assert.True(doc.IsDirty);
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path + ".saving");
        }
    }

    [Fact]
    public void Protocol_lines_parse_and_other_output_becomes_text()
    {
        var step = RunService.Parse("""{"type":"step","phase":"begin","id":"s3","line":12,"col":3,"t":1.25}""");
        Assert.Equal("step", step.Kind);
        Assert.Equal(12, step.Int("line"));
        Assert.Equal(1.25, step.Number("t"));
        Assert.Equal("begin", step.String("phase"));

        var text = RunService.Parse("Resolving targets…");
        Assert.Equal("output", text.Kind);
        Assert.Equal("Resolving targets…", text.String("text"));
        Assert.Equal("output", RunService.Parse("{ not json").Kind);
    }

    [Fact]
    public void Render_jobs_ask_for_json_progress_and_name_the_output_after_take_and_preset()
    {
        var project = StudioProject.CreateNew(root, ScriptTemplates.ReadmeGif, "demo.stage");
        var take = new TakeItem(Path.Combine(root, "takes", "t1"), "t1", TakeStatus.Complete, 3, DateTime.UtcNow, "demo.stage", 90);
        var output = RenderQueue.OutputPathFor(project, take, "minimal", "gif");
        Assert.Equal(Path.Combine(root, "out", "t1-minimal.gif"), output);

        var queue = new RenderQueue(() => null);
        var job = queue.Enqueue(take, "minimal", "gif", output);
        Assert.Equal(["render", take.Directory, "--preset", "minimal", "--format", "gif", "--out", output, "--progress", "json"], RenderQueue.Arguments(job));
        SpinWait.SpinUntil(() => job.State == RenderJobState.Failed, TimeSpan.FromSeconds(5));
        Assert.Equal(RenderJobState.Failed, job.State); // no CLI to run: the job fails with a reason instead of hanging
        Assert.Contains("stagecraft.exe", job.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_cli_is_found_beside_the_studio_or_in_the_checkouts_build_output()
    {
        var beside = Path.Combine(root, "installed");
        Directory.CreateDirectory(beside);
        File.WriteAllText(Path.Combine(beside, "stagecraft.exe"), "");
        Assert.Equal(Path.Combine(beside, "stagecraft.exe"), Tools.FindStagecraft(beside));

        var studioBin = Path.Combine(root, "repo", "src", "Stagecraft.Studio", "bin", "Debug", "net10.0");
        var cliBin = Path.Combine(root, "repo", "src", "Stagecraft.Cli", "bin", "Debug", "net10.0");
        Directory.CreateDirectory(studioBin);
        Directory.CreateDirectory(cliBin);
        File.WriteAllText(Path.Combine(root, "repo", "Stagecraft.sln"), "");
        File.WriteAllText(Path.Combine(cliBin, "stagecraft.exe"), "");
        Assert.Equal(Path.Combine(cliBin, "stagecraft.exe"), Tools.FindStagecraft(studioBin));

        Assert.Null(Tools.FindStagecraft(Path.Combine(root, "installed-nothing")));
    }

    [Fact]
    public void Timeline_from_a_plan_has_scenes_actions_and_effects_with_their_lines()
    {
        var snapshot = ScriptAnalysis.Analyze("x.stage", ScriptTemplates.FeatureDemo.Text);
        var model = TimelineModel.FromPlan(snapshot.Plan);

        Assert.False(model.Measured);
        Assert.Contains(model.Blocks, b => b.Track == TimelineTrack.Scenes);
        Assert.Contains(model.Blocks, b => b.Track == TimelineTrack.Actions);
        Assert.Contains(model.Blocks, b => b.Track == TimelineTrack.Effects);
        Assert.All(model.Blocks, b => Assert.True(b.Line > 0 && b.End >= b.Start));
        Assert.True(model.Duration > 0);
    }

    [Fact]
    public void Timeline_from_a_take_uses_the_recorded_times_and_source_lines()
    {
        TakeEvent[] events =
        [
            new TakeBeginEvent { T = 0, Canvas = [1280, 720], Fps = 30 },
            new SceneBeginEvent { T = 0, Src = "4:1", Name = "Intro", Index = 0 },
            new StepBeginEvent { T = 0.5, Step = "s1", Src = "5:3", Verb = "click" },
            new PointerDownEvent { T = 0.8, Step = "s1", Src = "5:3", Button = "left", X = 1, Y = 1, Sx = 1, Sy = 1 },
            new StepEndEvent { T = 1.1, Step = "s1", Src = "5:3", Verb = "click", Status = "ok" },
            new DirectiveEvent { T = 0.5, Src = "6:3", Name = "zoom", Duration = 1.5 },
            new SceneEndEvent { T = 2, Name = "Intro", Index = 0 },
            new TakeEndEvent { T = 2.5, Status = TakeStatus.Complete },
        ];
        var model = TimelineModel.FromEvents(events);

        Assert.True(model.Measured);
        Assert.Equal(2.5, model.Duration);
        Assert.Equal(new TimelineBlock(TimelineTrack.Scenes, "Intro", 0, 2, 4), model.Blocks.Single(b => b.Track == TimelineTrack.Scenes));
        Assert.Equal(new TimelineBlock(TimelineTrack.Actions, "click", 0.5, 1.1, 5), model.Blocks.Single(b => b.Track == TimelineTrack.Actions));
        Assert.Equal(new TimelineBlock(TimelineTrack.Effects, "zoom", 0.5, 2.0, 6), model.Blocks.Single(b => b.Track == TimelineTrack.Effects));
        Assert.Equal(0.8, model.Blocks.Single(b => b.Track == TimelineTrack.Input).Start);

        Assert.Equal(5, model.ActionAt(0.9)?.Line);
        Assert.Equal(6, model.Hit(TimelineTrack.Effects, 1.9, 0.01)?.Line);
        Assert.Equal(TimelineTrack.Input, model.Hit(TimelineTrack.Input, 0.82, 0.05)?.Track);
        Assert.Null(model.Hit(TimelineTrack.Input, 1.5, 0.05));
    }

    [Fact]
    public async Task The_real_cli_speaks_the_protocol_for_a_script_that_does_not_check()
    {
        // A script error ends the run before anything launches, so no input is driven and no window opens.
        var cli = Tools.FindStagecraft();
        if (cli is null) Assert.Skip("stagecraft.exe has not been built in this checkout.");
        Directory.CreateDirectory(root);
        var script = Path.Combine(root, "broken.stage");
        File.WriteAllText(script, "wiat 1s\n");
        using var runs = new RunService();
        var messages = new List<RunMessage>();
        var exited = new TaskCompletionSource<int>();
        runs.Message += m => { lock (messages) messages.Add(m); };
        runs.Exited += code => exited.TrySetResult(code);

        runs.Start(cli, RunMode.DryRun, script, root);
        var code = await exited.Task.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.Equal(1, code);
        lock (messages)
        {
            var protocol = messages.Where(m => m.Kind != "output").ToList();
            Assert.Equal("hello", protocol.First().Kind);
            var done = Assert.Single(protocol, m => m.Kind == "done");
            Assert.Equal(1, done.Int("exitCode"));
            Assert.Contains("broken.stage", done.String("message") ?? "", StringComparison.Ordinal);
        }
    }
}
