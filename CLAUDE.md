# Stagecraft — working notes for agents

Stagecraft is a scripted demo-video tool for Windows: a `.stage` script drives real applications, the tool records
the raw window plus a precise event log, and a renderer produces a polished video (rotating vector cursor, dramatic
zooms, keycast, captions, effects, animated hero slides). A desktop Studio (Avalonia) wraps it all.

**Read first:** `docs/specs/2026-10-16-00-overview-design.md`, then the spec for the phase you are working on.

## Where the project stands (2026-10-16)

- Created at the end of a clockt session after the owner asked for "a demo recording tool … a domain specific
  language that has seconds, mouse movements, a cursor (different ones), option to show buttons on screen, dramatic
  zooms, slides, effects", and later "this tool must be the most comprehensive tool there is".
- Brainstorming done (superpowers:brainstorming, architectural path). Decisions made **with the owner**:
  record-raw-then-render pipeline (with direction-aware rotating cursor); C# / .NET / Avalonia / SkiaSharp desktop
  app; targets by UI Automation names + window-relative coordinates + picked markers (no image matching);
  "scenes and blocks" script style; PowerPoint-grade hero slides; four phases (runner → renderer → slides → studio).
- Written specs (00–05) and an example script exist. **No code yet.**
- **Next steps, in order:**
  1. The owner reviews the specs (especially overview §9 open questions: name, .NET 10, FFmpeg external,
     CLI-only phase 1, license, audio out of scope, clockt automation names).
  2. Apply requested changes to the specs.
  3. Invoke **superpowers:writing-plans** for **phase 1 only** (spec 02 + the language spec 01), producing
     `docs/superpowers/plans/2026-10-16-phase1-runner-recording.md` (or dated the day it is written).
  4. Owner picks the execution method; implement phase 1 with TDD.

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
