# Phase 1 — runner, app driving, raw recording, event log

Status: **draft for review** (2026-10-16) · Parent: [00 overview](2026-10-16-00-overview-design.md) ·
Language: [01](2026-10-16-01-stage-language-design.md)

**Goal.** `stagecraft run demo.stage` drives a real Windows application through the script and produces a *take*:
a raw video of only the declared window (OS cursor hidden) and an event log on the same clock, precise enough for
phase 2 to draw a cursor exactly where the real one was, frame by frame.

**Exit demo.** Re-shoot the clockt merge-and-drag demo from `docs/examples/clockt-merge-and-drag.stage` using UIA
names (after clockt gains automation names; overview §9 Q7) or markers, and play `raw.mkv` with
`stagecraft render --plain` burning a simple arrow from the event log — the arrow sits on the drop targets with no
visible offset or lag (≤ 1 frame).

---

## 1. Scope

In phase 1:

- `Stagecraft.Lang`: full lexer/parser/AST/validator/formatter/planner for the **entire** language of spec 01
  (render directives and slides parse, validate and plan; they are not rendered).
- `Stagecraft.Timeline`: take/event-log model, reader/writer, timeline math shared later by Render and Studio.
- `Stagecraft.Runner`: target resolution (UIA via FlaUI, coordinates, markers), input injection, window control,
  timing scheduler, synchronisation conditions, safety (panic key, interference detection), orchestration.
- `Stagecraft.Capture`: Windows.Graphics.Capture (WGC) of a window or monitor region with cursor capture disabled,
  QPC-stamped frames, encoding to near-lossless MKV through FFmpeg.
- `Stagecraft.Cli`: `check`, `fmt`, `dry-run`, `rehearse`, `run`, `pick`, `takes`, `render --plain`.
- `samples/TargetApp`: a small Avalonia app with known automation names, used for integration tests and docs.
- TextMate grammar for `.stage`.

Out of phase 1: the real renderer (phase 2), slides (3), Studio (4), audio.

## 2. CLI

```
stagecraft check <script>                      # parse + validate; prints diagnostics; exit 1 on errors
stagecraft fmt <script> [--check]              # format in place, or verify formatting
stagecraft plan <script>                       # print the timed plan (scenes, statements, estimated times)
stagecraft dry-run <script> [--highlight]      # launch/attach targets, resolve every target in order WITHOUT input;
                                               #   --highlight flashes a border around each resolved element (overlay
                                               #   window, never captured since no capture runs)
stagecraft rehearse <script> [--speed 2]       # run with input, no capture; logs timings
stagecraft run <script> [--out takes/] [--yes] [--from <checkpoint>] [--seed N] [--fps 60] [--encoder auto|nvenc|amf|qsv|x264]
stagecraft pick [--target <window>] [--script <script>]   # console marker picker (§9)
stagecraft takes [<dir>]                       # list takes with status/duration/script
stagecraft render --plain <take> [--out file.mp4]          # minimal burn-in render for verifying a take (§10)
stagecraft --version | -v      stagecraft --help | -h      stagecraft <cmd> --help
```

- Exit codes: 0 ok, 1 script/validation error, 2 runtime failure (target not found, timeout), 3 aborted by user
  (panic key / interference), 4 environment error (no FFmpeg, unsupported OS, capture failure).
- Output: human-readable by default, `--json` on `check`, `plan`, `takes` for tooling (Studio will use the library
  directly, not the CLI).
- Before any real-screen action (`dry-run --highlight`, `rehearse`, `run`) the CLI prints a summary — target
  app/window, monitor, capture rectangle, estimated duration, the panic key — and waits for Enter unless `--yes`.

## 3. Architecture

```
Cli ──▶ RunOrchestrator ──┬──▶ TargetHost (launch/attach, place, ready-wait, teardown)
                          ├──▶ CaptureSession (ICaptureSource → FrameStamper → IEncoder)
                          ├──▶ Scheduler (walks Plan, drives executors on the take clock)
                          │       ├── PointerExecutor  ──▶ IInputDriver (SendInput)
                          │       ├── KeyboardExecutor ──▶ IInputDriver
                          │       ├── WindowExecutor   ──▶ IWindowController
                          │       ├── SyncExecutor     ──▶ ITargetResolver / IConditionProbe
                          │       └── DirectiveLogger  (render directives → events)
                          ├──▶ ITargetResolver (Uia | Coordinates | Markers) with caching + retry
                          ├──▶ SafetyMonitor (panic hotkey, LL hooks for human input, cleanup)
                          └──▶ EventLogWriter (events.jsonl) · TakeWriter (take.json, resolved.json, run.log)
```

All Windows-specific services are behind interfaces; `RunOrchestrator` and `Scheduler` are tested with fakes
(`FakeInputDriver` records injected events; `FakeClock` advances deterministically; `FakeCapture` produces
synthetic stamped frames).

## 4. Clock and synchronisation (the core correctness property)

- **Take clock**: `TakeClock` wraps `Stopwatch.GetTimestamp()` (QPC). `t = (qpc - qpcT0) / qpcFrequency`.
- **t0** = the QPC `SystemRelativeTime` of the **first captured frame** (WGC `Direct3D11CaptureFrame.SystemRelativeTime`
  is a `TimeSpan` on the QPC timeline; convert with `QueryPerformanceFrequency`). The orchestrator starts capture,
  waits for the first frame, sets t0, *then* starts the scheduler after a configurable lead-in (default 0.5 s), so
  the video starts with a still frame.
- **Frames → constant frame rate**: WGC delivers frames only when content changes. `FrameStamper` emits a CFR stream
  at the take fps: for each output tick `k` (time `k/fps`), it emits the latest captured frame with timestamp ≤ tick
  (duplicating when nothing changed). Exact per-frame source timestamps are written to `frames.bin` (optional,
  `--frame-index`) for debugging.
- **Events**: every injected input sample is stamped with `TakeClock.Now` *immediately after* `SendInput` returns.
  Because the OS cursor is not captured, the renderer draws it from these samples; there is no visible-cursor sync
  problem, only the app's reaction latency, which is real and fine.
- **Validation**: in tests and in `run --verify`, a *sync probe* scene can be added automatically: the TargetApp
  (or an overlay *inside the captured window* of TargetApp only) flips a colour patch on mouse-down; the checker
  finds the first frame where the patch changed and compares with the event time. Acceptance (signed, revised
  2026-10-18 after measuring): Δ ≥ 0, since a reaction never precedes its cause, and Δ ≤ 2 frames + 35 ms of app
  reaction time (≈ 68 ms at 60 fps). Measured on TargetApp: the app handles the press ~13 ms after its timestamp
  and the repaint reaches the video ~43 ms later (render tick, composition, frame-rate rounding). The RealScreen
  test also checks each half on the shared QPC clock (TargetApp logs it): press → app ≤ 1 frame + 10 ms, and
  app → video ≤ 3 frames.

## 5. Components in detail

### 5.1 TargetHost

- `launch`: `Process.Start` with `UseShellExecute=false`, `WorkingDirectory`, environment overrides (`env`), args.
  Interpolations: `{take}` (take folder), `{run-id}` (short id), `{script-dir}`.
- Find the window: poll `EnumWindows` for a visible top-level window matching `title`(=/~) and/or `process` name and
  (when launched) the launched PID or its descendants (job object / parent PID walk), timeout 20 s default.
- `place`: `SetWindowPos` with physical coordinates of the chosen monitor's **work area** origin + offset;
  restore if minimized/maximized first; verify the resulting rect (DWM extended frame bounds via
  `DwmGetWindowAttribute(DWMWA_EXTENDED_FRAME_BOUNDS)`), retry once.
- `ready when`: evaluate the condition (spec 01 §7.5) until true or timeout.
- Teardown (`close on finish`): close what was launched — `WM_CLOSE`, wait 3 s, then kill the process tree. Never
  touch processes not launched by this run (the clockt lesson: only stop the Debug instance's processes, never the
  user's installed one).
- Records target metadata in `take.json`: exe path, file version, PID, window title, class, rect, DPI.

### 5.2 Target resolution

`ITargetResolver.Resolve(TargetExpr, ResolveContext) → ResolvedTarget { Point screenPx; Rect? screenRect; string
description; ElementInfo? element }`.

- **UiaResolver** (FlaUI.UIA3): root = the target window's `AutomationElement` (`FromHandle`). Builds a
  `ConditionFactory` condition from the selector (Name/AutomationId/ControlType/ClassName/HelpText); regex names are
  matched client-side after a broad `FindAll(TreeScope.Descendants, type condition)`. Chains (`>`/`>>`) walk scopes.
  Applies per-target `role`/`part` overrides from the script. Uses `BoundingRectangle` (physical px, already
  per-monitor-DPI correct for a PMv2-aware process). Skips offscreen elements (`IsOffscreen`) unless `#n` targets them.
  Caches the window root; never caches elements across statements (UI changes).
- **CoordinateResolver**: window-relative px/dp/% → screen px using the window's current extended frame rect and its
  monitor DPI (`GetDpiForWindow`).
- **MarkerResolver**: evaluates marker expressions (which may reference UI selectors).
- **Anchors/offsets** applied after resolution (spec 01 §5.5).
- **Retry** loop with `target-timeout`; **suggestions** on failure: collect all Names under the root, rank by
  Levenshtein and prefix similarity, include top 5 in the diagnostic.
- Every resolution is appended to `resolved.json` with statement id, selector text, matched element info (name, id,
  type, class, runtime id), rect, the time, and the number of retries.

### 5.3 Input driver

- `SendInput` with `MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK`, coordinates normalised to
  0..65535 over the virtual desktop (`GetSystemMetrics(SM_XVIRTUALSCREEN…)`), with rounding that maps back to the
  exact intended physical pixel (verify with `GetCursorPos` in debug builds).
- Buttons: `LEFTDOWN/UP`, `RIGHTDOWN/UP`, `MIDDLEDOWN/UP`; double-click spaced by half of `GetDoubleClickTime()`;
  wheel: `MOUSEEVENTF_WHEEL/HWHEEL` with `WHEEL_DELTA` multiples.
- Keyboard: virtual keys with scan codes (`MapVirtualKey`) for chords; `KEYEVENTF_UNICODE` for `type` text;
  extended-key flag for arrows/ins/del/home/end/pgup/pgdn/right ctrl/alt.
- **Path sampler**: generates points along `straight|arc|human` paths with the easing, at `sample-rate` (default
  240 Hz) using a high-resolution waitable timer (`CreateWaitableTimerExW` with
  `CREATE_WAITABLE_TIMER_HIGH_RESOLUTION`) — **not** `Thread.Sleep`, whose 15.6 ms granularity made the hand-made
  video's glides coarse.
- Foreground: before keyboard input, ensure the target window is foreground (`AllowSetForegroundWindow`,
  `AttachThreadInput` trick, verify with `GetForegroundWindow`); fail with a clear error if Windows refuses.
- UIPI: if the target runs elevated and Stagecraft does not, input is blocked — detect (`IsProcessElevated`
  comparison) and fail early with an explanation.

### 5.4 Scheduler

- Walks the `Plan` (spec 01 §13) on the take clock. Each node: `await executor.Run(node, ct)`; `together` runs
  children concurrently with `Task.WhenAll` but **input is serialised** through one `InputQueue` (only one pointer
  path at a time — a validation error catches two concurrent pointer actions in one `together`; keyboard + pointer
  in parallel is allowed, e.g. hold shift while dragging).
- `at` pins: wait until the pinned time; if late, log a warning event with the lateness.
- `speed` applies to authored durations.
- Emits `step.begin/end` events with the statement id, source span and label for every node (Studio timeline and
  error reporting use these).
- On exception: stop, release inputs, finish the take as `failed` with the error and the source span.

### 5.5 Safety monitor

- Registers the panic hotkey (`RegisterHotKey`, default `Ctrl+Alt+Pause`) on a dedicated message-loop thread.
- Installs `WH_MOUSE_LL` / `WH_KEYBOARD_LL` hooks; events without `LLMHF_INJECTED`/`LLKHF_INJECTED` are human
  interference → `on-interference pause` (default: pause the scheduler, show a console prompt "Resume? [r]esume /
  [a]bort") or `abort`. Mouse jitter under 3 px within 100 ms is ignored (desk vibration).
- On any exit path: release all buttons and modifiers that the driver believes are down (it tracks state), stop
  capture, flush logs.

### 5.6 Capture

- **Source**: Windows.Graphics.Capture.
  - Window: `IGraphicsCaptureItemInterop::CreateForWindow(hwnd)`; monitor: `CreateForMonitor(hmonitor)`; region =
    monitor capture + crop.
  - `GraphicsCaptureSession.IsCursorCaptureEnabled = false` (**OS cursor hidden**),
    `IsBorderRequired = false` (Windows 11; on Windows 10 the yellow border is outside the window content and is not
    captured, note it in docs).
  - `Direct3D11CaptureFramePool.CreateFreeThreaded`, BGRA8, 2–3 buffers; size changes handled by recreating the pool
    (window resize mid-take is logged and the encoder letterboxes to the initial size — resizes during a take are
    discouraged, warning STG0702).
  - D3D11 device via **Vortice.Direct3D11/DXGI**; frames copied to a staging texture and mapped, or (preferred)
    passed to FFmpeg hardware encoders via a CPU copy at first (simple, adequate at 1440p60); a zero-copy path is a
    later optimisation.
- **Encoder**: `ffmpeg` child process, raw BGRA frames over stdin (`-f rawvideo -pix_fmt bgra -s WxH -r fps -i -`),
  output `raw.mkv`:
  - `auto` picks the first available of `h264_nvenc -preset p4 -tune ll -rc constqp -qp 16`, `h264_amf`, `h264_qsv`,
    else `libx264 -preset ultrafast -crf 14`. Pixel format `yuv444p` when the encoder supports it (sharp text),
    else `yuv420p`.
  - Back-pressure: bounded frame queue (e.g. 30 frames); if full, log `capture.drop` events (must be zero in the
    exit demo).
- **FFmpeg discovery**: `--ffmpeg <path>`, `STAGECRAFT_FFMPEG` env, config file, then PATH. Version ≥ 6.0 checked
  via `ffmpeg -version`; capability probe via `-encoders`.
- **Privacy preflight**: for `capture monitor|region`, grab one frame, save `preflight.png` into the take folder,
  print its path and require confirmation (unless `--yes`). For `capture window`, the window-only capture is
  inherently scoped; preflight is optional (`--preflight`).

### 5.7 Directive logger

Render directives (spec 01 §8) take their scheduled time; the logger writes them as events with all arguments,
resolving their targets at that instant (so `zoom to pane:"worker".header` records the header rect at that moment;
`redact` with tracking records the rect again on every resolver tick — default 10 Hz — while active).

## 6. Take format (public contract)

### 6.1 Folder

Named `<yyyy-MM-dd_HH-mm-ss>_<script-slug>[_<label>]` inside `--out` (default `takes/` next to the script).
Status file semantics: `take.json.status` ∈ `recording | complete | failed | aborted`.

### 6.2 `take.json`

```json
{
  "format": "stagecraft.take/1",
  "stagecraftVersion": "0.1.0",
  "createdUtc": "2026-10-16T14:32:05Z",
  "status": "complete",
  "script": { "path": "demo.stage", "sha256": "…", "copy": "script.stage" },
  "clock": { "kind": "qpc", "frequency": 10000000, "t0Qpc": 123456789012 },
  "video": { "file": "raw.mkv", "width": 1600, "height": 960, "fps": 60, "frames": 2066,
             "encoder": "h264_nvenc", "pixelFormat": "yuv444p", "cursorCaptured": false },
  "capture": { "kind": "window", "hwnd": "0x1F0A2C", "title": "clockt", "process": "clockt.exe",
               "rectScreen": [4320, 500, 1600, 960], "monitor": { "index": 2, "device": "\\\\.\\DISPLAY2",
               "rect": [3840, 287, 2560, 1440], "dpi": 96 } },
  "targets": [ { "name": "clockt", "exe": "D:\\Apps\\clockt\\clockt.exe", "fileVersion": "0.5.27.0", "pid": 4242 } ],
  "duration": 34.43,
  "seed": 42,
  "audio": null,
  "warnings": []
}
```

### 6.3 `events.jsonl`

One JSON object per line, ordered by `t`. Common fields: `t` (seconds, double), `type`, optional `step` (statement
id), optional `src` (`"line:col"`). Coordinates: `x`,`y` in **capture-space pixels** (relative to the captured
frame's top-left; this is what the renderer needs) plus `sx`,`sy` screen px for debugging.

| type | fields | notes |
|---|---|---|
| `take.begin` | canvas, fps | t = 0 |
| `scene.begin` / `scene.end` | name, index | |
| `step.begin` / `step.end` | step, label, verb, src, status | status: ok/failed/late |
| `pointer.move` | x, y, sx, sy | every injected sample (≈240 Hz during motion) |
| `pointer.down` / `pointer.up` | button, x, y | |
| `pointer.wheel` | dx, dy, x, y | |
| `key.down` / `key.up` | key (canonical name), vk, chord?, display | display e.g. "Ctrl+Shift+P"; secrets as "•••" |
| `text.typed` | text, display | one per `type` statement (in addition to key events) |
| `target.resolved` | step, selector, rect [x,y,w,h], point [x,y], element {name,id,type,class} | capture space |
| `window.moved` | rect | target window moved/resized |
| `directive` | name, args {…}, duration, rect?, point? | all render directives (cursor/zoom/caption/keycast/highlight/redact/transition/effect/slide/chapter/beat/cut/speed-ramp) |
| `track.rect` | id, rect | tracked rect updates for active redact/highlight |
| `wait` | kind, condition?, actual | how long a wait really took |
| `log` | message | `log` statements |
| `warning` / `error` | code, message | |
| `capture.drop` | count | must be absent in good takes |
| `take.end` | status | |

The schema is versioned (`format` in take.json). `Stagecraft.Timeline` provides typed records, a streaming reader,
and query helpers (`CursorAt(t)` with interpolation between samples, `ActiveDirectives(t)`, `Scenes()`).

### 6.4 `resolved.json`

Array of `{ step, selector, at, retries, element {name, automationId, controlType, className, runtimeId},
rectScreen, rectCapture, point }` — for debugging and for the Studio to show what each line hit.

## 7. Errors and messages (examples)

```
demo.stage:14:5  error STG2101  ui:"Merge in" not found in window "clockt" after 3.0s
                 did you mean: "Merge Into" (menu item), "Merge" (button)
demo.stage:22:3  error STG2203  Windows refused to focus "clockt" (foreground lock). Click the window once, then retry.
run aborted (exit 3): human mouse movement detected at 12.48s; take kept as aborted: takes/2026-10-16_…
```

## 8. Testing strategy

| Layer | Tests | Runs by default |
|---|---|---|
| Lang | lexer/parser/validator/formatter unit tests; golden diagnostics; round-trip format; planner timing | yes |
| Timeline | read/write round-trip; `CursorAt` interpolation; schema versioning | yes |
| Runner (fakes) | scheduler ordering/together/at/speed; executors produce exact `FakeInputDriver` sequences; retry/timeout; safety cleanup releases held inputs; interference pause/abort | yes |
| Capture (fakes) | FrameStamper CFR duplication/drop math with synthetic timestamps; encoder argument building; ffmpeg discovery | yes |
| Integration (real screen) | drive `samples/TargetApp` with real input and capture; sync probe ≤ 1 frame; UIA selectors incl. role overrides; window placement on a chosen monitor | **no** — `[Trait("Category","RealScreen")]`, run explicitly with `--filter Category=RealScreen`; announce before running (it moves the mouse) |

`samples/TargetApp`: an Avalonia window with: buttons with names, a list with items, tabs, a draggable item and drop
zones that report drops, a text field, a context menu, a sync patch that changes colour on mouse-down, and a
"slow ready" mode (appears after 2 s) to test `ready when`.

## 9. Marker picker (CLI)

`stagecraft pick --target "clockt" --script demo.stage`:

- Console instructions: "Hover over a point and press **F8** to capture; **F9** to capture the element under the
  cursor as a selector; **Esc** to finish."
- On F8: prompt for a marker name, store window-relative coordinates (`marker @name = (x, y)`).
- On F9: inspect the UIA element under the cursor (`AutomationElement.FromPoint`), propose the shortest unique
  selector (`ui:"Name"` if unique in the window, else `ui[type=…, name=…]`, else with `#n`, else with a parent
  chain), and print it (also offer to save as a marker referencing the selector).
- Writes/updates `<script>.markers.stage` (sorted, formatted).
- A transparent click-through overlay draws a crosshair and the hovered element's rectangle (top-most layered
  window). The overlay is never part of a take (no capture runs during pick).

## 10. Minimal plain render (`render --plain`)

To verify takes before phase 2 exists: decode `raw.mkv` with FFmpeg to BGRA frames, draw a simple 2× arrow at
`CursorAt(t)` using SkiaSharp (this is a tiny precursor of `Stagecraft.Render`, kept in `Stagecraft.Render.Plain`
or as the first slice of the phase 2 project), draw a red dot on `pointer.down`, re-encode to MP4. No zoom, no
captions.

## 11. Implementation order (suggested slices for the plan)

1. Solution skeleton, analyzers, `--version/--help`, and the release tooling required by `AGENTS.md`, modelled
   on clockt's: `version.ps1` (bump/verify), `build.ps1` (build, test excluding `Category=RealScreen`, publish
   self-contained to `dist/win-x64`), `installer.ps1` + `forge.toml` (Forge installer
   `dist/installer/Stagecraft-Setup-<v>.exe`, pruning superseded installers).
2. Lang: lexer → parser (structure + live verbs) → diagnostics → validator/registry → formatter → planner. Then the
   render-directive and slide verbs (parse/validate only).
3. Timeline: event/take models, writer/reader, `CursorAt`.
4. Runner core with fakes: scheduler, executors, input queue, safety cleanup.
5. Windows services: input driver (SendInput + high-res timer path sampler), window controller, target host.
6. UIA resolver (FlaUI) + coordinate/marker resolvers + suggestions; `dry-run --highlight`.
7. Capture: WGC source + FrameStamper + FFmpeg encoder; preflight; `run` end-to-end.
8. TargetApp + RealScreen integration tests incl. sync probe.
9. `pick`; `render --plain`; `takes`; TextMate grammar.
10. Exit demo: re-shoot clockt merge-and-drag; review frames for correctness and privacy.

## 12. Dependencies (proposed)

| Package | Use |
|---|---|
| FlaUI.UIA3 | UI Automation client |
| Vortice.Direct3D11, Vortice.DXGI | D3D11 device/textures for WGC |
| Microsoft.Windows.CsWinRT / TFM `net10.0-windows10.0.19041.0` | Windows.Graphics.Capture projections |
| SkiaSharp | plain render (and phase 2) |
| System.CommandLine | CLI |
| xunit, FluentAssertions (or Shouldly), Verify (snapshot tests for diagnostics/format) | tests |
| Avalonia 11.3 | TargetApp (and phase 4) |

External: FFmpeg ≥ 6.0 (`ffmpeg.exe`).
