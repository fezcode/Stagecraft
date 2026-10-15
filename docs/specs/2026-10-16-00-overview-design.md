# Stagecraft — overview and architecture

Status: **design approved in conversation, written spec awaiting review** (2026-10-16)
Scope of this document: the whole product — vision, decisions already made, architecture, decomposition into
four sub-projects, shared formats, cross-cutting rules. Each sub-project has its own detailed spec:

| # | Spec | Sub-project |
|---|---|---|
| 01 | [2026-10-16-01-stage-language-design.md](2026-10-16-01-stage-language-design.md) | The `.stage` scripting language (shared by every phase) |
| 02 | [2026-10-16-02-phase1-runner-recording-design.md](2026-10-16-02-phase1-runner-recording-design.md) | Phase 1 — script runner, app driving, raw recording, event log |
| 03 | [2026-10-16-03-phase2-renderer-design.md](2026-10-16-03-phase2-renderer-design.md) | Phase 2 — renderer: cursor, camera, captions, keycast, effects |
| 04 | [2026-10-16-04-phase3-hero-slides-design.md](2026-10-16-04-phase3-hero-slides-design.md) | Phase 3 — PowerPoint-grade animated hero slides |
| 05 | [2026-10-16-05-phase4-studio-design.md](2026-10-16-05-phase4-studio-design.md) | Phase 4 — the Avalonia desktop studio |

A complete worked example script lives in [`docs/examples/clockt-merge-and-drag.stage`](../examples/clockt-merge-and-drag.stage).

---

## 1. Why this exists

The product owner makes demo videos of their own applications (clockt, the Atlas tools, others) for READMEs and
GitHub release notes. The first such video (clockt v0.5.27, "merge tabs and drag panes") was produced by hand:

1. launch an isolated instance of the app with neutral data;
2. take screenshots to learn pixel coordinates of tabs, headers and menu items;
3. hand-write a PowerShell script that moves the real mouse with eased glides, presses and releases buttons;
4. record the window region with `ffmpeg -f gdigrab`, trim with a stopwatch;
5. review a contact sheet of frames for correctness **and privacy**, convert to GIF for the README.

It worked, but every step was manual, coordinates were brittle, the cursor was the plain OS arrow, there were no
zooms, no captions, no slides, and any change to the app meant redoing everything.

**Stagecraft turns that into: write a script once, re-shoot any time, and get a video that looks produced.**

Success looks like:

- A `.stage` script describing a demo in scenes, readable by a human, diffable in git.
- `stagecraft run demo.stage` drives the real application and records it — repeatably, robustly (targets found by
  UI Automation names, not pixels), privately (only the declared window/monitor is ever captured).
- `stagecraft render take/` produces a polished video: a beautiful vector cursor that **rotates toward its direction
  of travel**, smooth "dramatic" camera zooms that follow the action, on-screen key and button captions, redaction,
  transitions, effects — all re-renderable with a different look without re-recording.
- PowerPoint-grade **hero slides** describing each feature, with animations, inserted between scenes.
- A desktop **studio** app (Avalonia) to write scripts with live diagnostics, pick targets visually, scrub a live
  preview of the final render, and record/render with one click.
- The owner's stated ambition: "this tool must be the most comprehensive tool there is". The design therefore
  favours an extensible core (open sets of cursors, effects, transitions, slide layouts, selectors) over a closed
  feature list — while each phase still ships a focused, finished slice.

## 2. Decisions already made (with the owner)

| Decision | Choice | Notes |
|---|---|---|
| Pipeline | **Record raw, render after** (Screen Studio style) | Runner records the plain screen with the OS cursor hidden + a precise event log; renderer composes the final video. Owner explicitly asked for the cursor to be "rotated to the intended direction". |
| Stack | **C# / .NET, Avalonia desktop app, SkiaSharp** | Same stack as clockt (`D:\Workhammer\clockt`), so its patterns (headless Avalonia tests, design language, build scripts) can be reused. Not an Atlas (Go/gobake) tool. |
| Targeting | **UI Automation names**, **window-relative coordinates**, **picked markers** | Image matching was offered and *not* chosen (out of scope). |
| Script style | **Scenes and blocks** | `scene "…" { … }`, `together { … }` for parallel actions; sequential by default with relative durations. |
| Slides | **PowerPoint-like hero slides with effects and animations** | Added by the owner on top of the scene style. |
| Decomposition | **Four phases** (runner → renderer → slides → studio) | Approved: "oki". Each phase gets its own spec → plan → build cycle. |

Assumptions made while writing (not yet confirmed — see §9 Open questions): the product name, Windows-only,
.NET 10, FFmpeg as an external dependency, CLI first in phase 1.

## 3. Product shape

```
           ┌──────────────── Phase 4: Stagecraft Studio (Avalonia) ────────────────┐
           │ editor · outline · timeline · live preview · marker picker · record   │
           └──────┬───────────────────────────┬──────────────────────────┬─────────┘
                  │ parse/validate            │ run / record             │ render / preview
        ┌─────────▼─────────┐      ┌──────────▼───────────┐   ┌──────────▼───────────┐
        │ Stagecraft.Lang    │      │ Stagecraft.Runner    │   │ Stagecraft.Render     │
        │ lexer, parser, AST │─AST─▶│ targets (UIA/coords/ │   │ cursor, camera,       │
        │ validation, LSP-ish│      │ markers), input,     │   │ keycast, captions,    │
        │ diagnostics        │      │ timing, safety       │   │ effects, transitions  │
        └────────────────────┘      └──────────┬───────────┘   └──────────▲───────────┘
                                               │ frames + QPC stamps      │ take (raw video
                                    ┌──────────▼───────────┐              │  + event log)
                                    │ Stagecraft.Capture   │──────────────┘
                                    │ WGC capture, encoder │
                                    └──────────────────────┘
                                                            ┌──────────────────────┐
                                                            │ Stagecraft.Slides    │◀─ Phase 3
                                                            │ layouts, animation,  │   (used by Render)
                                                            │ backgrounds, themes  │
                                                            └──────────────────────┘
```

**Phase 1** = Lang + Runner + Capture + CLI. **Phase 2** = Render (+ CLI `render`). **Phase 3** = Slides
(consumed by Render). **Phase 4** = Studio.

## 4. Solution layout (target end state)

```
Stagecraft/
├── Stagecraft.sln
├── Directory.Build.props          # TFM, nullable, warnings-as-errors, version
├── Directory.Packages.props       # central package versions
├── global.json                    # pin SDK
├── version.ps1                    # bump/verify versions everywhere (as in clockt; AGENTS.md RELEASE step 1)
├── build.ps1                      # build + test + publish to dist/win-x64 (RELEASE step 2)
├── installer.ps1                  # Forge installer → dist/installer/Stagecraft-Setup-<v>.exe (RELEASE step 3)
├── forge.toml                     # installer definition (Mica wizard theme, Stagecraft identity)
├── AGENTS.md                      # working + RELEASE flow (no commit attribution)
├── properties.piml                # `(airlift) true`
├── src/
│   ├── Stagecraft.Lang/           # net10.0 — no Windows deps; parser, AST, validator, formatter
│   ├── Stagecraft.Timeline/       # net10.0 — take format, event log model, timeline math (shared by Runner/Render/Studio)
│   ├── Stagecraft.Runner/         # net10.0-windows — UIA (FlaUI), SendInput, window control, safety, orchestration
│   ├── Stagecraft.Capture/        # net10.0-windows10.0.19041.0 — Windows.Graphics.Capture + D3D11 + FFmpeg encoder
│   ├── Stagecraft.Render/         # net10.0 — SkiaSharp compositor; FFmpeg decode/encode wrapper (phase 2)
│   ├── Stagecraft.Slides/         # net10.0 — slide layouts/animation engine on SkiaSharp (phase 3)
│   ├── Stagecraft.Cli/            # net10.0-windows… — `stagecraft` executable
│   └── Stagecraft.Studio/         # net10.0-windows… — Avalonia app (phase 4)
├── assets/
│   ├── cursors/                   # SVG cursor library (phase 2)
│   ├── fonts/                     # bundled fonts for captions/slides (OFL)
│   └── backgrounds/               # wallpapers / gradients for framing (phase 2/3)
├── tests/
│   ├── Stagecraft.Lang.Tests/
│   ├── Stagecraft.Timeline.Tests/
│   ├── Stagecraft.Runner.Tests/   # incl. a tiny Avalonia "target app" fixture driven for real in integration tests
│   ├── Stagecraft.Render.Tests/   # golden-frame tests
│   └── …
├── samples/
│   └── TargetApp/                 # small Avalonia app with known automation names, used by tests and docs
└── docs/
    ├── specs/
    ├── examples/
    └── language-reference.md      # generated/maintained from spec 01 once implemented
```

Rules:

- `Stagecraft.Lang` and `Stagecraft.Timeline` must stay platform-neutral (no `-windows` TFM) so they can be
  unit-tested fast and reused by the Studio's editor and preview without pulling in capture code.
- Everything that touches Win32/WinRT lives in Runner/Capture behind interfaces (`IInputDriver`, `ITargetResolver`,
  `ICaptureSource`, `IEncoder`, `IWindowController`) so the orchestration logic is testable with fakes.
- One clear purpose per file; when a file grows past ~400 lines, split it.

## 5. Shared artifact: the **take**

Every recording produces a *take* — a folder. It is the contract between phase 1 (producer) and phases 2–4
(consumers). Full schema in spec 02 §6; summary:

```
takes/2026-10-16_14-32-05_merge-and-drag/
├── take.json          # manifest: versions, script hash, canvas, capture rect, monitor, DPI, clock, files
├── raw.mkv            # captured video, OS cursor NOT drawn, constant frame rate, near-lossless
├── events.jsonl       # timestamped event log (cursor samples, clicks, keys, targets, scene/step marks,
│                      # render directives such as zoom/caption/slide/cursor style)
├── script.stage       # exact copy of the script that produced it (incl. resolved imports)
├── resolved.json      # every target as resolved at run time: selector → element → rect(s)
└── run.log            # human-readable log of the run
```

Timestamps everywhere are **seconds from the take's t0 as doubles** (t0 = first captured frame), derived from the
Windows high-resolution performance counter (QPC). Capture frames carry QPC timestamps from Windows.Graphics.Capture,
so video and events share one clock — no stopwatch guessing like the hand-made video.

## 6. Cross-cutting requirements

### 6.1 Privacy (non-negotiable)

Learned the hard way: during the first hand-made recording, a full-screen capture of the primary monitor
unexpectedly contained a full-screen overlay with live speech captions — private content. Therefore:

- Stagecraft **never captures more than the declared target**: a specific window (preferred) or a declared monitor
  region. Window capture via WGC captures only that window's pixels, even if other windows overlap it.
- **No full-desktop capture mode** unless explicitly declared in the script (`capture monitor 2`) — and then a
  preflight still shot is shown/saved for the user to approve before recording starts (`--yes` to skip in CI).
- A `redact` directive (spec 01) blurs/pixelates tracked regions in the render; the raw take keeps them, so takes
  are **private by default**: `takes/` is git-ignored by the project template, and `render` warns when a take with
  unredacted `sensitive` regions is exported.
- Demo hygiene helpers: `env` and `launch` let scripts start the target app in an isolated profile with neutral
  data (the clockt video used `CLOCKT_HOME` + a neutral `D:\clockt-demo` folder + `-NoProfile` shells).
- Never log keystrokes typed by the user outside the run; the event log contains only what the script injected.

### 6.2 Safety while driving the real desktop

- **Panic stop**: `Ctrl+Alt+Pause` (configurable) global hotkey aborts immediately, releases any held buttons/keys,
  stops capture, keeps the partial take marked `aborted`.
- **Human takeover detection**: if the physical mouse moves or a key is pressed by a human during a run (detected
  via low-level hooks distinguishing `LLMHF_INJECTED`), the run pauses (default) or aborts (`on-interference abort`).
- A visible countdown (3-2-1) before recording starts, shown on a monitor other than the captured one when possible,
  and never inside the capture.
- All held inputs are released in every exit path (finally blocks + process-exit hook).
- Announce real-screen runs: the CLI prints what it is about to do (window, monitor, duration estimate) and waits for
  Enter unless `--yes`. (The owner previously interrupted a 7-launch probe; launches must be deliberate.)

### 6.3 Determinism and repeatability

- Same script + same app state ⇒ same timing. Durations are exact; waits for UI conditions have timeouts and are
  logged with their actual duration.
- `rehearse` runs the script with input but without capture; `dry-run` resolves targets only and highlights them.
- Every take records the script hash, app version (from the target exe's file version when known), Stagecraft version.

### 6.4 DPI and multi-monitor

- Process is **Per-Monitor-V2 DPI aware**. All internal geometry is in **physical pixels** of the virtual desktop.
- Script coordinates are window-relative and can be given in physical px (`px`, default), logical px (`dp`), or
  percent of the window (`%`).
- Monitor numbering in scripts is 1-based in Windows "Display" order; `monitor primary` and `monitor "\\.\DISPLAY2"`
  are also accepted.

### 6.5 Performance targets

- Capture: 60 fps at 2560×1440 without dropped frames on a mid-range GPU (hardware encode via NVENC/AMF/QSV when
  present, `libx264 -preset ultrafast -crf 14` fallback).
- Render: ≥ real-time at 1080p60 on a mid-range machine for typical demos (no heavy blur); preview in Studio at
  ≥ 30 fps for scrubbing at half resolution.

### 6.6 Quality bar

- Warnings as errors, nullable enabled, analyzers on.
- Lang: exhaustive parser tests incl. error recovery and diagnostics positions.
- Runner: unit tests with fakes; integration tests driving `samples/TargetApp` for real (opt-in category, since
  they move the real mouse — never run by default; see §6.2).
- Render: golden-image tests with tolerance; property tests for camera smoothing and cursor rotation math.

## 7. Phase plan and exit criteria

| Phase | Ships | Exit criteria (demo-able) |
|---|---|---|
| 1 Runner + recording | `Stagecraft.Lang`, `Timeline`, `Runner`, `Capture`, `Cli` (`check`, `dry-run`, `rehearse`, `run`, `pick` (console marker picker)) | The clockt merge-and-drag demo re-shot from `docs/examples/clockt-merge-and-drag.stage` with UIA names, producing a take whose `raw.mkv` + `events.jsonl` line up to the frame. A minimal `stagecraft render --plain` burns in a simple cursor so the take is viewable. |
| 2 Renderer | `Stagecraft.Render`, CLI `render`, cursor library, presets | Same take rendered with rotating vector cursor, follow-zooms, keycast, captions, redaction, framed on a background with rounded corners and shadow; MP4 + GIF + WebM outputs; re-render with another preset without re-recording. |
| 3 Hero slides | `Stagecraft.Slides`, `slide`/`deck` language features, themes | A feature video opening with an animated title slide, feature cards between scenes, an end card; slides authored in the same `.stage` file; Lottie support. |
| 4 Studio | `Stagecraft.Studio` | Write, check, pick, rehearse, record and render the same demo entirely from the app, with live scrubbable preview of the final render. |

Phases are sequential; the language spec (01) is shared and implemented incrementally: phase 1 implements the full
*grammar* (so later directives parse and round-trip) but only *executes* live actions; render directives are
validated and written to the event log for phase 2.

## 8. Non-goals (for now)

- macOS/Linux. (Lang/Timeline/Render/Slides stay portable to keep the door open.)
- Image-matching targets (offered, not chosen).
- Audio capture, voice-over, music. The take format reserves an `audio` entry (spec 02 §6) so it can be added later.
- Live streaming. Web-based editor. Cloud rendering.
- Driving apps on remote machines / VMs.

## 9. Open questions (to confirm with the owner before or during planning)

1. **Name**: "Stagecraft" / `.stage` is a working name chosen while writing. Rename freely (folder, namespaces).
2. **.NET version**: specs assume **.NET 10** (SDK 10.0.101 is installed). clockt is on .NET 9 — confirm 10 is fine.
3. **FFmpeg**: external `ffmpeg.exe` (found on PATH or configured; owner has one at `D:\Apps\msys64\mingw64\bin`)
   vs. bundling a build. Specs assume external + a clear error, with optional auto-download later (as atlas.record does).
4. **Phase 1 UI**: specs assume CLI-only in phase 1 (Studio is phase 4). Confirm the owner is happy to use a CLI
   until then, or pull a minimal Studio shell earlier.
5. **License** of the project (owner's other projects use MIT).
6. **Audio**: confirm out of scope for v1.
7. **clockt automation names**: for UIA targeting to work on clockt, clockt's sidebar rows, tab items and pane
   headers need `AutomationProperties.Name` set. That is a small change in clockt, tracked separately.
