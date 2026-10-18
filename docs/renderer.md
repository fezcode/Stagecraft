# Renderer (`stagecraft render`)

How `Stagecraft.Render` turns a take into a produced video. The design is spec 03; this page describes what is built.

## Pipeline

1. **Read the take.** `TakeIndex` sorts the events by type and time once (per-frame queries are binary searches).
   `DirectiveReader` maps every `directive` event into typed records (`TakeDirectives`). It is the only code that
   reads directive JSON; names and argument keys come from the language catalog and are checked when it loads.
   `ScriptInfo` reads the take's `script.stage` copy for what events do not carry: `use preset`, `theme`,
   `set theme.*`, `canvas WxH fps n`, `set auto-cursor|keycast`, and scene options (`transition`, `background`,
   `chapter off`).
2. **Pre-passes** (once per render): `CursorTrack` (path, tilt pre-simulated at 1 kHz, auto-cursor, visibility,
   ripples), `CameraSimulator` (moves at 240 Hz, follow, auto-zoom, shake), `KeycastTrack` (entries), `EdlTimeline`
   (output time to source time, transitions, chapters, poster).
3. **Frames** are a pure function of output time (`FrameCompositor.RenderInto`). A full render runs on up to 8
   workers (cores - 1, bounded by memory) and hands frames to the encoder strictly in order; buffers and scratch
   surfaces are pooled.
4. **Video I/O.** `FfmpegVideoFrameSource` streams the raw video through a bounded ring of buffers (re-spawning
   FFmpeg with `-ss` before `-i` to seek); `FfmpegRenderVideoSink` encodes and fails loudly with FFmpeg's stderr.

## Layers of a live frame

Background and window shadow (cached per look) → footage, redacted in footage space first, drawn through the camera
inside the rounded frame → highlight / spotlight / magnify / annotate (mapped through the camera) → inner border →
ripples and cursor (outside the clip, sized from the canvas) → confetti → overlay slides → keycast, captions,
callouts, title cards (stacked in layout lanes, so they never overlap) → colour grade, vignette, grain, letterbox,
progress bar, watermark.

## Directive contract

`DirectiveLogger` writes `name` = the verb's full name from `Catalog.Render.cs` (`zoom to`, `pan`, `effect`, …) and
`args` keyed by the catalog's argument names. Resolved targets are capture-space points `[x, y]`; the directive's
`rect`/`point` carry the resolved rect and point. Logger-added keys: `lifespanSeconds`, `scope` (`scene`/`take`),
`rest` (unbound words, e.g. effect parameters), `elements` (slide body), `<time>FromTake`, and `trackId`.

Tracked directives (`redact`, `blur`, `highlight`, `spotlight`) carry `args.trackId`; every `track.rect` update uses it
as its `id` (the step id the first time, `step#n` when `repeat`/`define` run the step again). If the element can no
longer be resolved the runner logs one `STG2106` warning and the renderer keeps the last rect. A cursor `hotspot` is
logged as literal art coordinates.

## Notable behaviour

- **Camera.** Moves land exactly at their authored duration (critically damped curve with ω = 6.64/d that keeps the
  incoming velocity; its 1 % residual is blended out), scale moves in log space, targets are clamped against their own
  scale and the visible area never leaves the footage. Auto-zoom: clicks and typed keys within 1.5 s and 300 px form a
  cluster, zoomed 1.6x (less if it would not fit), arriving at the first event, out after 1.2 s idle; clusters that
  overlap an explicit camera span are dropped, others still zoom.
- **Cursor tilt** (spec 03 §4.3): θ* = clamp(±28°, 0.6 · signedAngle(up-left, v̂) · smoothstep(40, 900, |v|)),
  spring ω = 18; near ±180° the lean keeps its side. `tilt full` aligns fully up to ±90° (never upside down).
- **EDL.** Hidden scenes, `cut`s and the footage recorded while an inserted slide was shown are removed; speed ramps
  change the rate; transitions overlap the end of one segment with the start of the next, the outgoing one still
  playing (in continuous footage the cursor and overlays are drawn once). Chapters: scenes plus `chapter`s, first at
  00:00.
- **Redaction** is padded by the element's speed and snapped to whole pixels; `blur` uses its radius, `pixelate` is a
  block mosaic, `bar` a solid bar. Loupes and transitions only ever see redacted footage.

## Presets, themes, cursors

JSON in `assets/presets` and `assets/themes`, SVG in `assets/cursors`: embedded in the assembly and copied next to the
executable. Lookup order: the project's own `presets/`, `themes/` folders (next to the script or the take), then the
installed assets, then the embedded copies. An unknown preset or theme is an error listing the available names.
Precedence: command line > script header > preset.

## Command line

```
stagecraft render <take> [--preset p] [--theme t] [--out file] [--format mp4|webm|gif|apng|png-seq]
  [--codec auto|x264|nvenc|vp9|av1] [--size WxH] [--fps n] [--from t] [--to t] [--scene name] [--draft]
  [--report [file.json]] [--progress json] [--ffmpeg path] [--plain]
```

Outputs `<name>.poster.png` and `<name>.chapters.txt` next to the video; MP4 also embeds the chapters.
`--progress json` puts only JSON lines on stdout — `{"type":"start","frames","fps","output","format"}`,
`{"type":"progress","frame","frames","fraction","fps"}` (≤ 10/s), `{"type":"done","exitCode":0,"output","seconds","warnings"}`
or `{"type":"error","exitCode","code","message"}` — and closing stdin cancels. Exit codes: 0 done, 1 bad settings
(`STG2601`), 3 cancelled (`STG2604`, partial output deleted), 4 missing/undecodable input (`STG2602`) or FFmpeg failure
(`STG2603`).

## Tests

`tests/Stagecraft.Render.Tests` produces every event stream by running scripts through the real runner
(`Support/RealTake`). `Support/FakeApp` paints a deterministic UI for any time, so `Support/SyntheticTake` gives a full
take without capturing anything. Golden frames live in `Goldens/`; `STAGECRAFT_UPDATE_GOLDENS=1` rewrites them (review
each image before committing). `STAGECRAFT_SHOWCASE_DIR` makes `ShowcaseTests` write stills for every preset and a take
folder for trying the CLI.
