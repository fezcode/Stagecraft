# Phase 1b — timeline take/event model and runner core with fakes — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or
> superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [x]`) syntax for tracking.

**Goal:** Build `Stagecraft.Timeline` (take manifest, resolved log, streaming JSONL event log, timeline query helpers)
and `Stagecraft.Runner` core (timing clock, path/easing math, input queue, safety monitor, scheduler and live/render
executors), completely unit-tested against deterministic fakes without touching the real screen.

**Architecture:** `Stagecraft.Timeline` (`net10.0`, platform-neutral) defines the public take contract of spec 02 §6
(`take.json`, `events.jsonl` with 22 polymorphic event types, `resolved.json`), take folder naming, and query helpers
(`CursorAt(t)`, `ActiveDirectives(t)`, `Scenes()`). `Stagecraft.Runner` (`net10.0-windows10.0.19041.0`) defines clean
interfaces (`ITakeClock`, `IInputDriver`, `ITargetResolver`, `IWindowController`, `IConditionProbe`, `IShellRunner`,
`ICaptureSource`) and implements the scheduler, path sampler (straight, arc, human with deterministic seed), easing
curves, serialized `InputQueue`, `SafetyMonitor` (held-input cleanup on every exit path, human interference
pause/abort, panic stop), and executors for pointer, keyboard, window/app, sync, and render directives.

**Tech Stack:** .NET 10 (SDK 10.0.101), C# latest, `System.Text.Json`, xunit 2.9.3 (plain `Assert`).

**Spec:** `docs/specs/2026-10-16-02-phase1-runner-recording-design.md` §3 (architecture), §4 (clock & sync),
§5.1–5.5 & §5.7 (executors, scheduler, safety, directives), §6 (take format), §8 (testing), §11 slices 3–4;
`docs/specs/2026-10-16-00-overview-design.md` §4 (layout), §6.1–6.6 (privacy, safety, determinism, quality bar);
`docs/specs/2026-10-16-01-stage-language-design.md` §4 (time model), §7 (live actions), §8 (render directives).

**Phase 1 plan sequence:**

| Plan | Content (spec 02 §11 slices) |
|---|---|
| 1a (done) | slice 1 skeleton + release tooling; slice 2 Lang; TextMate grammar; `check`/`fmt`/`plan` |
| **1b (this)** | slice 3 Timeline; slice 4 runner core with fakes (scheduler, executors, input queue, safety cleanup) |
| 1c | slices 5–6: SendInput driver + high-res path sampler, window controller, target host, UIA/coordinate/marker resolvers, `dry-run --highlight`, `rehearse` |
| 1d | slice 7: WGC capture, FrameStamper, FFmpeg encoder, preflight, `run` end-to-end, `takes` |
| 1e | slices 8–10: TargetApp + RealScreen tests + sync probe, `pick`, `render --plain`, exit demo |

## Decisions taken in this plan

- **Polymorphic JSONL serialisation**: `TakeEvent` uses `[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]`
  and `[JsonDerivedType]` attributes for all 22 event types in spec 02 §6.3, with a custom property ordering or
  converter arrangement so `"t"` and `"type"` serialize cleanly on a single line (`WriteIndented = false`), round-trip
  losslessly, and omit null optional properties (`WhenWritingNull`).
- **`CursorAt(t)` interpolation**: Piecewise linear interpolation between bracketing `pointer.move` samples (and
  clamped to the first/last sample outside their range). At 240 Hz sampling, samples are ~4.17 ms apart and already
  follow eased Bézier paths; linear interpolation in `Timeline` is exact to sub-pixel precision while keeping
  `Stagecraft.Timeline` free of phase 2's Catmull-Rom track pre-pass.
- **`ActiveDirectives(t)`**: Evaluates every `directive` event at time `t`:
  - Explicit `Duration > 0`: active on `[e.T, e.T + e.Duration)`.
  - Scope `"scene"` (e.g. `blur … scene`, `redact … scene`): active from `e.T` until the enclosing scene's `scene.end`
    (or end of take if still open).
  - Scope `"take"`: active from `e.T` until `take.end` (or `double.PositiveInfinity`).
  - `until` time point (`Args["until"]` + `Args["untilFromTake"]`): active from `e.T` until that target time.
  - Paired state directives: `follow cursor` is active from its `e.T` until a subsequent `follow off` (or `take.end`);
    `keycast` with `enabled = true` is active until `keycast` with `enabled = false`; `cursor hide` is active until
    `cursor show`; `cursor` style is active until the next `cursor` style directive.
- **Deterministic `human` path**: Uses a lightweight xorshift64* PRNG seeded from `HashCode` / FNV-1a of
  `(takeSeed, stepIndex)` so the overshoot (2.5% of distance along travel direction during `[0.7, 0.9]` settling to 0
  at `1.0`) and smooth micro-jitter (≤ 1.5 px, zero at `u = 0` and `u = 1`) are 100% repeatable for a given seed and
  always land on the exact target pixel at `u = 1`.
- **Arc side selection**: A quadratic Bézier control point is offset perpendicular to `end - start` by 8% of distance.
  If a `captureBounds` rect is supplied and the default side pushes the midpoint outside the bounds while the opposite
  side stays inside, it flips to the opposite side (spec 01 §7.1: "side chosen to avoid crossing the window edge").
- **Speed scaling**: Authored durations on live actions and blocking render directives are divided by the effective
  `speed` (`script.Header.Speed * cliSpeedMultiplier`). Wait-until timeouts, target resolution timeouts, and `at` pin
  target times are **not** scaled by `speed` (spec 01 §4).
- **InputQueue serialisation**: Pointer operations acquire an async pointer lock; keyboard operations acquire an async
  keyboard lock. Inside `together`, a `hold-key` can hold a modifier on the keyboard channel while a `drag` moves the
  pointer on the pointer channel simultaneously, whereas two accidental pointer paths never interleave samples.

## Global Constraints

- .NET 10 SDK 10.0.101; C# `latest`; `Nullable` enable; `TreatWarningsAsErrors` true; .NET analyzers on.
- `Stagecraft.Timeline` targets `net10.0` and must have **zero** Windows-specific dependencies.
- `Stagecraft.Runner` targets `net10.0-windows10.0.19041.0` and references `Stagecraft.Lang` and `Stagecraft.Timeline`.
- `Stagecraft.Cli` references `Stagecraft.Timeline` and `Stagecraft.Runner`.
- Tests use plain xunit `Assert`. No test in plan 1b touches the real mouse, keyboard, or windows.
- `build.ps1` must stay green and pass all tests with `--filter "Category!=RealScreen"`.
- One clear purpose per file; split files past ~400 lines.
- Commits: plain title + body, **no attribution trailers**, committed via `git commit -F <file>` after each task.

## Review Focus

1. **All 22 event types from spec 02 §6.3**: every row in the table (`take.begin`, `scene.begin`, `scene.end`,
   `step.begin`, `step.end`, `pointer.move`, `pointer.down`, `pointer.up`, `pointer.wheel`, `key.down`, `key.up`,
   `text.typed`, `target.resolved`, `window.moved`, `directive`, `track.rect`, `wait`, `log`, `warning`, `error`,
   `capture.drop`, `take.end`) must have a strongly-typed record and round-trip through JSONL (Task 1 & Task 2).
2. **Privacy of `type secret`**: `type "pw" secret` must inject the real characters to `IInputDriver.UnicodeChar`, but
   the event log (`key.down`/`key.up`/`text.typed`) and `run.log` must record only `"•••"`, never the secret string
   (Task 5).
3. **Guaranteed input cleanup**: if an executor throws, a `fail` statement runs, a panic hotkey fires, or interference
   aborts the run, every mouse button and keyboard key that `IInputDriver` pressed and has not yet released is
   released in reverse order, and `take.json` status is updated to `failed` or `aborted` (Task 4 & Task 7).
4. **Coordinate spaces**: `IInputDriver` receives **screen physical pixels** (`sx, sy`); `events.jsonl` records both
   capture-relative pixels (`x, y = sx - captureRect.X, sy - captureRect.Y`) and screen pixels (`sx, sy`) on
   `pointer.move` and capture-relative rects/points on `target.resolved` and `directive` (Task 5 & Task 6).
5. **Tracked directives (`redact` / `highlight` / `blur`)**: while a tracked directive is active on a target selector,
   the directive logger samples the target's current rect at 10 Hz (every 100 ms on the take clock) and writes
   `track.rect` events (Task 6).

---

## File structure

```
Stagecraft/
├── Stagecraft.sln                              # add Timeline, Runner, Timeline.Tests, Runner.Tests
├── src/
│   ├── Stagecraft.Timeline/
│   │   ├── Stagecraft.Timeline.csproj          # net10.0, platform-neutral
│   │   ├── Geometry.cs                         # PixelPoint, PixelRect, FractionalPoint
│   │   ├── TakeManifest.cs                     # TakeManifest, TakeStatus, ScriptRef, ClockInfo, VideoInfo, CaptureInfo, MonitorInfo, TargetMetadata
│   │   ├── TakeFolderNaming.cs                 # TakeFolderNaming (slug + timestamp + status helpers)
│   │   ├── ResolvedTargetRecord.cs             # ResolvedTargetRecord, ElementMetadata (resolved.json)
│   │   ├── Events/
│   │   │   ├── TakeEvent.cs                    # abstract TakeEvent + lifecycle/scene/step/log/warning/error/drop events
│   │   │   ├── InputEvents.cs                  # pointer.move/down/up/wheel, key.down/up, text.typed
│   │   │   └── DirectiveEvents.cs              # target.resolved, window.moved, directive, track.rect, wait
│   │   ├── Serialization/
│   │   │   ├── TimelineJsonContext.cs          # JsonSerializerOptions + converters
│   │   │   ├── EventLogWriter.cs               # streaming JSONL writer (thread-safe)
│   │   │   ├── EventLogReader.cs               # streaming JSONL reader
│   │   │   └── TakeIo.cs                       # read/write take.json and resolved.json
│   │   └── Queries/
│   │       └── TakeTimeline.cs                 # CursorAt(t), ActiveDirectives(t), Scenes()
│   └── Stagecraft.Runner/
│       ├── Stagecraft.Runner.csproj            # net10.0-windows10.0.19041.0
│       ├── Abstractions/
│       │   ├── ITakeClock.cs                   # ITakeClock, QpcTakeClock
│       │   ├── IInputDriver.cs                 # IInputDriver, MouseButton, VirtualKeyMap
│       │   ├── ITargetResolver.cs              # ITargetResolver, ResolveContext, ResolvedTarget
│       │   ├── IWindowController.cs            # IWindowController, IConditionProbe, IShellRunner, WindowBounds
│       │   └── ICaptureSource.cs               # ICaptureSource, CapturedFrame
│       ├── Motion/
│       │   ├── Easings.cs                      # linear, ease-in, ease-out, ease-in-out, smoothstep, expo-out, back-out
│       │   └── PathSampler.cs                  # AutoDuration, Straight, Arc, Human path sampling
│       ├── Safety/
│       │   ├── InputStateTracker.cs            # tracks held buttons and keys, releases all on cleanup
│       │   ├── InputQueue.cs                   # serialises pointer and keyboard streams across concurrent tasks
│       │   └── SafetyMonitor.cs                # panic stop, interference jitter filter + pause/abort, cleanup
│       ├── Execution/
│       │   ├── ExecutionContext.cs             # runtime state, settings, coordinate conversion, event emission
│       │   ├── PointerExecutor.cs              # move, click, double/right/middle-click, press, release, drag, hover, scroll
│       │   ├── KeyboardExecutor.cs             # keys, type (incl. secret), hold-key
│       │   ├── WindowExecutor.cs               # focus, maximize, restore, minimize, place, launch, close, run
│       │   ├── SyncExecutor.cs                 # wait, wait until
│       │   ├── DirectiveLogger.cs              # render directives + 10 Hz track.rect sampler
│       │   ├── Scheduler.cs                    # walks Plan, scenes, sequence, together, repeat, at pins, speed, checkpoints
│       │   └── RunOrchestrator.cs              # coordinates take lifecycle, clock, scheduler, safety, take.json/events.jsonl/resolved.json
│       └── Fakes/
│           ├── FakeClock.cs                    # deterministic clock advancing on DelayAsync
│           ├── FakeInputDriver.cs              # records exact InjectedInput sequence with timestamps
│           └── FakeServices.cs                 # FakeTargetResolver, FakeWindowController, FakeConditionProbe, FakeShellRunner, FakeCaptureSource
└── tests/
    ├── Stagecraft.Timeline.Tests/
    │   ├── Stagecraft.Timeline.Tests.csproj
    │   ├── TakeManifestTests.cs
    │   ├── EventLogSerializationTests.cs
    │   └── TakeTimelineQueryTests.cs
    └── Stagecraft.Runner.Tests/
        ├── Stagecraft.Runner.Tests.csproj
        ├── MotionTests.cs
        ├── SafetyAndQueueTests.cs
        ├── ExecutorTests.cs
        └── SchedulerAndOrchestratorTests.cs
```

---

### Task 1: `Stagecraft.Timeline` project, take manifest, folder naming, and event records

**Files:**
- Create: `src/Stagecraft.Timeline/Stagecraft.Timeline.csproj`,
  `src/Stagecraft.Timeline/Geometry.cs`,
  `src/Stagecraft.Timeline/TakeManifest.cs`,
  `src/Stagecraft.Timeline/TakeFolderNaming.cs`,
  `src/Stagecraft.Timeline/ResolvedTargetRecord.cs`,
  `src/Stagecraft.Timeline/Events/TakeEvent.cs`,
  `src/Stagecraft.Timeline/Events/InputEvents.cs`,
  `src/Stagecraft.Timeline/Events/DirectiveEvents.cs`,
  `tests/Stagecraft.Timeline.Tests/Stagecraft.Timeline.Tests.csproj`,
  `tests/Stagecraft.Timeline.Tests/TakeManifestTests.cs`
- Modify: `Stagecraft.sln`, `src/Stagecraft.Cli/Stagecraft.Cli.csproj`

**Interfaces:**
- `TakeManifest`: `Format = "stagecraft.take/1"`, `StagecraftVersion`, `CreatedUtc`, `Status` (`TakeStatus`:
  `Recording`, `Complete`, `Failed`, `Aborted`), `Script` (`ScriptRef`: `Path`, `Sha256`, `Copy`), `Clock`
  (`ClockInfo`: `Kind`, `Frequency`, `T0Qpc`), `Video` (`VideoInfo`?), `Capture` (`CaptureInfo`?), `Targets`
  (`IReadOnlyList<TargetMetadata>`), `Duration`, `Seed`, `Audio`, `Warnings` (`IReadOnlyList<string>`).
- `TakeFolderNaming.FormatFolderName(DateTime utcOrLocal, string scriptPath, string? label = null)` →
  `"<yyyy-MM-dd_HH-mm-ss>_<script-slug>[_<label>]"`, slugifying non-alphanumeric runs to `-` (lowercase, trimmed).
- `TakeEvent` hierarchy covering all 22 types in spec 02 §6.3:
  1. `TakeBeginEvent` (`take.begin`: `Canvas` `[w,h]`, `Fps`)
  2. `SceneBeginEvent` (`scene.begin`: `Name`, `Index`, `Hidden`)
  3. `SceneEndEvent` (`scene.end`: `Name`, `Index`)
  4. `StepBeginEvent` (`step.begin`: `Verb`, `Label`, `Status`?)
  5. `StepEndEvent` (`step.end`: `Verb`, `Label`, `Status`: `"ok" | "failed" | "late"`)
  6. `PointerMoveEvent` (`pointer.move`: `X`, `Y`, `Sx`, `Sy`)
  7. `PointerDownEvent` (`pointer.down`: `Button`, `X`, `Y`, `Sx`, `Sy`)
  8. `PointerUpEvent` (`pointer.up`: `Button`, `X`, `Y`, `Sx`, `Sy`)
  9. `PointerWheelEvent` (`pointer.wheel`: `Dx`, `Dy`, `X`, `Y`, `Sx`, `Sy`)
  10. `KeyDownEvent` (`key.down`: `Key`, `Vk`, `Chord`, `Display`)
  11. `KeyUpEvent` (`key.up`: `Key`, `Vk`, `Chord`, `Display`)
  12. `TextTypedEvent` (`text.typed`: `Text`, `Display`)
  13. `TargetResolvedEvent` (`target.resolved`: `Selector`, `Rect` `[x,y,w,h]`?, `Point` `[x,y]`, `Element` `ElementMetadata`?)
  14. `WindowMovedEvent` (`window.moved`: `Rect` `[x,y,w,h]`)
  15. `DirectiveEvent` (`directive`: `Name`, `Args` `IReadOnlyDictionary<string, JsonElement>`, `Duration`?, `Rect`?, `Point`?)
  16. `TrackRectEvent` (`track.rect`: `Id`, `Rect` `[x,y,w,h]`)
  17. `WaitEvent` (`wait`: `Kind`, `Condition`?, `Actual`)
  18. `LogEvent` (`log`: `Message`)
  19. `WarningEvent` (`warning`: `Code`, `Message`)
  20. `ErrorEvent` (`error`: `Code`, `Message`)
  21. `CaptureDropEvent` (`capture.drop`: `Count`)
  22. `TakeEndEvent` (`take.end`: `Status`)

- [x] **Step 1: Create projects, add to solution, write failing tests in `TakeManifestTests.cs`**

```csharp
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Xunit;

namespace Stagecraft.Timeline.Tests;

public class TakeManifestTests
{
    [Fact]
    public void Folder_naming_slugifies_script_and_optional_label()
    {
        var dt = new DateTime(2026, 10, 16, 14, 32, 5, DateTimeKind.Utc);
        Assert.Equal(
            "2026-10-16_14-32-05_clockt-merge-and-drag",
            TakeFolderNaming.FormatFolderName(dt, @"D:\demos\clockt — Merge & Drag!.stage"));
        Assert.Equal(
            "2026-10-16_14-32-05_demo_take-2",
            TakeFolderNaming.FormatFolderName(dt, "demo.stage", "Take #2"));
    }

    [Fact]
    public void Manifest_defaults_to_schema_version_stagecraft_take_1()
    {
        var manifest = new TakeManifest
        {
            StagecraftVersion = "0.1.0",
            CreatedUtc = "2026-10-16T14:32:05Z",
            Status = TakeStatus.Recording,
            Script = new ScriptRef("demo.stage", "abc123", "script.stage"),
            Clock = new ClockInfo("qpc", 10_000_000, 123456789012),
        };
        Assert.Equal("stagecraft.take/1", manifest.Format);
        Assert.Equal(TakeStatus.Recording, manifest.Status);
    }

    [Fact]
    public void All_twenty_two_event_types_expose_their_spec_discriminator()
    {
        TakeEvent[] events =
        [
            new TakeBeginEvent { T = 0, Canvas = [1920, 1080], Fps = 60 },
            new SceneBeginEvent { T = 0, Name = "Intro", Index = 0 },
            new SceneEndEvent { T = 1, Name = "Intro", Index = 0 },
            new StepBeginEvent { T = 0.1, Step = "s1", Verb = "move", Src = "3:3" },
            new StepEndEvent { T = 0.5, Step = "s1", Verb = "move", Src = "3:3", Status = "ok" },
            new PointerMoveEvent { T = 0.2, X = 10, Y = 20, Sx = 110, Sy = 220 },
            new PointerDownEvent { T = 0.5, Button = "left", X = 10, Y = 20, Sx = 110, Sy = 220 },
            new PointerUpEvent { T = 0.6, Button = "left", X = 10, Y = 20, Sx = 110, Sy = 220 },
            new PointerWheelEvent { T = 0.7, Dx = 0, Dy = -120, X = 10, Y = 20, Sx = 110, Sy = 220 },
            new KeyDownEvent { T = 0.8, Key = "p", Vk = 0x50, Chord = "ctrl+shift+p", Display = "Ctrl+Shift+P" },
            new KeyUpEvent { T = 0.9, Key = "p", Vk = 0x50, Chord = "ctrl+shift+p", Display = "Ctrl+Shift+P" },
            new TextTypedEvent { T = 1.0, Text = "merge", Display = "merge" },
            new TargetResolvedEvent { T = 1.1, Step = "s2", Selector = "tab:\"web\"", Point = [50, 60], Rect = [10, 20, 80, 80] },
            new WindowMovedEvent { T = 1.2, Rect = [100, 100, 1600, 960] },
            new DirectiveEvent { T = 1.3, Name = "caption", Duration = 2.5 },
            new TrackRectEvent { T = 1.4, Id = "s3", Rect = [10, 20, 80, 80] },
            new WaitEvent { T = 1.5, Kind = "duration", Actual = 0.5 },
            new LogEvent { T = 1.6, Message = "hello" },
            new WarningEvent { T = 1.7, Code = "STG0301", Message = "late pin" },
            new ErrorEvent { T = 1.8, Code = "STG2101", Message = "not found" },
            new CaptureDropEvent { T = 1.9, Count = 1 },
            new TakeEndEvent { T = 2.0, Status = TakeStatus.Complete },
        ];
        Assert.Equal(22, events.Select(e => e.EventType).Distinct().Count());
    }
}
```

- [x] **Step 2: Run tests to verify they fail**
- [x] **Step 3: Implement geometry, manifest, folder naming, resolved records, and event records**
- [x] **Step 4: Run tests to verify they pass**
- [x] **Step 5: Commit** — `Add Stagecraft.Timeline manifest, folder naming and event records`

---

### Task 2: Streaming JSONL reader/writer, `take.json`/`resolved.json` I/O, and timeline query helpers

**Files:**
- Create: `src/Stagecraft.Timeline/Serialization/TimelineJsonContext.cs`,
  `src/Stagecraft.Timeline/Serialization/EventLogWriter.cs`,
  `src/Stagecraft.Timeline/Serialization/EventLogReader.cs`,
  `src/Stagecraft.Timeline/Serialization/TakeIo.cs`,
  `src/Stagecraft.Timeline/Queries/TakeTimeline.cs`,
  `tests/Stagecraft.Timeline.Tests/EventLogSerializationTests.cs`,
  `tests/Stagecraft.Timeline.Tests/TakeTimelineQueryTests.cs`

**Interfaces:**
- `EventLogWriter(Stream stream, bool leaveOpen = false)` / `EventLogWriter.CreateFile(string path)`:
  `void Write(TakeEvent evt)`, `void Flush()`, `Dispose()`. Writes one compact JSON line per event.
- `EventLogReader`: `static IEnumerable<TakeEvent> ReadLines(TextReader reader)`,
  `static IReadOnlyList<TakeEvent> ReadFile(string path)`.
- `TakeIo`: `WriteManifest(string path, TakeManifest manifest)`, `ReadManifest(string path) → TakeManifest`
  (throws `FormatException` if `Format != "stagecraft.take/1"`),
  `WriteResolved(string path, IEnumerable<ResolvedTargetRecord> records)`,
  `ReadResolved(string path) → IReadOnlyList<ResolvedTargetRecord>`.
- `TakeTimeline(IReadOnlyList<TakeEvent> events)`:
  - `FractionalPoint? CursorAt(double t)`: binary-searches `PointerMoveEvent`s; returns `null` if no pointer samples
    exist; clamps before first / after last sample; linearly interpolates `(X, Y)` between bracketing samples `t0..t1`.
  - `IReadOnlyList<DirectiveSlice> ActiveDirectives(double t)`: returns active directives at `t` with their start/end
    bounds and arguments.
  - `IReadOnlyList<SceneSpan> Scenes()`: pairs `scene.begin` and `scene.end` (or `take.end`) into
    `SceneSpan(string Name, int Index, double Start, double End, bool Hidden)`.

- [x] **Step 1: Write failing tests in `EventLogSerializationTests.cs` and `TakeTimelineQueryTests.cs`**

```csharp
// EventLogSerializationTests.cs
using System.Text.Json;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Stagecraft.Timeline.Serialization;
using Xunit;

namespace Stagecraft.Timeline.Tests;

public class EventLogSerializationTests
{
    [Fact]
    public void Event_log_round_trips_all_22_event_types_through_jsonl()
    {
        var args = new Dictionary<string, JsonElement>
        {
            ["text"] = JsonSerializer.SerializeToElement("drop on the middle"),
            ["style"] = JsonSerializer.SerializeToElement("lower-third"),
        };
        TakeEvent[] original =
        [
            new TakeBeginEvent { T = 0, Canvas = [1600, 960], Fps = 60 },
            new SceneBeginEvent { T = 0.01, Name = "Merge tabs", Index = 0, Hidden = false },
            new StepBeginEvent { T = 0.02, Step = "s1", Label = "glide", Verb = "move", Src = "10:3" },
            new TargetResolvedEvent
            {
                T = 0.025, Step = "s1", Selector = "tab:\"web\"", Rect = [20, 100, 120, 32], Point = [80, 116],
                Element = new ElementMetadata("web", "tab-web", "TabItem", "SidebarItem", "42.1"),
            },
            new PointerMoveEvent { T = 0.1, Step = "s1", X = 40, Y = 58, Sx = 520, Sy = 271 },
            new PointerMoveEvent { T = 0.2, Step = "s1", X = 80, Y = 116, Sx = 560, Sy = 329 },
            new StepEndEvent { T = 0.2, Step = "s1", Verb = "move", Src = "10:3", Status = "ok" },
            new PointerDownEvent { T = 0.21, Step = "s2", Button = "left", X = 80, Y = 116, Sx = 560, Sy = 329 },
            new PointerUpEvent { T = 0.25, Step = "s2", Button = "left", X = 80, Y = 116, Sx = 560, Sy = 329 },
            new PointerWheelEvent { T = 0.3, Step = "s3", Dx = 0, Dy = -120, X = 80, Y = 116, Sx = 560, Sy = 329 },
            new KeyDownEvent { T = 0.4, Step = "s4", Key = "p", Vk = 0x50, Chord = "ctrl+shift+p", Display = "Ctrl+Shift+P" },
            new KeyUpEvent { T = 0.43, Step = "s4", Key = "p", Vk = 0x50, Chord = "ctrl+shift+p", Display = "Ctrl+Shift+P" },
            new TextTypedEvent { T = 0.5, Step = "s5", Text = "merge", Display = "merge" },
            new WindowMovedEvent { T = 0.6, Rect = [480, 213, 1600, 960] },
            new DirectiveEvent { T = 0.7, Step = "s6", Name = "caption", Args = args, Duration = 2.4, Point = [80, 116] },
            new TrackRectEvent { T = 0.8, Id = "s7", Rect = [20, 100, 120, 32] },
            new WaitEvent { T = 1.0, Step = "s8", Kind = "until", Condition = "ui:\"Ready\" visible", Actual = 0.15 },
            new LogEvent { T = 1.1, Step = "s9", Message = "merged ok" },
            new WarningEvent { T = 1.2, Step = "s10", Code = "STG0301", Message = "late by 0.1s" },
            new ErrorEvent { T = 1.3, Step = "s11", Code = "STG2101", Message = "missing target" },
            new CaptureDropEvent { T = 1.4, Count = 2 },
            new SceneEndEvent { T = 1.5, Name = "Merge tabs", Index = 0 },
            new TakeEndEvent { T = 1.5, Status = TakeStatus.Complete },
        ];

        using var ms = new MemoryStream();
        using (var writer = new EventLogWriter(ms, leaveOpen: true))
        {
            foreach (var e in original) writer.Write(e);
        }

        ms.Position = 0;
        var text = new StreamReader(ms).ReadToEnd();
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(original.Length, lines.Length);
        Assert.Contains("\"type\":\"pointer.move\"", lines[4]);

        ms.Position = 0;
        var roundTripped = EventLogReader.ReadLines(new StreamReader(ms)).ToList();
        Assert.Equal(original.Length, roundTripped.Count);
        for (var i = 0; i < original.Length; i++)
        {
            Assert.Equal(original[i].GetType(), roundTripped[i].GetType());
            Assert.Equal(original[i].T, roundTripped[i].T, 6);
            Assert.Equal(original[i].EventType, roundTripped[i].EventType);
        }

        var dir = Assert.IsType<DirectiveEvent>(roundTripped[14]);
        Assert.Equal("drop on the middle", dir.Args["text"].GetString());
        Assert.Equal(2.4, dir.Duration);
    }

    [Fact]
    public void Manifest_and_resolved_round_trip_and_reject_unknown_schema()
    {
        var manifest = new TakeManifest
        {
            StagecraftVersion = "0.1.0",
            CreatedUtc = "2026-10-16T14:32:05Z",
            Status = TakeStatus.Complete,
            Script = new ScriptRef("demo.stage", "deadbeef", "script.stage"),
            Clock = new ClockInfo("qpc", 10_000_000, 999),
            Video = new VideoInfo("raw.mkv", 1600, 960, 60, 2066, "h264_nvenc", "yuv444p", false),
            Capture = new CaptureInfo("window", "0x1F0A2C", "clockt", "clockt.exe", [4320, 500, 1600, 960],
                new MonitorInfo(2, @"\\.\DISPLAY2", [3840, 287, 2560, 1440], 96)),
            Targets = [new TargetMetadata("clockt", @"D:\Apps\clockt\clockt.exe", "0.5.27.0", 4242)],
            Duration = 34.43,
            Seed = 42,
        };

        var json = TakeIo.SerializeManifest(manifest);
        Assert.Contains("\"format\": \"stagecraft.take/1\"", json);
        Assert.Contains("\"status\": \"complete\"", json);

        var parsed = TakeIo.DeserializeManifest(json);
        Assert.Equal(manifest.Duration, parsed.Duration);
        Assert.Equal(TakeStatus.Complete, parsed.Status);
        Assert.Equal("clockt.exe", parsed.Capture!.Process);

        var badJson = json.Replace("stagecraft.take/1", "stagecraft.take/99");
        Assert.Throws<FormatException>(() => TakeIo.DeserializeManifest(badJson));
    }
}
```

```csharp
// TakeTimelineQueryTests.cs
using System.Text.Json;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Stagecraft.Timeline.Queries;
using Xunit;

namespace Stagecraft.Timeline.Tests;

public class TakeTimelineQueryTests
{
    [Fact]
    public void CursorAt_interpolates_between_samples_and_clamps_at_ends()
    {
        var timeline = new TakeTimeline(
        [
            new PointerMoveEvent { T = 1.0, X = 100, Y = 200, Sx = 100, Sy = 200 },
            new PointerMoveEvent { T = 2.0, X = 300, Y = 400, Sx = 300, Sy = 400 },
            new PointerMoveEvent { T = 4.0, X = 300, Y = 100, Sx = 300, Sy = 100 },
        ]);

        Assert.Equal(new FractionalPoint(100, 200), timeline.CursorAt(0.2));
        Assert.Equal(new FractionalPoint(100, 200), timeline.CursorAt(1.0));
        Assert.Equal(new FractionalPoint(200, 300), timeline.CursorAt(1.5));
        Assert.Equal(new FractionalPoint(300, 250), timeline.CursorAt(3.0));
        Assert.Equal(new FractionalPoint(300, 100), timeline.CursorAt(9.0));
    }

    [Fact]
    public void Scenes_and_active_directives_respect_duration_scene_and_toggle_scopes()
    {
        var sceneScope = new Dictionary<string, JsonElement>
        {
            ["scope"] = JsonSerializer.SerializeToElement("scene"),
        };
        var onArgs = new Dictionary<string, JsonElement>
        {
            ["enabled"] = JsonSerializer.SerializeToElement(true),
        };
        var offArgs = new Dictionary<string, JsonElement>
        {
            ["enabled"] = JsonSerializer.SerializeToElement(false),
        };

        var timeline = new TakeTimeline(
        [
            new TakeBeginEvent { T = 0, Canvas = [1920, 1080], Fps = 60 },
            new SceneBeginEvent { T = 0.0, Name = "setup", Index = 0, Hidden = true },
            new SceneEndEvent { T = 2.0, Name = "setup", Index = 0 },
            new SceneBeginEvent { T = 2.0, Name = "Main", Index = 1 },
            new DirectiveEvent { T = 2.5, Step = "s1", Name = "caption", Duration = 2.0 },
            new DirectiveEvent { T = 3.0, Step = "s2", Name = "redact", Args = sceneScope, Rect = [0, 0, 200, 960] },
            new DirectiveEvent { T = 3.0, Step = "s3", Name = "keycast", Args = onArgs },
            new DirectiveEvent { T = 5.0, Step = "s4", Name = "keycast", Args = offArgs },
            new SceneEndEvent { T = 6.0, Name = "Main", Index = 1 },
            new TakeEndEvent { T = 6.0, Status = TakeStatus.Complete },
        ]);

        var scenes = timeline.Scenes();
        Assert.Equal(2, scenes.Count);
        Assert.True(scenes[0].Hidden);
        Assert.Equal("Main", scenes[1].Name);
        Assert.Equal(2.0, scenes[1].Start);
        Assert.Equal(6.0, scenes[1].End);

        var at35 = timeline.ActiveDirectives(3.5).Select(d => d.Event.Name).ToList();
        Assert.Equal(["caption", "redact", "keycast"], at35);

        var at48 = timeline.ActiveDirectives(4.8).Select(d => d.Event.Name).ToList();
        Assert.Equal(["redact", "keycast"], at48); // caption ended at 4.5

        var at55 = timeline.ActiveDirectives(5.5).Select(d => d.Event.Name).ToList();
        Assert.Equal(["redact"], at55); // keycast turned off at 5.0

        Assert.Empty(timeline.ActiveDirectives(6.1)); // scene ended at 6.0
    }
}
```

- [x] **Step 2: Run tests to verify they fail**
- [x] **Step 3: Implement `TimelineJsonContext`, `EventLogWriter`, `EventLogReader`, `TakeIo`, and `TakeTimeline`**
- [x] **Step 4: Run tests to verify they pass**
- [x] **Step 5: Commit** — `Add event log JSONL streaming, manifest I/O and timeline queries`

---

### Task 3: `Stagecraft.Runner` project, core abstractions, easing functions, and path sampler

**Files:**
- Create: `src/Stagecraft.Runner/Stagecraft.Runner.csproj`,
  `src/Stagecraft.Runner/Abstractions/ITakeClock.cs`,
  `src/Stagecraft.Runner/Abstractions/IInputDriver.cs`,
  `src/Stagecraft.Runner/Abstractions/ITargetResolver.cs`,
  `src/Stagecraft.Runner/Abstractions/IWindowController.cs`,
  `src/Stagecraft.Runner/Abstractions/ICaptureSource.cs`,
  `src/Stagecraft.Runner/Motion/Easings.cs`,
  `src/Stagecraft.Runner/Motion/PathSampler.cs`,
  `tests/Stagecraft.Runner.Tests/Stagecraft.Runner.Tests.csproj`,
  `tests/Stagecraft.Runner.Tests/MotionTests.cs`
- Modify: `Stagecraft.sln`, `src/Stagecraft.Cli/Stagecraft.Cli.csproj`

**Interfaces:**
- `ITakeClock`: `long Frequency { get; }`, `long T0Qpc { get; }`, `double Now { get; }`, `void Start()`,
  `Task DelayAsync(double seconds, CancellationToken ct = default)`,
  `Task WaitUntilAsync(double targetTimeSeconds, CancellationToken ct = default)`.
- `IInputDriver`:
  - `void MoveCursor(PixelPoint screenPx)`
  - `void MouseButton(MouseButton button, bool down, PixelPoint screenPx)`
  - `void MouseWheel(int dx, int dy, PixelPoint screenPx)`
  - `void Key(string canonicalKey, ushort vk, bool down)`
  - `void UnicodeChar(char ch, bool down)`
  - `PixelPoint GetCursorPosition()`
  - `double DoubleClickIntervalSeconds { get; }`
- `ITargetResolver`:
  - `Task<ResolvedTarget> ResolveAsync(TargetExpr expr, ResolveContext context, CancellationToken ct)`
  - `Task<PixelRect> ResolveRectAsync(RectExpr expr, ResolveContext context, CancellationToken ct)`
- `IWindowController`, `IConditionProbe`, `IShellRunner`, `ICaptureSource`.
- `Easings.Evaluate(string name, double t)`: `linear`, `ease-in` ($t^3$), `ease-out` ($1-(1-t)^3$),
  `ease-in-out` (cubic), `smoothstep` ($3t^2-2t^3$), `expo-out`, `back-out` ($c_1 = 1.70158$).
- `PathSampler`:
  - `static double AutoDuration(PixelPoint from, PixelPoint to)` →
    `Math.Clamp(0.25 + Distance(from, to) / 2200.0, 0.35, 0.90)` (spec 01 §7.1).
  - `static IReadOnlyList<PathSample> Sample(PixelPoint from, PixelPoint to, double durationSeconds, int sampleRateHz, string pathKind, string easingName, int seed = 42, int stepIndex = 0, PixelRect? windowBounds = null)`
    producing samples `(double OffsetSeconds, PixelPoint Point)` starting at `from` (`t=0`) and ending at the exact
    `to` (`t=durationSeconds`).

- [x] **Step 1: Create `Stagecraft.Runner` and `Stagecraft.Runner.Tests`, add to solution, write failing tests in `MotionTests.cs`**

```csharp
using Stagecraft.Runner.Motion;
using Stagecraft.Timeline;
using Xunit;

namespace Stagecraft.Runner.Tests;

public class MotionTests
{
    [Theory]
    [InlineData(0, 0.35)]
    [InlineData(100, 0.35)]       // 0.25 + 100/2200 = 0.295 -> clamped to 0.35
    [InlineData(550, 0.50)]       // 0.25 + 550/2200 = 0.50
    [InlineData(1100, 0.75)]      // 0.25 + 1100/2200 = 0.75
    [InlineData(2500, 0.90)]      // 0.25 + 2500/2200 = 1.386 -> clamped to 0.90
    public void Auto_duration_follows_spec_formula(double distance, double expected)
    {
        var d = PathSampler.AutoDuration(new PixelPoint(0, 0), new PixelPoint((int)distance, 0));
        Assert.Equal(expected, d, 3);
    }

    [Theory]
    [InlineData("linear")]
    [InlineData("ease-in")]
    [InlineData("ease-out")]
    [InlineData("ease-in-out")]
    [InlineData("smoothstep")]
    [InlineData("expo-out")]
    [InlineData("back-out")]
    public void All_easings_map_zero_to_zero_and_one_to_one(string name)
    {
        Assert.Equal(0.0, Easings.Evaluate(name, 0.0), 6);
        Assert.Equal(1.0, Easings.Evaluate(name, 1.0), 6);
        var mid = Easings.Evaluate(name, 0.5);
        Assert.InRange(mid, 0.05, 1.15);
        if (name == "back-out")
        {
            // back-out overshoots 1.0 before settling at 1.0
            Assert.True(Easings.Evaluate("back-out", 0.75) > 1.0);
        }
    }

    [Fact]
    public void Straight_arc_and_human_paths_start_at_origin_and_land_on_exact_target()
    {
        var from = new PixelPoint(100, 200);
        var to = new PixelPoint(700, 200);

        var straight = PathSampler.Sample(from, to, 0.5, 240, "straight", "linear");
        Assert.Equal(121, straight.Count); // t=0 plus 120 ticks at 240 Hz
        Assert.Equal(from, straight[0].Point);
        Assert.Equal(to, straight[^1].Point);
        Assert.All(straight, s => Assert.Equal(200, s.Point.Y));

        var arc = PathSampler.Sample(from, to, 0.5, 240, "arc", "ease-in-out");
        Assert.Equal(from, arc[0].Point);
        Assert.Equal(to, arc[^1].Point);
        // Arc bows perpendicular to the horizontal chord (Y != 200 near midpoint)
        var midArc = arc[arc.Count / 2].Point;
        Assert.NotEqual(200, midArc.Y);

        var human1 = PathSampler.Sample(from, to, 0.5, 240, "human", "ease-in-out", seed: 42, stepIndex: 3);
        var human2 = PathSampler.Sample(from, to, 0.5, 240, "human", "ease-in-out", seed: 42, stepIndex: 3);
        var humanOtherSeed = PathSampler.Sample(from, to, 0.5, 240, "human", "ease-in-out", seed: 99, stepIndex: 3);
        Assert.Equal(from, human1[0].Point);
        Assert.Equal(to, human1[^1].Point);
        Assert.Equal(human1, human2); // deterministic for same seed + step
        Assert.NotEqual(human1, humanOtherSeed);
    }

    [Fact]
    public void Arc_chooses_side_that_stays_inside_window_bounds()
    {
        var bounds = new PixelRect(0, 0, 800, 600);
        // Very close to top edge (Y = 5): bowing upward (Y < 0) would cross the top edge, so it must bow downward (Y > 5)
        var samples = PathSampler.Sample(
            new PixelPoint(100, 5), new PixelPoint(700, 5), 0.5, 100, "arc", "linear", windowBounds: bounds);
        var mid = samples[samples.Count / 2].Point;
        Assert.True(mid.Y > 5, $"Expected arc to bow inward (> 5), got Y={mid.Y}");
    }
}
```

- [x] **Step 2: Run tests to verify they fail**
- [x] **Step 3: Implement abstractions, `Easings`, and `PathSampler`**
- [x] **Step 4: Run tests to verify they pass**
- [x] **Step 5: Commit** — `Add Stagecraft.Runner abstractions, easing curves and path sampler`

---

### Task 4: Fakes (`FakeClock`, `FakeInputDriver`, `FakeServices`), `InputStateTracker`, `InputQueue`, and `SafetyMonitor`

**Files:**
- Create: `src/Stagecraft.Runner/Fakes/FakeClock.cs`,
  `src/Stagecraft.Runner/Fakes/FakeInputDriver.cs`,
  `src/Stagecraft.Runner/Fakes/FakeServices.cs`,
  `src/Stagecraft.Runner/Safety/InputStateTracker.cs`,
  `src/Stagecraft.Runner/Safety/InputQueue.cs`,
  `src/Stagecraft.Runner/Safety/SafetyMonitor.cs`,
  `tests/Stagecraft.Runner.Tests/SafetyAndQueueTests.cs`

**Interfaces:**
- `FakeClock : ITakeClock`: advances deterministically when `DelayAsync` or `WaitUntilAsync` is called, or via
  `Advance(double seconds)`. Supports concurrent tasks in `together` by coordinating pending sleepers on a virtual
  timeline so parallel children advance the clock in exact chronological order without real-time waits.
- `FakeInputDriver : IInputDriver`: records `IReadOnlyList<InjectedInput> Events` (`Move`, `MouseDown`, `MouseUp`,
  `Wheel`, `KeyDown`, `KeyUp`, `CharDown`, `CharUp`) stamped with `clock.Now`.
- `InputStateTracker(IInputDriver inner, Action<TakeEvent>? onEvent)`: wraps `IInputDriver`, tracks currently held
  mouse buttons and keys (`HeldButtons`, `HeldKeys`), and provides `ReleaseAll(PixelPoint currentCursor)` which releases
  all held buttons and keys in reverse order.
- `InputQueue`:
  - `Task RunPointerAsync(Func<CancellationToken, Task> action, CancellationToken ct)`
  - `Task RunKeyboardAsync(Func<CancellationToken, Task> action, CancellationToken ct)`
  Serialises pointer actions with each other and keyboard actions with each other while allowing pointer + keyboard in
  parallel (e.g. `hold-key` + `drag` inside `together`).
- `SafetyMonitor`:
  - Panic stop: `TriggerPanic()` cancels the run token with `RunAbortedException( AbortReason.PanicHotkey )`.
  - Human interference: `OnPhysicalMouseMove(PixelPoint pt, double timeSeconds)` ignores desk-vibration jitter
    (`< 3 px` within `100 ms`), otherwise triggers interference; `OnPhysicalKey()` triggers immediately.
  - Interference policy (`on-interference` setting): `Abort` throws `RunAbortedException( AbortReason.Interference )`;
    `Pause` pauses the clock/scheduler and awaits `Func<InterferenceEvent, Task<bool>> onPausePrompt` (`true` = resume,
    `false` = abort).
  - `ReleaseAllInputs()` guaranteed cleanup.

- [x] **Step 1: Write failing tests in `SafetyAndQueueTests.cs`**

```csharp
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Fakes;
using Stagecraft.Runner.Safety;
using Stagecraft.Timeline;
using Xunit;

namespace Stagecraft.Runner.Tests;

public class SafetyAndQueueTests
{
    [Fact]
    public async Task FakeClock_coordinates_concurrent_delays_in_exact_time_order()
    {
        var clock = new FakeClock();
        clock.Start();
        var log = new List<(string tag, double t)>();

        var t1 = Task.Run(async () =>
        {
            await clock.DelayAsync(0.3);
            log.Add(("a1", clock.Now));
            await clock.DelayAsync(0.4);
            log.Add(("a2", clock.Now));
        });
        var t2 = Task.Run(async () =>
        {
            await clock.DelayAsync(0.5);
            log.Add(("b1", clock.Now));
        });

        await Task.WhenAll(t1, t2);
        Assert.Equal(0.7, clock.Now, 6);
        Assert.Equal(["a1", "b1", "a2"], log.Select(x => x.tag));
        Assert.Equal(0.3, log[0].t, 6);
        Assert.Equal(0.5, log[1].t, 6);
        Assert.Equal(0.7, log[2].t, 6);
    }

    [Fact]
    public void InputStateTracker_releases_held_buttons_and_keys_on_cleanup()
    {
        var clock = new FakeClock();
        clock.Start();
        var raw = new FakeInputDriver(clock);
        var tracker = new InputStateTracker(raw);

        tracker.MoveCursor(new PixelPoint(50, 60));
        tracker.MouseButton(MouseButton.Left, down: true, new PixelPoint(50, 60));
        tracker.Key("ctrl", 0x11, down: true);
        tracker.Key("shift", 0x10, down: true);

        Assert.Single(tracker.HeldButtons);
        Assert.Equal(2, tracker.HeldKeys.Count);

        tracker.ReleaseAll();

        Assert.Empty(tracker.HeldButtons);
        Assert.Empty(tracker.HeldKeys);
        Assert.Contains(raw.Events, e => e.Kind == InjectedInputKind.MouseUp && e.Button == MouseButton.Left);
        Assert.Contains(raw.Events, e => e.Kind == InjectedInputKind.KeyUp && e.Key == "shift");
        Assert.Contains(raw.Events, e => e.Kind == InjectedInputKind.KeyUp && e.Key == "ctrl");
    }

    [Fact]
    public async Task SafetyMonitor_ignores_jitter_under_3px_within_100ms_and_aborts_on_real_move()
    {
        var clock = new FakeClock();
        clock.Start();
        var raw = new FakeInputDriver(clock);
        var tracker = new InputStateTracker(raw);
        using var safety = new SafetyMonitor(clock, tracker) { Policy = InterferencePolicy.Abort };

        safety.ReportPhysicalMouseMove(new PixelPoint(100, 100)); // baseline
        await clock.DelayAsync(0.04);
        safety.ReportPhysicalMouseMove(new PixelPoint(101, 101)); // < 3px within 100ms -> ignored
        Assert.False(safety.CancellationToken.IsCancellationRequested);

        await clock.DelayAsync(0.02);
        safety.ReportPhysicalMouseMove(new PixelPoint(115, 100)); // 15px -> interference!
        Assert.True(safety.CancellationToken.IsCancellationRequested);
        Assert.Equal(AbortReason.Interference, safety.AbortReason);
    }

    [Fact]
    public async Task SafetyMonitor_pause_policy_waits_for_resume_callback()
    {
        var clock = new FakeClock();
        clock.Start();
        var tracker = new InputStateTracker(new FakeInputDriver(clock));
        var prompted = false;
        using var safety = new SafetyMonitor(clock, tracker)
        {
            Policy = InterferencePolicy.Pause,
            OnPausePrompt = _ =>
            {
                prompted = true;
                return Task.FromResult(true); // resume
            },
        };

        safety.ReportPhysicalKey("escape");
        await safety.WaitIfPausedAsync(CancellationToken.None);
        Assert.True(prompted);
        Assert.False(safety.CancellationToken.IsCancellationRequested);
    }
}
```

- [x] **Step 2: Run tests to verify they fail**
- [x] **Step 3: Implement `FakeClock`, `FakeInputDriver`, `FakeServices`, `InputStateTracker`, `InputQueue`, and `SafetyMonitor`**
- [x] **Step 4: Run tests to verify they pass**
- [x] **Step 5: Commit** — `Add runner fakes, input state tracker, input queue and safety monitor`

---

### Task 5: Live action executors — Pointer, Keyboard, Window/App, and Sync

**Files:**
- Create: `src/Stagecraft.Runner/Execution/ExecutionContext.cs`,
  `src/Stagecraft.Runner/Execution/PointerExecutor.cs`,
  `src/Stagecraft.Runner/Execution/KeyboardExecutor.cs`,
  `src/Stagecraft.Runner/Execution/WindowExecutor.cs`,
  `src/Stagecraft.Runner/Execution/SyncExecutor.cs`,
  `tests/Stagecraft.Runner.Tests/ExecutorTests.cs`

**Interfaces & Behaviour:**
- `PointerExecutor`:
  - `move`: resolves `to` target, computes duration (authored / speed, or `PathSampler.AutoDuration` / speed), samples
    path at `sample-rate` (default 240 Hz), moves cursor and logs `pointer.move` (both capture `x,y` and screen `sx,sy`)
    at each tick.
  - `click`, `double-click`, `right-click`, `middle-click`: if `target` given, glides there first; presses button
    (`pointer.down`), holds for `hold` (or 20 ms default), releases (`pointer.up`). For `double-click`, waits
    `DoubleClickIntervalSeconds / 2` and clicks a second time.
  - `press` / `release`: optional glide on `press`, then button down / up.
  - `drag`: if `from` given, glides to `from`; presses left button, waits `pause-before` (default 150 ms), glides along
    path to `to`, waits `pause-after` (default 150 ms) + optional `hold`, releases left button.
  - `hover`: glides to `target`, then dwells for `duration` (default 600 ms).
  - `scroll`: optional glide to `target`; converts notches (`3` → `3 * 120`) or pixels (`120px` → `120`) with sign
    (`up`/`left` positive or per Windows `WHEEL_DELTA` convention: `up` = `+120`, `down` = `-120`, `right` = `+120`,
    `left` = `-120`), emits `MouseWheel` and `pointer.wheel`, waits duration (default 300 ms).
- `KeyboardExecutor`:
  - `keys`: for each `KeyChord` in `chords`, presses modifiers in order (`key.down`), presses main key (`key.down`),
    holds 30 ms, releases main key (`key.up`), releases modifiers in reverse (`key.up`), waits `gap` (default 120 ms)
    between chords.
  - `type`: for each character in interpolated `text`, injects `UnicodeChar(ch, true/false)`, logs `key.down`/`key.up`
    with `display = secret ? "•" : ch.ToString()`, waits `rate` (default 40 ms/char) ± deterministic `jitter`. Emits one
    `text.typed` event with `Text = secret ? "•••" : plain` and `Display = secret ? "•••" : plain`.
  - `hold-key`: presses all keys in `chord`, holds for `for` duration (scaled by speed), releases in reverse.
- `WindowExecutor`:
  - `focus`, `maximize`, `restore`, `minimize`, `place`, `launch`, `close`, `run`: calls `IWindowController` /
    `IShellRunner`, updates capture bounds on `place` (emitting `window.moved` if the captured window moved), writes
    command output to `run.log`.
- `SyncExecutor`:
  - `wait`: delays for `duration / speed`, emits `wait` event (`kind = "duration"`, `actual`).
  - `wait until`: polls `IConditionProbe.EvaluateAsync(condition)` every `poll` (default 50 ms) up to `timeout`
    (default 10 s, unscaled by speed). Emits `wait` event (`kind = "until"`, `condition`, `actual`). On timeout, throws
    `RunnerException("STG2102", ...)`.

- [ ] **Step 1: Write failing tests in `ExecutorTests.cs`**

```csharp
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Xunit;

namespace Stagecraft.Runner.Tests;

public class ExecutorTests
{
    static (RunnerExecutionContext ctx, FakeClock clock, FakeInputDriver input, FakeTargetResolver resolver) CreateContext(string scriptText)
    {
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = scriptText });
        var check = StageChecker.Check(StageParser.Parse(scriptText, "demo.stage"), fs);
        Assert.False(check.HasErrors, string.Join("\n", check.Diagnostics));

        var clock = new FakeClock();
        clock.Start();
        var input = new FakeInputDriver(clock);
        var resolver = new FakeTargetResolver();
        var window = new FakeWindowController();
        var probe = new FakeConditionProbe();
        var shell = new FakeShellRunner();
        var ctx = new RunnerExecutionContext(check.Script, clock, input, resolver, window, probe, shell,
            captureBounds: new PixelRect(100, 50, 1600, 960));
        return (ctx, clock, input, resolver);
    }

    [Fact]
    public async Task Drag_glides_from_source_pauses_glides_to_dest_pauses_and_releases()
    {
        var (ctx, clock, input, resolver) = CreateContext("""
            target "app" { attach }
            scene "s" {
              drag from tab:"web" to tab:"api".middle 0.5s pause-before 0.1s pause-after 0.2s
            }
            """);
        resolver.Register("tab:\"web\"", new PixelPoint(200, 150), new PixelRect(150, 130, 100, 40));
        resolver.Register("tab:\"api\".middle", new PixelPoint(500, 150), new PixelRect(450, 130, 100, 40));

        var stmt = ctx.Script.Scenes[0].Children[0];
        await PointerExecutor.ExecuteAsync(stmt, "s1", ctx, CancellationToken.None);

        var downIdx = input.Events.ToList().FindIndex(e => e.Kind == InjectedInputKind.MouseDown && e.Button == MouseButton.Left);
        var upIdx = input.Events.ToList().FindIndex(e => e.Kind == InjectedInputKind.MouseUp && e.Button == MouseButton.Left);
        Assert.True(downIdx > 0);
        Assert.True(upIdx > downIdx);

        var downEvent = input.Events[downIdx];
        var upEvent = input.Events[upIdx];
        Assert.Equal(new PixelPoint(200, 150), downEvent.Point);
        Assert.Equal(new PixelPoint(500, 150), upEvent.Point);
        // Total time between down and up = pause-before (0.1) + move (0.5) + pause-after (0.2) = 0.8s
        Assert.Equal(0.8, upEvent.Time - downEvent.Time, 3);

        // Event log coordinates are capture-relative (screen - (100, 50))
        var loggedDown = Assert.Single(ctx.Events.OfType<PointerDownEvent>());
        Assert.Equal(100, loggedDown.X);
        Assert.Equal(100, loggedDown.Y);
        Assert.Equal(200, loggedDown.Sx);
        Assert.Equal(150, loggedDown.Sy);
    }

    [Fact]
    public async Task Type_secret_injects_real_characters_but_redacts_event_log()
    {
        var (ctx, _, input, _) = CreateContext("""
            target "app" { attach }
            scene "s" {
              type "Hunter2!" 50ms/char secret
            }
            """);

        var stmt = ctx.Script.Scenes[0].Children[0];
        await KeyboardExecutor.ExecuteAsync(stmt, "s1", ctx, CancellationToken.None);

        var chars = string.Concat(input.Events.Where(e => e.Kind == InjectedInputKind.CharDown).Select(e => e.Char));
        Assert.Equal("Hunter2!", chars);

        var typed = Assert.Single(ctx.Events.OfType<TextTypedEvent>());
        Assert.Equal("•••", typed.Text);
        Assert.Equal("•••", typed.Display);
        Assert.DoesNotContain(ctx.Events.OfType<KeyDownEvent>(), k => k.Display.Contains('H') || k.Key.Contains('H'));
    }

    [Fact]
    public async Task Keys_presses_and_releases_modifiers_around_key()
    {
        var (ctx, _, input, _) = CreateContext("""
            target "app" { attach }
            scene "s" {
              keys ctrl+shift+p escape gap 100ms
            }
            """);

        var stmt = ctx.Script.Scenes[0].Children[0];
        await KeyboardExecutor.ExecuteAsync(stmt, "s1", ctx, CancellationToken.None);

        var keyOps = input.Events.Select(e => $"{e.Kind}:{e.Key}").ToList();
        Assert.Equal(
        [
            "KeyDown:ctrl", "KeyDown:shift", "KeyDown:p",
            "KeyUp:p", "KeyUp:shift", "KeyUp:ctrl",
            "KeyDown:escape", "KeyUp:escape",
        ], keyOps);
    }

    [Fact]
    public async Task Wait_until_polls_condition_and_logs_actual_duration()
    {
        var (ctx, clock, _, _) = CreateContext("""
            target "app" { attach }
            scene "s" {
              wait until ui:"Ready" visible timeout 2s poll 50ms
            }
            """);
        ctx.ConditionProbe.Predicate = (_, _) => clock.Now >= 0.25;

        var stmt = ctx.Script.Scenes[0].Children[0];
        await SyncExecutor.ExecuteAsync(stmt, "s1", ctx, CancellationToken.None);

        Assert.Equal(0.25, clock.Now, 3);
        var waitEvt = Assert.Single(ctx.Events.OfType<WaitEvent>());
        Assert.Equal("until", waitEvt.Kind);
        Assert.Equal(0.25, waitEvt.Actual, 3);
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**
- [ ] **Step 3: Implement `ExecutionContext`, `PointerExecutor`, `KeyboardExecutor`, `WindowExecutor`, and `SyncExecutor`**
- [ ] **Step 4: Run tests to verify they pass**
- [ ] **Step 5: Commit** — `Add pointer, keyboard, window and sync executors`

---

### Task 6: `DirectiveLogger` and 10 Hz tracked-rect sampling

**Files:**
- Create: `src/Stagecraft.Runner/Execution/DirectiveLogger.cs`,
  `tests/Stagecraft.Runner.Tests/DirectiveLoggerTests.cs`

**Interfaces & Behaviour:**
- `DirectiveLogger`:
  - Logs any `StatementKind.Render` statement as a `DirectiveEvent` at its scheduled start time, serializing bound
    values into `Args`, resolving any target/rect argument (`rect`, `target`, `pointing`, `around`, `at`, `from`, `to`)
    at that instant into capture-space `Rect` / `Point`.
  - Blocking directives (e.g. `zoom to 0.8s`, `caption 2.5s`, `slide 3s` without `over`) wait for their duration
    (divided by `speed`) unless the node is `Async`.
  - Tracked directives (`redact`, `blur`, `highlight`, `spotlight`) that reference a dynamic target/rect spawn a
    background tracker on the take clock at 10 Hz (100 ms interval) for their lifetime (`duration`, `until`, `scene`,
    or `take`), emitting `TrackRectEvent(Id: stepId, Rect: captureRect)` on each tick.

- [ ] **Step 1: Write failing tests in `DirectiveLoggerTests.cs`**

```csharp
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Xunit;

namespace Stagecraft.Runner.Tests;

public class DirectiveLoggerTests
{
    [Fact]
    public async Task Zoom_and_callout_resolve_targets_into_capture_space_and_record_directive_events()
    {
        var script = """
            target "app" { attach }
            scene "s" {
              zoom to pane:"worker".header 1.5x 0.8s
              callout "lights up" pointing pane:"api".bottom 2s
            }
            """;
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = script });
        var check = StageChecker.Check(StageParser.Parse(script, "demo.stage"), fs);
        var clock = new FakeClock();
        clock.Start();
        var resolver = new FakeTargetResolver();
        resolver.Register("pane:\"worker\".header", new PixelPoint(300, 150), new PixelRect(200, 130, 200, 40));
        resolver.Register("pane:\"api\".bottom", new PixelPoint(400, 500), new PixelRect(200, 300, 400, 220));

        var ctx = new RunnerExecutionContext(check.Script, clock, new FakeInputDriver(clock), resolver,
            new FakeWindowController(), new FakeConditionProbe(), new FakeShellRunner(),
            captureBounds: new PixelRect(100, 100, 1600, 960));

        await DirectiveLogger.ExecuteAsync(check.Script.Scenes[0].Children[0], "s1", isAsync: false, ctx, CancellationToken.None);
        await DirectiveLogger.ExecuteAsync(check.Script.Scenes[0].Children[1], "s2", isAsync: false, ctx, CancellationToken.None);

        Assert.Equal(2.8, clock.Now, 3);
        var directives = ctx.Events.OfType<DirectiveEvent>().ToList();
        Assert.Equal(2, directives.Count);
        Assert.Equal("zoom to", directives[0].Name);
        Assert.Equal([100, 30, 200, 40], directives[0].Rect); // (200-100, 130-100, 200, 40)
        Assert.Equal("callout", directives[1].Name);
        Assert.Equal([300, 400], directives[1].Point); // (400-100, 500-100)
    }

    [Fact]
    public async Task Tracked_redact_samples_rect_at_10hz_while_active()
    {
        var script = """
            target "app" { attach }
            scene "s" {
              redact pane:"sidebar" 0.35s sensitive
              wait 0.4s
            }
            """;
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = script });
        var check = StageChecker.Check(StageParser.Parse(script, "demo.stage"), fs);
        var plan = Planner.Build(check);
        var clock = new FakeClock();
        clock.Start();
        var resolver = new FakeTargetResolver();
        resolver.RegisterDynamic("pane:\"sidebar\"", () =>
            new(new PixelPoint(150, 200), new PixelRect(100 + (int)(clock.Now * 100), 100, 200, 600), "pane:sidebar", null));

        var ctx = new RunnerExecutionContext(check.Script, clock, new FakeInputDriver(clock), resolver,
            new FakeWindowController(), new FakeConditionProbe(), new FakeShellRunner(),
            captureBounds: new PixelRect(100, 100, 1600, 960));

        var scheduler = new Scheduler(ctx);
        await scheduler.RunPlanAsync(plan, CancellationToken.None);

        var tracks = ctx.Events.OfType<TrackRectEvent>().ToList();
        Assert.True(tracks.Count >= 3, $"Expected >= 3 track.rect ticks over 0.35s at 10Hz, got {tracks.Count}");
        Assert.True(tracks[^1].Rect[0] > tracks[0].Rect[0]); // X coordinate moved as clock advanced
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**
- [ ] **Step 3: Implement `DirectiveLogger` and background tracker lifetime management in `RunnerExecutionContext`**
- [ ] **Step 4: Run tests to verify they pass**
- [ ] **Step 5: Commit** — `Add directive logger with target resolution and 10Hz rect tracking`

---

### Task 7: `Scheduler` and `RunOrchestrator` (together, repeat, `at` pins, `speed`, `--from` checkpoints, failure & abort handling)

**Files:**
- Create: `src/Stagecraft.Runner/Execution/Scheduler.cs`,
  `src/Stagecraft.Runner/Execution/RunOrchestrator.cs`,
  `tests/Stagecraft.Runner.Tests/SchedulerAndOrchestratorTests.cs`

**Interfaces & Behaviour:**
- `Scheduler(RunnerExecutionContext context)`:
  - Walks `Plan.Root`:
    - `Scene`: emits `scene.begin`, runs children in sequence, stops scene-scoped trackers, emits `scene.end`.
    - `Sequence`: runs children in sequence.
    - `Together`: launches all children concurrently with `Task.WhenAll`; `InputQueue` serialises pointer vs pointer
      and keyboard vs keyboard while allowing `hold-key` + `drag` to overlap.
    - `Repeat`: runs children `node.Repeat` times in sequence.
    - `Action`: honours `at` pin (if current time < pin target, delays until pin; if current time > pin target + 1 ms,
      emits `WarningEvent(DiagnosticCodes.LatePin, ...)` and marks step status `"late"`). Emits `step.begin`, dispatches
      to executor (`set`, `log`, `checkpoint`, `fail`, live actions, render directives), emits `step.end`.
    - If ` node.Async`, launches the action as a background task tracked by the enclosing scope (`scene` or `together`)
      and advances immediately.
    - Supports `fromCheckpoint`: skips live/render execution of statements prior to `checkpoint "<name>"` (still
      applying `set` statements).
- `RunOrchestrator`:
  - Creates the take directory (`TakeFolderNaming.FormatFolderName`), copies `script.stage`, writes initial `take.json`
    with `status: "recording"`.
  - Starts capture (when provided), waits for first frame to set `t0`, waits lead-in (default 0.5 s, configurable to 0
    in unit tests), emits `take.begin`, runs `Scheduler`, emits `take.end`.
  - In `finally`: calls `SafetyMonitor.ReleaseAllInputs()`, stops trackers, writes `resolved.json`, `run.log`, and
    final `take.json` with `status: complete | failed | aborted`.

- [ ] **Step 1: Write failing tests in `SchedulerAndOrchestratorTests.cs`**

```csharp
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;
using Stagecraft.Runner.Safety;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Stagecraft.Timeline.Serialization;
using Xunit;

namespace Stagecraft.Runner.Tests;

public class SchedulerAndOrchestratorTests
{
    [Fact]
    public async Task Together_runs_hold_key_and_drag_concurrently_on_the_same_clock()
    {
        var script = """
            target "app" { attach }
            scene "Parallel" {
              together {
                hold-key shift for 0.6s
                drag from (100, 100) to (300, 100) 0.3s pause-before 0.1s pause-after 0.1s
              }
            }
            """;
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = script });
        var check = StageChecker.Check(StageParser.Parse(script, "demo.stage"), fs);
        var plan = Planner.Build(check);

        var clock = new FakeClock();
        clock.Start();
        var input = new FakeInputDriver(clock);
        var ctx = new RunnerExecutionContext(check.Script, clock, input, new FakeTargetResolver(),
            new FakeWindowController(), new FakeConditionProbe(), new FakeShellRunner(),
            captureBounds: new PixelRect(0, 0, 1600, 960));

        await new Scheduler(ctx).RunPlanAsync(plan, CancellationToken.None);

        Assert.Equal(0.6, clock.Now, 3);
        var shiftDown = input.Events.First(e => e.Kind == InjectedInputKind.KeyDown && e.Key == "shift");
        var shiftUp = input.Events.First(e => e.Kind == InjectedInputKind.KeyUp && e.Key == "shift");
        var mouseDown = input.Events.First(e => e.Kind == InjectedInputKind.MouseDown);
        var mouseUp = input.Events.First(e => e.Kind == InjectedInputKind.MouseUp);

        Assert.True(shiftDown.Time <= mouseDown.Time);
        Assert.True(mouseUp.Time <= shiftUp.Time);
    }

    [Fact]
    public async Task At_pins_wait_when_early_and_emit_late_warning_when_late()
    {
        var script = """
            target "app" { attach }
            scene "Pins" {
              at 0.5s wait 0.4s
              at 0.7s wait 0.1s
            }
            """;
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = script });
        var check = StageChecker.Check(StageParser.Parse(script, "demo.stage"), fs);
        var plan = Planner.Build(check);

        var clock = new FakeClock();
        clock.Start();
        var ctx = new RunnerExecutionContext(check.Script, clock, new FakeInputDriver(clock), new FakeTargetResolver(),
            new FakeWindowController(), new FakeConditionProbe(), new FakeShellRunner(),
            captureBounds: new PixelRect(0, 0, 1600, 960));

        await new Scheduler(ctx).RunPlanAsync(plan, CancellationToken.None);

        // First wait starts at 0.5s, ends at 0.9s. Second wait pinned at 0.7s is 0.2s late -> runs 0.9..1.0s.
        Assert.Equal(1.0, clock.Now, 3);
        var warn = Assert.Single(ctx.Events.OfType<WarningEvent>());
        Assert.Equal("STG0301", warn.Code);
        var stepEnds = ctx.Events.OfType<StepEndEvent>().ToList();
        Assert.Contains(stepEnds, s => s.Status == "late");
    }

    [Fact]
    public async Task Speed_scales_authored_durations_but_not_at_pins()
    {
        var script = """
            speed 2.0
            target "app" { attach }
            scene "Fast" {
              wait 1.0s
              at 1.0s wait 0.5s
            }
            """;
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = script });
        var check = StageChecker.Check(StageParser.Parse(script, "demo.stage"), fs);
        var plan = Planner.Build(check);

        var clock = new FakeClock();
        clock.Start();
        var ctx = new RunnerExecutionContext(check.Script, clock, new FakeInputDriver(clock), new FakeTargetResolver(),
            new FakeWindowController(), new FakeConditionProbe(), new FakeShellRunner(),
            captureBounds: new PixelRect(0, 0, 1600, 960));

        await new Scheduler(ctx).RunPlanAsync(plan, CancellationToken.None);

        // First wait 1.0s at speed 2 -> 0.5s. Then pin `at 1.0s` waits until 1.0s (unscaled). Second wait 0.5s at speed 2 -> 0.25s. Total = 1.25s.
        Assert.Equal(1.25, clock.Now, 3);
    }

    [Fact]
    public async Task RunOrchestrator_writes_complete_take_and_releases_held_inputs_on_failure()
    {
        var tempOut = Path.Combine(Path.GetTempPath(), "stagecraft-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var script = """
                title "Failure cleanup test"
                target "app" { attach }
                scene "Main" {
                  press (100, 100)
                  fail "boom"
                }
                """;
            var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = script });
            var check = StageChecker.Check(StageParser.Parse(script, "demo.stage"), fs);
            var plan = Planner.Build(check);

            var clock = new FakeClock();
            var rawInput = new FakeInputDriver(clock);
            var orchestrator = new RunOrchestrator(
                clock, rawInput, new FakeTargetResolver(), new FakeWindowController(),
                new FakeConditionProbe(), new FakeShellRunner());

            var result = await orchestrator.RunAsync(plan, script, new RunOptions
            {
                OutputRoot = tempOut,
                LeadInSeconds = 0,
            }, CancellationToken.None);

            Assert.Equal(TakeStatus.Failed, result.Status);
            // The pressed mouse button was automatically released during failure cleanup
            Assert.Contains(rawInput.Events, e => e.Kind == InjectedInputKind.MouseDown);
            Assert.Contains(rawInput.Events, e => e.Kind == InjectedInputKind.MouseUp);

            var manifest = TakeIo.ReadManifest(Path.Combine(result.TakeDirectory, "take.json"));
            Assert.Equal(TakeStatus.Failed, manifest.Status);
            var events = EventLogReader.ReadFile(Path.Combine(result.TakeDirectory, "events.jsonl"));
            Assert.Contains(events, e => e is ErrorEvent);
            Assert.Equal(TakeStatus.Failed, Assert.IsType<TakeEndEvent>(events[^1]).Status);
        }
        finally
        {
            if (Directory.Exists(tempOut)) Directory.Delete(tempOut, recursive: true);
        }
    }

    [Fact]
    public async Task Clockt_merge_and_drag_example_executes_end_to_end_against_fakes()
    {
        var examplePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "examples", "clockt-merge-and-drag.stage"));
        var rawText = File.ReadAllText(examplePath);
        var check = StageChecker.CheckFile(examplePath, new PhysicalFileSystem());
        var plan = Planner.Build(check);

        var tempOut = Path.Combine(Path.GetTempPath(), "stagecraft-example-" + Guid.NewGuid().ToString("N"));
        try
        {
            var clock = new FakeClock();
            var rawInput = new FakeInputDriver(clock);
            var resolver = new FakeTargetResolver { DefaultTarget = new PixelPoint(400, 300), DefaultRect = new PixelRect(350, 280, 100, 40) };
            var orchestrator = new RunOrchestrator(
                clock, rawInput, resolver, new FakeWindowController(),
                new FakeConditionProbe(), new FakeShellRunner());

            var result = await orchestrator.RunAsync(plan, rawText, new RunOptions
            {
                OutputRoot = tempOut,
                LeadInSeconds = 0.5,
            }, CancellationToken.None);

            Assert.Equal(TakeStatus.Complete, result.Status);
            var events = EventLogReader.ReadFile(Path.Combine(result.TakeDirectory, "events.jsonl"));
            var timeline = new TakeTimeline(events);
            Assert.Equal(7, timeline.Scenes().Count);
            Assert.True( timeline.Scenes()[0].Hidden);
            Assert.NotNull(timeline.CursorAt(10.0));
        }
        finally
        {
            if (Directory.Exists(tempOut)) Directory.Delete(tempOut, recursive: true);
        }
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**
- [ ] **Step 3: Implement `Scheduler` and `RunOrchestrator`**
- [ ] **Step 4: Run tests to verify they pass; run `./build.ps1` to verify release build and packaging**
- [ ] **Step 5: Commit** — `Add runner scheduler and orchestrator with pins, speed and safety cleanup`, then update `CLAUDE.md` ("Where the project stands") and commit `Update project status after plan 1b`.
