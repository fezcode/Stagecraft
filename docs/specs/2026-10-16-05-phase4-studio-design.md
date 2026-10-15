# Phase 4 — Stagecraft Studio (Avalonia desktop app)

Status: **draft for review** (2026-10-16) · Parent: [00 overview](2026-10-16-00-overview-design.md)

**Goal.** One desktop app to write, check, pick, rehearse, record, preview and render demos — so the owner never
needs the CLI, and can see the final video while writing the script.

**Exit demo.** From an empty project: create `merge-and-drag.stage` from a template, pick the tab rows and pane
headers with the picker, rehearse at 2× speed, record a take, scrub the timeline with live preview of the
`screen-studio` render, tweak a zoom's duration and see the preview update without re-recording, add a hero slide,
export MP4 + GIF.

---

## 1. Stack and reuse

- .NET 10, **Avalonia 11.3**, SkiaSharp (via Avalonia's Skia backend), **AvaloniaEdit** for the editor with a
  TextMate grammar (`stage.tmLanguage.json` from phase 1).
- Reuse clockt's proven patterns (`D:\Workhammer\clockt`): headless Avalonia tests (`Avalonia.Headless.XUnit`),
  theme tokens + a small design language (clockt's "Cadence" ideas: dense, Xcode-like, IBM Plex Sans UI, Lucide
  icons, no monospace in chrome), command palette, settings window. Copy patterns, do not take a dependency on clockt.
- Known headless-testing trap from clockt: pointer input never reaches controls inside a geometry-clipped
  (rounded) container in Avalonia headless — test pointer gestures with square corners; `InputHitTest` is unreliable
  headless, log routed `PointerPressed` sources instead.

## 2. Project model

A Studio **project** is a folder:

```
my-demos/
├── stagecraft.json            # project settings: ffmpeg path, default preset, output dir, safety keys
├── merge-and-drag.stage
├── merge-and-drag.stage.markers.stage
├── presets/  themes/  assets/ # project-local additions
├── takes/                     # git-ignored by the template
└── out/                       # renders
```

"New project" writes a `.gitignore` (takes/, out/, render-cache/).

## 3. Main window layout

```
┌───────────────────────────────────────────────────────────────────────────────┐
│ ▶ Rehearse  ● Record  ⏹  │ preset: screen-studio ▾ │ Render ▾ │   ⌕ palette     │
├──────────────┬──────────────────────────────────────┬─────────────────────────┤
│ Outline      │ Editor (merge-and-drag.stage)        │ Preview                 │
│  ▸ Merge tabs│  scene "Merge tabs" {                │ ┌─────────────────────┐ │
│    slide hero│    slide hero 3s { … }               │ │  rendered frame at  │ │
│    move/drag │    together {                        │ │  playhead (live)    │ │
│  ▸ Drag panes│      drag to tab:"api".middle 0.9s ◀─┼─┤                     │ │
│ Targets      │      caption "drop on the middle"    │ └─────────────────────┘ │
│  clockt ✓    │    }                                 │ Inspector: selected     │
│ Markers      │  }                                   │ statement / element     │
│  @webRow     │ Problems (2)                         │ (options form)          │
├──────────────┴──────────────────────────────────────┴─────────────────────────┤
│ Timeline: scenes │ actions │ cursor │ camera │ captions │ slides │ effects │ ▮ │
│ 0s ────●───────────── 10s ─────────────── 20s ─────────────── 30s ──────────  │
└───────────────────────────────────────────────────────────────────────────────┘
```

## 4. Features

### 4.1 Editor
- Syntax highlighting, live diagnostics (squiggles + Problems list) from `StageChecker` on every edit (debounced
  150 ms), quick fixes from diagnostic suggestions, completion (verbs, options, cursor/effect/transition names,
  known UIA names from the last dry-run/picker snapshot, markers), hover docs from the statement registry,
  format document, outline sync.
- Templates: "Feature demo", "Bug-fix before/after", "README GIF".

### 4.2 Picker
- Global overlay (click-through layered window) on the target: hover shows the UIA element rect and the proposed
  selector; click inserts the selector at the caret (or as a marker); `Alt` toggles point mode (markers by
  coordinates). Mirrors the CLI picker of spec 02 §9.
- UIA tree browser pane: the target window's automation tree with names/types/ids; double-click inserts a selector.

### 4.3 Run controls
- **Dry-run** (highlight each target in order), **Rehearse** (speed slider), **Record** (countdown on another
  monitor, privacy preflight dialog for monitor captures), panic key shown in the toolbar.
- Live run view: current statement highlighted in the editor; timeline playhead follows; interference prompt as a
  dialog.
- Takes list per script: status, duration, date; set "current take" for preview/render; delete/rename/compare.

### 4.4 Timeline
- Tracks derived from the take's event log + the script's render directives: scenes, actions (with resolved target
  names), cursor speed sparkline, camera zoom curve, captions, keycast, slides, effects, chapters, beats.
- **Editing render directives on the timeline** writes back to the script: drag a zoom block's edges → updates its
  duration/`at`; nudge a caption → updates timing. Live actions are not draggable (they need re-recording) — the
  timeline shows them read-only, and a banner indicates "script changed since this take: live actions differ —
  re-record to apply" when the live part of the plan no longer matches the take.

### 4.5 Preview
- Renders frames with `Stagecraft.Render` at the playhead (half-res while scrubbing, full-res when paused), with a
  frame cache; play at real time when the machine keeps up (drop frames otherwise, never stall audio — no audio in v1).
- Toggles: show safe areas, show resolved target rects, show cursor path, A/B two presets side by side.

### 4.6 Render
- Render dialog: preset, outputs (MP4/WebM/GIF/PNG), size/fps, range (all / scene / in-out points), queue with
  progress and ETA, open folder when done; renders run in a background process (`stagecraft render`) so the UI stays
  responsive and a crash cannot take the app down.

### 4.7 Settings
- FFmpeg path + probe, encoders found, safety keys, default monitor for countdown, default preset, theme (light/dark).

## 5. Architecture

- MVVM-light (plain observable view models; no heavy framework), services from phases 1–3 used as libraries
  (`Stagecraft.Lang`, `Timeline`, `Runner`, `Capture`, `Render`, `Slides`).
- Runs that drive the real desktop execute **in a child process** (`stagecraft run --ipc`) with a JSON-over-stdio
  protocol for progress events — so the Studio window can be excluded from input/focus stealing and a stuck run can
  be killed safely.
- The Studio window itself must never be inside the capture: if the user placed it on the captured monitor and the
  capture is a monitor/region capture, warn and offer to move it.

## 6. Testing

Headless Avalonia tests for view models and controls (editor diagnostics, outline, timeline editing writes the
right script edits, preview requests the right times), golden snapshots for timeline rendering, an end-to-end
smoke test (opt-in, real screen) that records the TargetApp sample from the Studio.

## 7. Implementation order (suggested)

1. Shell window, project open/new, editor with highlighting and diagnostics, outline.
2. Takes list + preview (scrub a take with the renderer), timeline read-only.
3. Run controls via the CLI child process (dry-run, rehearse, record) with live statement highlighting.
4. Picker overlay + UIA tree browser + completion of known names.
5. Timeline editing of render directives (write-back to script).
6. Render dialog/queue; settings; templates; polish.
