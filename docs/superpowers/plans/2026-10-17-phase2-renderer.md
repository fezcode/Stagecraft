# Phase 2 — Full Renderer: Cursor, Camera, EDL, Keycast, Captions, Effects, Themes & Presets — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or
> superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build the full `Stagecraft.Render` engine (spec 03) turning any recorded take into a produced video with a
direction-aware rotating vector cursor, spring-driven dramatic camera zooms, EDL cuts/speed-ramps/transitions, keycast
and mouse-cast, captions/callouts/title-cards, footage-space privacy redaction and emphasis effects, themes, presets,
and MP4/WebM/GIF/PNG-sequence export with chapters, poster frame, and render report.

---

### Task 1: Themes (`RenderTheme`), Presets (`RenderPreset`), and Bundled Asset Library (`assets/themes/`, `assets/presets/`, `assets/cursors/`)

- [ ] **Step 1: Write `RenderTheme`, `RenderPreset`, and bundled JSON/SVG assets**
- [ ] **Step 2: Write unit tests in `ThemeAndPresetTests.cs`**
- [ ] **Step 3: Commit** — `Add render themes, presets and bundled cursor/theme/preset assets`

---

### Task 2: `CursorTrack` (Catmull-Rom, Direction-Aware Tilt, 1 kHz Spring, Squash & Stretch, Auto-Cursor, Click Ripples) and `CursorRenderer`

- [ ] **Step 1: Write unit tests in `CursorTrackTests.cs` for direction-aware tilt (right/left/up/down/diagonal, slow vs fast, settle to 0), auto-cursor, and ripples**
- [ ] **Step 2: Implement `CursorTrack` and `CursorRenderer`**
- [ ] **Step 3: Run tests and verify they pass**
- [ ] **Step 4: Commit** — `Add CursorTrack with direction-aware tilt spring, auto-cursor and CursorRenderer`

---

### Task 3: Edit Decision List (`EdlTimeline`), `CameraSimulator` (Log-Space Zoom, Springs, Follow, Auto-Zoom, Clamping), and `TransitionCompositor`

- [ ] **Step 1: Write unit tests in `EdlAndCameraTests.cs` for EDL cuts/speed-ramps/slides and camera log-zoom, spring convergence, dead-zone follow, clamping, and auto-zoom**
- [ ] **Step 2: Implement `EdlTimeline`, `CameraSimulator`, and `TransitionCompositor`**
- [ ] **Step 3: Run tests and verify they pass**
- [ ] **Step 4: Commit** — `Add EDL timeline, spring camera simulator and transition compositor`

---

### Task 4: `FrameCompositor` (Framing, Redact/Blur, Highlight, Spotlight, Magnify, Annotate, Confetti, Keycast, Captions, Callouts) and Full `stagecraft render` CLI

- [ ] **Step 1: Implement `FrameCompositor`, `KeycastRenderer`, `CaptionAndCalloutRenderer`, `EffectsRenderer`, `RenderReport`, and `TakeRenderer`**
- [ ] **Step 2: Update `RenderCommand` for full preset/size/range/scene/report/poster/chapters rendering and write tests in `FullRenderPipelineTests.cs`**
- [ ] **Step 3: Run tests and commit** — `Add full FrameCompositor, effects, keycast, captions and render CLI`
