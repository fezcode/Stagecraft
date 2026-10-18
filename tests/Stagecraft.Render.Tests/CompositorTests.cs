using System.Runtime.InteropServices;
using SkiaSharp;
using Stagecraft.Render.Compositor;
using Stagecraft.Render.Directives;
using Stagecraft.Render.Effects;
using Stagecraft.Render.Overlays;
using Stagecraft.Render.Tests.Support;
using Stagecraft.Render.Themes;
using Stagecraft.Render.Timing;
using Stagecraft.Render.VideoIo;
using Stagecraft.Timeline.Events;
using Xunit;

namespace Stagecraft.Render.Tests;

public class CompositorTests
{
    const int W = 480, H = 300;

    [Fact]
    public void Redaction_follows_a_moving_element_between_tracker_samples()
    {
        var take = SyntheticTake.Create("""
            target "app" { attach }
            scene "s" {
              redact pane:"secrets" style bar scene
              wait 2s
            }
            """, W, H);
        var region = Assert.Single(DirectiveReader.Read(take.Events).Regions);
        Assert.True(region.Track.SampleCount >= 15);
        var k = W / (double)FakeApp.DesignWidth;
        var bar = new SKColor(17, 19, 24);
        foreach (var t in new[] { 0.05, 0.37, 0.93, 1.51, 1.96 })
        {
            var (x, y, w, h) = FakeApp.SecretsAt(t);
            var truth = new SKRectI((int)Math.Floor(x * k), (int)Math.Floor(y * k), (int)Math.Ceiling((x + w) * k), (int)Math.Ceiling((y + h) * k));
            var covered = RedactionRenderer.CoveredRect(region, t, W, H);
            Assert.True(covered.X <= truth.Left && covered.Right >= truth.Right && covered.Y <= truth.Top && covered.Bottom >= truth.Bottom,
                $"t={t}: {covered} does not cover {truth}");

            using var surface = SKSurface.Create(new SKImageInfo(W, H, SKColorType.Bgra8888, SKAlphaType.Premul))!;
            using var footage = Image(take.Source.GetFrameAtIndex((int)(t * take.Source.Fps)));
            surface.Canvas.DrawImage(footage, 0, 0);
            RedactionRenderer.Apply(surface.Canvas, footage, [region], t);
            using var pixmap = surface.PeekPixels();
            for (var py = truth.Top + 1; py < truth.Bottom - 1; py += 3)
            {
                for (var px = truth.Left + 1; px < truth.Right - 1; px += 3) Assert.Equal(bar, pixmap.GetPixelColor(px, py));
            }
        }
    }

    [Theory]
    [InlineData("blur")]
    [InlineData("pixelate")]
    public void Blur_and_pixelate_change_only_the_region(string style)
    {
        var take = SyntheticTake.Create($$"""
            target "app" { attach }
            scene "s" {
              redact pane:"secrets" style {{style}} 1s
              wait 1s
            }
            """, W, H);
        var region = Assert.Single(DirectiveReader.Read(take.Events).Regions);
        var raw = take.Source.GetFrameAtIndex(10);
        using var image = Image(raw);
        using var surface = SKSurface.Create(new SKImageInfo(W, H, SKColorType.Bgra8888, SKAlphaType.Premul))!;
        surface.Canvas.DrawImage(image, 0, 0);
        RedactionRenderer.Apply(surface.Canvas, image, [region], 10 / take.Source.Fps);
        using var pixmap = surface.PeekPixels();
        var box = RedactionRenderer.CoveredRect(region, 10 / take.Source.Fps, W, H);
        int changed = 0, inside = 0, outsideChanged = 0;
        for (var y = 0; y < H; y += 2)
        {
            for (var x = 0; x < W; x += 2)
            {
                var (b, g, r, _) = raw.GetPixel(x, y);
                var now = pixmap.GetPixelColor(x, y);
                var diff = Math.Abs(now.Red - r) + Math.Abs(now.Green - g) + Math.Abs(now.Blue - b);
                if (box.Contains(x, y))
                {
                    inside++;
                    if (diff > 12) changed++;
                }
                else if (diff > 0)
                {
                    outsideChanged++;
                }
            }
        }
        Assert.Equal(0, outsideChanged);
        Assert.True(changed > inside / 4, $"{style}: only {changed} of {inside} pixels changed");
    }

    [Fact]
    public void Keycast_and_captions_never_overlap()
    {
        var take = SyntheticTake.Create("""
            target "app" { attach }
            scene "s" {
              keycast on style bar
              together {
                caption "a fairly long caption that must sit above the keycast bar" 3s
                type "hello world" 60ms/char
              }
            }
            """, W, H);
        var directives = DirectiveReader.Read(take.Events);
        var keycast = new KeycastTrack(new TakeIndex(take.Events), directives, new KeycastSettings());
        foreach (var t in new[] { 0.5, 0.9, 1.4 })
        {
            using var surface = SKSurface.Create(new SKImageInfo(1280, 720))!;
            var ctx = new ScreenContext
            {
                Canvas = surface.Canvas,
                Surface = surface,
                Width = 1280,
                Height = 720,
                Theme = RenderTheme.Resolve("midnight"),
                Preset = RenderPreset.Resolve("screen-studio"),
                FootageToCanvas = (x, y) => new SKPoint((float)x, (float)y),
            };
            KeycastRenderer.Draw(ctx, keycast, t);
            CaptionRenderer.Draw(ctx, directives.Captions, t);
            Assert.Equal(2, ctx.Occupied.Count);
            Assert.False(ctx.Occupied[0].IntersectsWith(ctx.Occupied[1]), $"overlap at {t}: {ctx.Occupied[0]} / {ctx.Occupied[1]}");
        }
    }

    [Fact]
    public async Task Rendering_is_a_pure_function_of_time_and_parallel_equals_sequential()
    {
        var take = SyntheticTake.Create("""
            target "app" { attach }
            scene "a" {
              click button:"Save"
              confetti 1s
              wait 1s
            }
            scene "b" { wait 1s }
            """, W, H, fps: 20);
        var settings = new RenderSettings { PresetName = "cinematic", Script = take.Info, Workers = 1 };
        var one = new FrameCompositor(take.Manifest, take.Events, take.Source, settings);
        Assert.Equal(one.RenderAtOutputTime(0.8).BgraPixels, one.RenderAtOutputTime(0.8).BgraPixels);

        var sequential = new InMemoryRenderVideoSink();
        var parallel = new InMemoryRenderVideoSink();
        var dir = TestFfmpeg.NewTempDir("pure");
        await one.RenderFullVideoAsync(sequential, dir, Path.Combine(dir, "a.mp4"), writePosterAndChapters: false);
        await new FrameCompositor(take.Manifest, take.Events, take.Source, settings with { Workers = 4 })
            .RenderFullVideoAsync(parallel, dir, Path.Combine(dir, "b.mp4"), writePosterAndChapters: false);
        Assert.Equal(sequential.FramesWritten, parallel.FramesWritten);
        for (var i = 0; i < sequential.FramesWritten; i++) Assert.True(sequential.Frames[i].BgraPixels.AsSpan().SequenceEqual(parallel.Frames[i].BgraPixels), $"frame {i}");
    }

    [Fact]
    public void Presets_and_themes_come_from_json_and_unknown_names_are_errors()
    {
        Assert.Equal(["cinematic", "docs-gif", "minimal", "presentation", "screen-studio"], RenderPreset.BuiltIn.Keys.Order());
        Assert.Equal(["daylight", "midnight", "mono", "phosphor", "sakura"], RenderTheme.BuiltIn.Keys.Order());
        var ex = Assert.Throws<RenderException>(() => RenderPreset.Resolve("screen-studoi"));
        Assert.Equal(RenderErrorKind.Settings, ex.Kind);
        Assert.Contains("screen-studio", ex.Message, StringComparison.Ordinal);
        Assert.Throws<RenderException>(() => RenderTheme.Load("nope"));

        var project = TestFfmpeg.NewTempDir("project");
        Directory.CreateDirectory(Path.Combine(project, "presets"));
        File.WriteAllText(Path.Combine(project, "presets", "mine.json"), """{ "name": "mine", "theme": "sakura", "frame": { "paddingPercent": 3 } }""");
        var mine = RenderPreset.Resolve("mine", [project]);
        Assert.Equal(("sakura", 3.0), (mine.Theme, mine.Frame.PaddingPercent));
    }

    [Fact]
    public void Script_header_preset_theme_overrides_and_canvas_are_applied()
    {
        var take = SyntheticTake.Create("""
            canvas 1280x720 fps 30
            use preset "minimal"
            theme "daylight"
            set theme.accent #ff0066
            target "app" { attach }
            scene "s" { wait 1s }
            """, W, H);
        var c = new FrameCompositor(take.Manifest, take.Events, take.Source, new RenderSettings { Script = take.Info });
        Assert.Equal(("minimal", "daylight", "#ff0066"), (c.Preset.Name, c.Theme.Name, c.Theme.Accent));
        Assert.Equal((1280, 720, 30.0), (c.CanvasWidth, c.CanvasHeight, c.Fps));
        var cli = new FrameCompositor(take.Manifest, take.Events, take.Source, new RenderSettings { Script = take.Info, PresetName = "docs-gif" });
        Assert.Equal("docs-gif", cli.Preset.Name); // --preset beats `use preset`
        Assert.Equal(960, cli.CanvasWidth);       // and docs-gif caps the width
        Assert.Equal(15, cli.Fps);
    }

    [Fact]
    public void The_render_canvas_keeps_the_footage_at_one_to_one_inside_the_padding()
    {
        var take = SyntheticTake.Create("""
            target "app" { attach }
            scene "s" { wait 1s }
            """, W, H);
        var c = new FrameCompositor(take.Manifest, take.Events, take.Source, new RenderSettings { Script = take.Info, KeepFootageScale = true });
        var layout = FrameLayout.Compute(c.CanvasWidth, c.CanvasHeight, W, H, c.Preset.Frame, null);
        Assert.InRange(layout.FitScale, 0.99, 1.01);
        var preview = new FrameCompositor(take.Manifest, take.Events, take.Source, new RenderSettings { Script = take.Info });
        Assert.Equal((W, H), (preview.CanvasWidth, preview.CanvasHeight));
    }

    static SKImage Image(RawCanvasFrame f)
    {
        var info = new SKImageInfo(f.Width, f.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var handle = GCHandle.Alloc(f.BgraPixels, GCHandleType.Pinned);
        try
        {
            using var pixmap = new SKPixmap(info, handle.AddrOfPinnedObject(), info.RowBytes);
            return SKImage.FromPixelCopy(pixmap);
        }
        finally
        {
            handle.Free();
        }
    }
}
