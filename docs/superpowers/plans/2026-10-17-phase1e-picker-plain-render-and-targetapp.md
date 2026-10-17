# Phase 1e — Marker Picker (`pick`), Plain Renderer (`render --plain`), `TargetApp`, and Sync Probe — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or
> superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Complete Phase 1 by implementing the console marker & selector picker (`stagecraft pick`), the foundation of
`Stagecraft.Render` with `stagecraft render --plain` and `SyncProbeAnalyzer`, and the Avalonia sample `TargetApp` with
both headless tests and opt-in `Category=RealScreen` integration tests (spec 02 §8–11 slices 8–10).

**Architecture:**
- `SelectorProposer` and `MarkersFileEditor` in `Stagecraft.Runner` inspect a `UiaElementNode` tree at a screen point,
  synthesize the shortest unique `.stage` selector (`ui:"Name"`, `ui[type=..., name=...]`, `#n`, or parent `>` chain),
  and update/sort/format `<script>.markers.stage`.
- `Stagecraft.Render` (`net10.0`, platform-neutral) uses `SkiaSharp` to composite frames. `PlainTakeRenderer` burns a
  2× vector arrow cursor at `TakeTimeline.CursorAt(t)` and red click indicators on `pointer.down` into decoded frames.
- `samples/TargetApp` (`net10.0`) provides an Avalonia window with AutomationIds/Names for tabs, buttons, drag-and-drop
  zones, text box, and a mouse-down colour-flip sync patch.

---

### Task 1: Selector Proposer, Markers File Editor, and `stagecraft pick`

**Files:**
- Create: `src/Stagecraft.Runner/Picker/SelectorProposer.cs`,
  `src/Stagecraft.Runner/Picker/MarkersFileEditor.cs`,
  `src/Stagecraft.Runner/Picker/PickSession.cs`,
  `src/Stagecraft.Cli/Commands/PickCommand.cs`,
  `tests/Stagecraft.Runner.Tests/PickerTests.cs`,
  `tests/Stagecraft.Cli.Tests/PickCliTests.cs`
- Modify: `src/Stagecraft.Runner/Resolution/IUiaBackend.cs`,
  `src/Stagecraft.Runner/Resolution/FlaUiaBackend.cs`,
  `src/Stagecraft.Runner/Resolution/InMemoryUiaBackend.cs`,
  `src/Stagecraft.Cli/RunnerCliServices.cs`,
  `src/Stagecraft.Cli/CliApp.cs`,
  `src/Stagecraft.Cli/HelpText.cs`

- [x] **Step 1: Write failing tests in `PickerTests.cs` and `PickCliTests.cs`**
- [x] **Step 2: Implement `SelectorProposer`, `MarkersFileEditor`, `PickSession`, and `PickCommand`**
- [x] **Step 3: Run tests and verify they pass**
- [x] **Step 4: Commit** — `Add selector proposer, markers file editor and pick CLI command`

---

### Task 2: `Stagecraft.Render` Foundation, `PlainTakeRenderer`, `SyncProbeAnalyzer`, and `stagecraft render --plain`

**Files:**
- Modify: `Directory.Packages.props`, `Stagecraft.sln`, `src/Stagecraft.Cli/Stagecraft.Cli.csproj`,
  `src/Stagecraft.Cli/CliApp.cs`, `src/Stagecraft.Cli/HelpText.cs`
- Create: `src/Stagecraft.Render/Stagecraft.Render.csproj`,
  `tests/Stagecraft.Render.Tests/Stagecraft.Render.Tests.csproj`,
  `src/Stagecraft.Render/RawCanvasFrame.cs`,
  `src/Stagecraft.Render/VideoIo/IVideoFrameSource.cs`,
  `src/Stagecraft.Render/VideoIo/IRenderVideoSink.cs`,
  `src/Stagecraft.Render/VideoIo/FfmpegVideoIo.cs`,
  `src/Stagecraft.Render/Plain/PlainTakeRenderer.cs`,
  `src/Stagecraft.Render/Plain/SyncProbeAnalyzer.cs`,
  `src/Stagecraft.Cli/Commands/RenderCommand.cs`,
  `tests/Stagecraft.Render.Tests/PlainRenderAndSyncTests.cs`

- [ ] **Step 1: Add `SkiaSharp` to `Directory.Packages.props`, create `Stagecraft.Render` and `Stagecraft.Render.Tests`**
- [ ] **Step 2: Implement `PlainTakeRenderer`, `SyncProbeAnalyzer`, `FfmpegVideoIo`, and `RenderCommand`**
- [ ] **Step 3: Run tests and verify they pass**
- [ ] **Step 4: Commit** — `Add Stagecraft.Render plain renderer, sync probe analyzer and render --plain command`

---

### Task 3: `samples/TargetApp` (Avalonia) and Headless + `RealScreen` Tests

**Files:**
- Modify: `Directory.Packages.props`, `Stagecraft.sln`
- Create: `samples/TargetApp/Stagecraft.TargetApp.csproj`,
  `samples/TargetApp/App.axaml.cs`,
  `samples/TargetApp/MainWindow.cs`,
  `samples/TargetApp/Program.cs`,
  `tests/Stagecraft.Runner.Tests/TargetAppHeadlessTests.cs`,
  `tests/Stagecraft.Runner.Tests/RealScreenIntegrationTests.cs`

- [ ] **Step 1: Create `samples/TargetApp` with tabs, buttons, drag/drop zones, text input, and sync patch**
- [ ] **Step 2: Write headless tests in `TargetAppHeadlessTests.cs` and opt-in `RealScreenIntegrationTests.cs`**
- [ ] **Step 3: Run `dotnet test --filter "Category!=RealScreen"` and `./build.ps1` to verify**
- [ ] **Step 4: Commit** — `Add Avalonia TargetApp sample with headless and opt-in RealScreen tests`
