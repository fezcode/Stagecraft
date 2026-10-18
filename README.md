# Stagecraft

Write a demo as a script. Re-shoot it any time. Get a video that looks produced.

```stage
scene "Merge tabs" {
  slide hero 3s { title "Merge tabs. Move panes." }
  move to tab:"web"
  together {
    drag to tab:"api".middle 0.9s
    caption "drop on the middle to merge" 2s
  }
}
```

Stagecraft drives real Windows applications from `.stage` scripts (targets found by UI Automation names, window
coordinates or picked markers), records only the declared window with the OS cursor hidden plus a frame-accurate
event log, and renders the final video: a vector cursor that rotates toward where it is going, dramatic camera
zooms, keycast and captions, privacy redaction, transitions, and PowerPoint-grade animated hero slides. A desktop
studio (Avalonia) lets you write, pick, rehearse, record, scrub a live preview and render.

**Status:** Phases 1–4 implemented — `.stage` language, runner & raw recording, renderer (cursor tilt, camera springs, EDL, effects), animated hero slides, CLI (`check`, `fmt`, `plan`, `dry-run`, `rehearse`, `run`, `takes`, `pick`, `render`, `slides`), and the `Stagecraft.Studio` desktop app. The specs:

| Spec | Topic |
|---|---|
| [00 Overview](docs/specs/2026-10-16-00-overview-design.md) | vision, decisions, architecture, phases, privacy & safety, open questions |
| [01 Language](docs/specs/2026-10-16-01-stage-language-design.md) | the `.stage` scripting language |
| [02 Phase 1](docs/specs/2026-10-16-02-phase1-runner-recording-design.md) | runner, app driving, raw recording, take format |
| [03 Phase 2](docs/specs/2026-10-16-03-phase2-renderer-design.md) | renderer: cursor, camera, keycast, captions, effects |
| [04 Phase 3](docs/specs/2026-10-16-04-phase3-hero-slides-design.md) | hero slides |
| [05 Phase 4](docs/specs/2026-10-16-05-phase4-studio-design.md) | the Studio desktop app |

Example: [docs/examples/clockt-merge-and-drag.stage](docs/examples/clockt-merge-and-drag.stage).
Everything the parser and checker accept: [docs/language-reference.md](docs/language-reference.md) (generated).
Editor highlighting: [syntaxes/stage.tmLanguage.json](syntaxes/stage.tmLanguage.json) (TextMate grammar).

```powershell
stagecraft check demo.stage                        # diagnostics with positions, codes and fixes
stagecraft fmt demo.stage                          # canonical formatting (keeps comments)
stagecraft plan demo.stage                         # the timed plan: scenes, statements, estimated times
stagecraft dry-run demo.stage --highlight --yes    # verify targets and conditions without input
stagecraft rehearse demo.stage --speed 2 --yes     # drive the target app without recording
stagecraft run demo.stage --yes                    # record raw take (raw.mkv + events.jsonl + take.json)
stagecraft takes                                   # list recorded takes
stagecraft pick --target "clockt"                  # inspect UI Automation elements and save markers
stagecraft render takes/<take> --preset screen-studio --out out/demo.mp4
stagecraft slides demo.stage --png --out out/slides
```

## Studio

`Stagecraft.Studio.exe [<project folder>]` is the desktop app: start a project from a template, edit the script
with live problems and quick fixes, follow the timeline (estimated from the script, or timed from a take), preview
take frames, then dry-run, rehearse or record and render from a queue. It never drives input itself: runs go
through `stagecraft … --ipc` ([protocol](docs/ipc-protocol.md)), so the panic key (Ctrl+Alt+Pause) and the
window-only capture behave exactly as on the command line. Before the mouse moves it asks, and it minimizes itself
while a run is in progress. FFmpeg 6 or newer is needed for recording, rendering and previews.

## Build

Requires the .NET 10 SDK (pinned in `global.json`) on Windows.

```powershell
dotnet test                 # unit & headless UI tests (real-mouse tests are opt-in: Category=RealScreen)
./build.ps1                 # build, test and publish CLI + Studio to dist/win-x64
./installer.ps1 -SkipBuild  # Forge installer → dist/installer/Stagecraft-Setup-<version>.exe
```
