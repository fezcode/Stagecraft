using System.Globalization;
using Stagecraft.Render.Compositor;
using Stagecraft.Render.Tests.Support;
using Stagecraft.Render.VideoIo;
using Xunit;
using global::Stagecraft.Timeline.Events;

namespace Stagecraft.Render.Tests;

/// <summary>
/// Visual review aid, off by default: with <c>STAGECRAFT_SHOWCASE_DIR</c> set it writes stills of the showcase take for
/// every preset, and the take folder itself (for <c>stagecraft render</c>), into that directory.
/// </summary>
public class ShowcaseTests
{
    [Fact]
    public void Writes_showcase_stills_and_take_when_asked()
    {
        var dir = Environment.GetEnvironmentVariable("STAGECRAFT_SHOWCASE_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        var size = (Environment.GetEnvironmentVariable("STAGECRAFT_SHOWCASE_SIZE") ?? "1280x800x30").Split('x').Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        var take = SyntheticTake.Create(width: size[0], height: size[1], fps: size[2]);
        var times = (Environment.GetEnvironmentVariable("STAGECRAFT_SHOWCASE_TIMES") ?? "1.0,2.4,3.6,5.2,6.4,7.1,8.0,9.5,11,12.5")
            .Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToList();
        foreach (var preset in (Environment.GetEnvironmentVariable("STAGECRAFT_SHOWCASE_PRESETS") ?? "screen-studio,minimal,presentation,cinematic,docs-gif").Split(','))
        {
            var compositor = new FrameCompositor(take.Manifest, take.Events, take.Source,
                new RenderSettings { PresetName = preset, Script = take.Info, KeepFootageScale = true });
            foreach (var t in times)
            {
                var frame = compositor.RenderAtOutputTime(t);
                FfmpegRenderVideoSink.SaveFramePng(frame, Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(preset)}_{t.ToString("00.00", CultureInfo.InvariantCulture)}.png"));
            }
        }
        if (TestFfmpeg.Exe is not null) take.WriteTo(Path.Combine(dir, "take"));
        var lines = take.Events
            .Where(e => e is DirectiveEvent or SceneBeginEvent or PointerDownEvent or TextTypedEvent)
            .Select(e => string.Create(CultureInfo.InvariantCulture, $"{e.T,8:0.000} {e.EventType} {(e as DirectiveEvent)?.Name ?? (e as SceneBeginEvent)?.Name}"));
        var probe = new FrameCompositor(take.Manifest, take.Events, take.Source, new RenderSettings { Script = take.Info, KeepFootageScale = true });
        var cam = Enumerable.Range(0, 140).Select(i => i / 10.0).Select(t =>
        {
            var c = probe.CameraSimulator.SampleAt(t);
            var cur = probe.CursorTrack.SampleAt(t);
            return string.Create(CultureInfo.InvariantCulture, $"cam {t,5:0.0} z={c.Scale:0.000} c=({c.CenterX:0},{c.CenterY:0}) cursor=({cur.Position.X:0},{cur.Position.Y:0}) tilt={cur.TiltDegrees:0.0} style={cur.Style}");
        });
        File.WriteAllLines(Path.Combine(dir, "timeline.txt"), lines.Concat(cam).Concat(probe.Edl.Segments.Select(s => s.ToString())));
    }
}
