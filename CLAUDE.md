# Stagecraft — working notes for agents

Stagecraft is a scripted demo-video tool for Windows: a `.stage` script drives real applications, the tool records
the raw window plus a precise event log, and a renderer produces a polished video (rotating vector cursor, dramatic
zooms, keycast, captions, effects, animated hero slides). A desktop Studio (Avalonia) wraps it all.

**Read first:** `docs/specs/2026-10-16-00-overview-design.md`, then the spec for the phase you are working on.

## Where the project stands (2026-10-16)

- Specs 00–05 and the example script exist (decisions made with the owner: record-raw-then-render, C#/.NET 10/
  Avalonia/SkiaSharp, UIA names + window coordinates + markers, scenes-and-blocks, hero slides, four phases).
  Open questions in overview §9 were taken at their spec defaults when the owner said "start implementing": name
  Stagecraft, .NET 10, external FFmpeg, CLI-only phase 1, MIT, no audio.
- Phase 1 is split into plans 1a–1e (table at the top of `docs/superpowers/plans/2026-10-16-phase1a-skeleton-and-language.md`).
- **Plan 1a is implemented** (merged to `main`): solution skeleton, release scripts (`version.ps1`,
  `build.ps1`, `installer.ps1`, `forge.toml`), the complete `Stagecraft.Lang` (lexer, parser, formatter, registry-driven
  binder, checker, planner), the CLI commands `check`, `fmt`, `plan`, the generated `docs/language-reference.md` and the
  TextMate grammar. The clockt example checks clean.
- **Plan 1b is implemented** (merged to `main`, 285 tests passing): `Stagecraft.Timeline` (`take.json` manifest, all 22
  `events.jsonl` event types, streaming JSONL reader/writer, `TakeFolderNaming`, `TakeTimeline` queries `CursorAt`,
  `ActiveDirectives`, `Scenes`) and `Stagecraft.Runner` core (driver/resolver/window/capture/clock interfaces, `Easings`
  and `PathSampler` with straight/arc/human curves, `InputStateTracker`, `InputQueue`, `SafetyMonitor`, executors for
  pointer/keyboard/window/sync, `DirectiveLogger` with 10 Hz `track.rect` sampling, `Scheduler`, `RunOrchestrator`, and
  deterministic fakes).
- **Plan 1c is implemented** (merged to `main`, 316 tests passing): Win32 `SendInputDriver` with exact virtual-screen
  pixel-midpoint normalization, `HighResTimer` waitable timer (`CREATE_WAITABLE_TIMER_HIGH_RESOLUTION`),
  `Win32WindowController` (DWM shadow-margin compensation, UIPI elevation check `STG2204`, foreground activation
  `STG2203`, safe process-tree teardown that never kills attached processes), `ProcessShellRunner`, `Win32SafetyHook`
  (`RegisterHotKey` `Ctrl+Alt+Pause`, `WH_MOUSE_LL`, `WH_KEYBOARD_LL` ignoring injected packets), `FlaUI.UIA3` backend
  and `LiveTargetResolver`/`SelectorMatcher`/`LiveConditionProbe` (role/part overrides, `>` vs `>>` chains, `#n`
  indexing, `STG2102` ambiguity errors, 50 ms retry loop, `STG2101` Levenshtein suggestions), `DryRunInspector`,
  `Win32HighlightOverlay`, and the CLI commands `dry-run [--highlight] [--yes]` and
  `rehearse [--speed <n>] [--from <checkpoint>] [--yes]`.
- **Plan 1d is implemented** (merged to `main`, 334 tests passing): `Stagecraft.Capture` (`RawBgraFrame` with crop and
  `STG0702` mid-take resize letterboxing, CFR `FrameStamper` with bounded back-pressure and `frames.bin` index writer,
  `FfmpegLocator` and `FfmpegEncoderSelector` for NVENC/AMF/QSV/libx264 with `yuv444p` selection, `FfmpegVideoEncoder`
  rawvideo stdin pipe, `Win32WindowCaptureBackend` window-only/monitor/region capture with OS cursor excluded,
  `PreflightSnapshot` zero-dependency PNG writer, and `CaptureSession`), plus CLI commands `stagecraft run` and
  `stagecraft takes [--json]`.
- Runner/Capture/IPC were hardened on 2026-10-18: `--ipc` for the Studio (`docs/ipc-protocol.md`), runtime codes in
  `docs/runtime-errors.md`, Windows.Graphics.Capture (window-only; never widens the capture), the panic key and hooks
  armed in every run. 734 tests pass with `--filter "Category!=RealScreen"`.
- **Plan 1e is implemented** (merged to `main`): `samples/TargetApp` Avalonia fixture with `[Category=RealScreen]` tests,
  `SelectorProposer` and `SidecarMarkerFileEditor` (`stagecraft pick`), and `PlainRenderer` (`stagecraft render --plain`).
- **Phase 2 (`Stagecraft.Render`) was rebuilt on 2026-10-18** (see `docs/renderer.md`): `DirectiveReader` maps the
  runner's directive events (checked against the language catalog), `TakeIndex` indexes events by time, streaming
  `FfmpegVideoFrameSource` (bounded ring, `-ss` seeks), `CameraSimulator`/`CameraMove`/`AutoZoomPlanner`,
  `EdlTimeline` (cuts, speed ramps, inserted slides, 22 live transitions, hidden scenes, chapters, poster; time ranges
  come from `--scene`/`--from`/`--to`), `CursorLibrary` + `MiniSvg` (11 vector cursors and custom SVG), `KeycastTrack`,
  `CaptionRenderer`, `CalloutRenderer`, `EmphasisRenderer`, `RedactionRenderer` (follows tracked rects),
  `GlobalEffects`, `Backdrop`/`FrameLayout`, presets and themes from JSON (`RenderPreset.Resolve`, `RenderTheme.Load`,
  `RenderAssets`), parallel order-preserving `RenderWorker`s, 10 golden frames. `render --progress json` puts only
  JSON lines on stdout; closing stdin or Ctrl+C cancels (exit 3, partial output deleted). There is no render cache.
- **Phase 3 (`Stagecraft.Slides`) was rebuilt on 2026-10-18**: one slide grammar for both parse paths, canvas-scaled
  design tokens, HarfBuzz text layout, keyframed animation tracks, real QR codes (QRCoder), bundled Lucide/Phosphor
  icons (Svg.Skia), Lottie (Skottie), morphing, 72 golden frames. Video inside slides is a poster placeholder.
- **Phase 4 (`Stagecraft.Studio`) was rebuilt on 2026-10-18** (the first version was a mock): Avalonia 12, Airlift-style
  custom chrome and sidebar (`Design/`: `Palette`/`Tokens` publish `Stagecraft.<Token>` brushes, `Ui` builders, `Chrome`),
  pages in `Pages/` (Welcome, Script, Takes, Renders, Settings), `Editor/StageEditor` (AvaloniaEdit + the TextMate
  grammar, problem underlines, run-line highlight) and `Editor/TimelineView`, and `Workspace/` (project, document,
  debounced analysis, settings, `TimelineModel`, `FramePreview` via FFmpeg). The Studio never injects input: runs go
  through `stagecraft <mode> --ipc` (`RunService`) and renders through `stagecraft render --progress json`
  (`RenderQueue`). `--settings <file>` keeps screenshots and demos out of the real settings file.

## Owner preferences learned (from the clockt project)

- Windows 11, PowerShell is the primary shell (use `;` not `&&` in PowerShell); Git Bash also available.
- **Privacy is non-negotiable** for anything recorded: never capture more than the declared window/monitor; review
  frames before sharing; no personal names/paths/prompts on screen. (A full-desktop capture once caught a private
  full-screen captions overlay — see overview §6.1.)
- **Real-screen runs must be deliberate and announced**: one launch, say beforehand that the mouse will move.
  Prefer headless tests; real-screen integration tests are opt-in (`Category=RealScreen`).
- The owner likes concise reports, decisions explained with their trade-off, and finished work verified with
  evidence (tests run, output inspected).
- Never stop or touch processes the run did not start (e.g. an installed copy of the app being demoed).

## Conventions for this repo

- .NET 10 SDK (10.0.101 installed), C#, nullable on, warnings as errors.
- Solution layout and project boundaries: overview §4. `Stagecraft.Lang` and `Stagecraft.Timeline` stay
  platform-neutral.
- Tests: xunit; Avalonia.Headless.XUnit for UI; golden-frame tests for rendering.
- FFmpeg: external `ffmpeg.exe` ≥ 6.0 (one exists at `D:\Apps\msys64\mingw64\bin\ffmpeg.exe`).
- Commit messages and the RELEASE flow: follow `AGENTS.md` (same flow as clockt; **no attribution trailers**).
- `properties.piml` flags the repo for Airlift (`(airlift) true`), like clockt.
- Takes and renders (`takes/`, `out/`, `render-cache/`) are never committed.

## Useful prior art in the workspace

- `D:\Workhammer\clockt` — same stack; patterns for Avalonia headless tests, design tokens, build scripts. Its
  `docs/media/merge-and-drag.*` is the hand-made video this tool must surpass.
- `D:\Workhammer\atlas.record` — Go screen recorder using FFmpeg (`ddagrab`, `gdigrab`, `wasapi`); useful notes on
  FFmpeg capture flags and auto-downloading FFmpeg.
