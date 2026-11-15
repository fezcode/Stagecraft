# Stagecraft

Write a demo as a script. Re-shoot it any time. Get a video that looks produced.

<p align="center">
  <a href="docs/media/stagecraft-demo.mp4"><img src="docs/media/stagecraft-demo.gif" alt="Stagecraft demo, made with Stagecraft: a particle title slide, key-point cards, then Stagecraft Studio showing a script, the take it recorded and the render it produced" width="100%"/></a>
</p>

The video above was made with Stagecraft itself: a `.stage` script opened Stagecraft Studio, walked through a
project, and the renderer added the slides, zooms, cursor and captions.
([Full-quality video](docs/media/stagecraft-demo.mp4), [the script](docs/examples/stagecraft-demo.stage).)

## What it does

Hand-made demo videos go stale the moment the app changes. Stagecraft turns a demo into a script you can run again:

1. **Script.** A `.stage` file describes the demo: launch the app, move, click, type, wait for the UI, and mark the
   moments that matter. Targets are found by UI Automation names, window coordinates or picked markers, so the script
   survives layout changes.
2. **Record.** Stagecraft drives the real application and records only its window, with the OS cursor hidden, plus a
   frame-accurate log of every input and directive.
3. **Render.** The renderer turns the raw take into the finished video. Change the look and render again; there is no
   need to record again.

What the renderer adds:

- A vector cursor that leans into its motion, with trails, click ripples and nineteen built-in styles.
- Camera work: smooth zooms that land exactly on time, punch-ins with a little overshoot, slow Ken Burns drifts,
  click pulses, cursor following and automatic zooms around clusters of activity.
- Captions, callouts, keycast pills, highlights, spotlights, annotations and confetti.
- Privacy redaction that follows the element it covers.
- Animated slides between scenes or over the footage: hero, cards, feature, split, steps, grid, stats, code, quote,
  timeline and end layouts, with mesh, gradient and particle backgrounds (drift, warp, sparks, burst, constellation,
  comets).
- Transitions, cuts, speed ramps, chapters, themes and presets, exported to MP4, WebM, GIF or APNG.

## A script

```stage
title  "Atelier — see every pixel"
canvas 1920x1080 fps 60
use preset "screen-studio"
cursor arrow-neon tilt on ripple on

target "atelier" {
  launch r"C:\Apps\Atelier\Atelier.exe" args r"C:\Demo\Gallery\01-aurora.png"
  window title ~ "Atelier"
  ready when window "~Atelier" open
}

scene "Intro" {
  slide cards 4s {
    title "Built for looking"
    background particles constellation
    group { icon lucide:"zap" ; title "Instant." ; body "GPU rendering and buttery zoom." }
    group { icon lucide:"layers" ; title "Every format." ; body "HEIC, AVIF, JPEG XL, SVG and more." }
  }
}

scene "Browse" transition fade 0.4s {
  keycast on
  together {
    caption "Arrow keys flip through the folder" 3s
    sequence { keys right ; wait 1s ; keys right }
  }
  zoom punch (50%, 50%) 1.4x hold 1s
}
```

Made with Stagecraft: the [Atelier](https://github.com/fezcode/Atelier) README video comes from a longer version of
this script ([docs/examples/atelier-demo.stage](docs/examples/atelier-demo.stage)).

## Install

Download `Stagecraft-Setup-<version>.exe` from the [releases](../../releases). It installs the `stagecraft` command
and Stagecraft Studio. Recording, rendering and previews need FFmpeg 6 or newer on the `PATH`; Setup does not
download it.

## Quick start

```powershell
stagecraft check demo.stage          # problems, with positions, codes and suggested fixes
stagecraft slides demo.stage --png   # preview every slide before recording anything
stagecraft run demo.stage            # drive the app and record a take (asks before the mouse moves)
stagecraft render takes/<take> --out out/demo.mp4
```

Press **Ctrl+Alt+Pause** at any time during a run: inputs are released at once and the run stops.

## Command line

```powershell
stagecraft check demo.stage                        # diagnostics with positions, codes and fixes
stagecraft fmt demo.stage                          # canonical formatting (keeps comments)
stagecraft plan demo.stage                         # the timed plan: scenes, statements, estimated times
stagecraft dry-run demo.stage --highlight --yes    # verify targets and conditions without input
stagecraft rehearse demo.stage --speed 2 --yes     # drive the target app without recording
stagecraft run demo.stage --yes                    # record a raw take (raw.mkv + events.jsonl + take.json)
stagecraft takes                                   # list recorded takes
stagecraft pick --target "clockt"                  # inspect UI Automation elements and save markers
stagecraft render takes/<take> --preset screen-studio --out out/demo.mp4
stagecraft slides demo.stage --png --out out/slides
```

`stagecraft <command> --help` lists every option.

## Studio

`Stagecraft.Studio.exe [<project folder>]` is the desktop app: start a project from a template, edit the script
with live problems and quick fixes, follow the timeline (estimated from the script, or timed from a take), preview
take frames, then dry-run, rehearse or record, and render from a queue.

The Studio never drives input itself. Runs go through `stagecraft … --ipc` ([protocol](docs/ipc-protocol.md)), so
the panic key and the window-only capture behave exactly as on the command line. It asks before the mouse moves and
minimizes itself while a run is in progress. `--settings <file>` keeps demos and screenshots out of your real
settings.

## Privacy and safety

- Only the declared window is recorded unless you ask for a monitor or a region, and those need confirmation.
- The OS cursor is never in the recording; the rendered cursor is drawn from the event log.
- `redact` blurs, pixelates or bars a region and follows its element as it moves; `type … secret` is never shown or
  logged.
- Every run arms the panic key and stops processes it launched, never ones it did not start.

## The language

- [docs/language-reference.md](docs/language-reference.md): everything the parser and checker accept (generated
  from the statement registry, so it never drifts).
- [docs/runtime-errors.md](docs/runtime-errors.md): runtime error codes and what to do about them.
- [docs/renderer.md](docs/renderer.md): how a take becomes a video.
- [syntaxes/stage.tmLanguage.json](syntaxes/stage.tmLanguage.json): TextMate grammar for editor highlighting.
- Examples: [clockt merge and drag](docs/examples/clockt-merge-and-drag.stage),
  [Atelier](docs/examples/atelier-demo.stage), [Stagecraft itself](docs/examples/stagecraft-demo.stage).

## Design

| Spec | Topic |
|---|---|
| [00 Overview](docs/specs/2026-10-16-00-overview-design.md) | vision, decisions, architecture, phases, privacy and safety |
| [01 Language](docs/specs/2026-10-16-01-stage-language-design.md) | the `.stage` scripting language |
| [02 Phase 1](docs/specs/2026-10-16-02-phase1-runner-recording-design.md) | runner, app driving, raw recording, take format |
| [03 Phase 2](docs/specs/2026-10-16-03-phase2-renderer-design.md) | renderer: cursor, camera, keycast, captions, effects |
| [04 Phase 3](docs/specs/2026-10-16-04-phase3-hero-slides-design.md) | hero slides |
| [05 Phase 4](docs/specs/2026-10-16-05-phase4-studio-design.md) | the Studio desktop app |

## Build

Requires the .NET 10 SDK (pinned in `global.json`) on Windows.

```powershell
dotnet test                 # unit and headless UI tests (real-mouse tests are opt-in: Category=RealScreen)
./build.ps1                 # build, test and publish the CLI and Studio to dist/win-x64
./installer.ps1 -SkipBuild  # Forge installer: dist/installer/Stagecraft-Setup-<version>.exe
```

## License

MIT. See [LICENSE.txt](LICENSE.txt).
