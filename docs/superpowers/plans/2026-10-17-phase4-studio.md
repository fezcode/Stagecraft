# Phase 4 (`Stagecraft.Studio`) Implementation Plan

## Goal
Implement Stagecraft Studio (`Stagecraft.Studio`, spec 05), the Avalonia 11.3 desktop application unifying project management, `.stage` editing, UIA selector picking, dry-run/rehearse/record controls, live preview scrubbing, and timeline write-back editing:
1. **Project Model (`StudioProject`)**:
   - `stagecraft.json` settings, `.gitignore` (`takes/`, `out/`, `render-cache/`), project directory scaffolding, and 3 starter templates (`feature-demo`, `bugfix-before-after`, `readme-gif`).
2. **Editor & Language Intelligence (`EditorViewModel`)**:
   - Live `StageChecker` diagnostics on every edit, quick fixes from `Diagnostic.Fixes`, context-aware completions (verbs, options, `NameSets`, known UIA targets, `@markers`), hover docs from `StatementRegistry`, document formatting (`StageFormatter`), and `Outline` tree synchronization.
3. **Timeline & Write-Back Editing (`TimelineViewModel`)**:
   - Multi-track view derived from take `events.jsonl` + bound script (`scenes`, `actions`, `cursor`, `camera`, `captions`, `slides`, `effects`).
   - Dragging/resizing render directives (`zoom to`, `caption`, `callout`, `highlight`, `redact`, `slide`) writes updated durations and `at` pins back into the `.stage` script text without re-recording.
   - Live-action drift detector: compares script live actions against the recorded take and surfaces the `"script changed since this take: live actions differ — re-record to apply"` banner when live actions changed.
4. **Live Preview (`PreviewViewModel`)**:
   - Scrubs and renders frames via `FrameCompositor` + `SlideCompositor.RenderSlideDirective` (half-res while scrubbing, full-res when paused) with an LRU frame cache, safe-area/target-rect/cursor-path overlays, and A/B preset comparison.
5. **Picker, Run Controls, Render Queue, Settings & MainWindow (`MainWindow`, `StudioMainViewModel`)**:
   - UIA tree browser + `SelectorProposer` + `MarkersFileEditor` integration, run controls with self-capture monitor guard, render queue, settings, command palette, and headless XUnit tests (`Stagecraft.Studio.Tests`).
