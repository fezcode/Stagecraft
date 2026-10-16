# Phase 1c — Windows services, UIA target resolver, `dry-run` and `rehearse` — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or
> superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [x]`) syntax for tracking.

**Goal:** Implement the Windows input driver (`SendInput` + high-resolution waitable timer), window controller and
target host (`launch`/`attach`, `place` with DWM extended-frame compensation, `focus`, UIPI elevation check, process-tree
cleanup), low-level safety hooks (`WH_MOUSE_LL`, `WH_KEYBOARD_LL`, `RegisterHotKey`), the UI Automation / coordinate /
marker target resolver (`FlaUI.UIA3` behind `IUiaBackend`, role & part overrides, retries, Levenshtein suggestions), and
the `stagecraft dry-run [--highlight]` and `stagecraft rehearse [--speed <n>]` CLI commands (spec 02 §11 slices 5–6).

**Architecture:** `Stagecraft.Runner` (`net10.0-windows10.0.19041.0`) gains concrete Windows implementations of the
interfaces defined in plan 1b (`IInputDriver`, `IWindowController`, `IShellRunner`, `ITargetResolver`,
`IConditionProbe`), each backed by a thin interop seam (`ISendInputInterop`, `IWindowInterop`, `IUiaBackend`,
`IHighlightOverlay`) so every edge case (multi-monitor negative coordinates, DWM invisible borders, foreground lock,
UIPI elevation mismatch, offscreen UIA elements, ambiguity, retry & Levenshtein suggestions) is unit-tested
deterministically without moving the real mouse or touching real windows during normal `dotnet test` / `./build.ps1`.

**Tech Stack:** .NET 10 (`net10.0-windows10.0.19041.0`), Win32 P/Invoke (`user32.dll`, `dwmapi.dll`, `kernel32.dll`,
`advapi32.dll`, `gdi32.dll`), `FlaUI.UIA3` 5.0.0, xunit 2.9.3 (plain `Assert`).

**Spec:**
- `docs/specs/2026-10-16-00-overview-design.md` §4 (layout), §6 (privacy and safety)
- `docs/specs/2026-10-16-01-stage-language-design.md` §5 (selectors, roles, parts, markers, anchors, offsets), §7.5 (conditions)
- `docs/specs/2026-10-16-02-phase1-runner-recording-design.md` §2 (CLI), §5.1 (TargetHost), §5.2 (Target resolution),
  §5.3 (Input driver), §5.5 (Safety monitor), §7 (Errors and messages), §11 slices 5–6

**Phase 1 plan sequence:**

| Plan | Content (spec 02 §11 slices) |
|---|---|
| 1a | slice 1 skeleton + release tooling; slice 2 Lang; TextMate grammar; `check`/`fmt`/`plan` |
| 1b | slice 3 Timeline; slice 4 runner core with fakes (scheduler, executors, input queue, safety cleanup) |
| **1c (this)** | slices 5–6: SendInput driver + high-res path sampler, window controller, target host, UIA/coordinate/marker resolvers, `dry-run --highlight`, `rehearse` |
| 1d | slice 7: WGC capture, FrameStamper, FFmpeg encoder, preflight, `run` end-to-end, `takes` |
| 1e | slices 8–10: TargetApp + RealScreen tests + sync probe, `pick`, `render --plain`, exit demo |

## Decisions taken in this plan

- **Exact virtual-screen normalization in `SendInputMath`**: Windows maps `MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK`
  coordinates `norm ∈ [0, 65535]` back to screen pixels via `origin + floor((norm * span) / 65536)`. Using the center of
  the target pixel `ceil(((px - origin + 0.5) * 65536.0) / span) - 1` guarantees that every physical pixel across
  single-monitor and negative-origin multi-monitor setups maps back to the exact intended pixel `px`.
- **High-resolution waitable timer in `HighResTimer`**: `TakeClock.DelayAsync` uses `CreateWaitableTimerExW` with
  `CREATE_WAITABLE_TIMER_HIGH_RESOLUTION` (`0x00000002`) for sub-millisecond waits instead of `Task.Delay` / `Thread.Sleep`
  (whose 15.6 ms tick granularity would make 240 Hz pointer glides coarse).
- **DWM extended-frame compensation in `Win32WindowController.PlaceAsync`**: On Windows 10/11, `SetWindowPos` positions
  the window rect including the invisible ~7 px DWM resize shadow, whereas WGC captures `DWMWA_EXTENDED_FRAME_BOUNDS`
  (the visible window). `PlaceAsync` measures the delta between `GetWindowRect` and `DWMWA_EXTENDED_FRAME_BOUNDS` and
  expands the `SetWindowPos` rectangle accordingly so the visible frame lands at the exact `place` coordinates and size.
- **`IUiaBackend` seam over `FlaUI.UIA3`**: `LiveTargetResolver` and `SelectorMatcher` operate on `IUiaBackend` /
  `UiaElementNode`. In production `FlaUiaBackend` wraps `FlaUI.UIA3`; in unit tests `InMemoryUiaBackend` lets us test
  role shorthands, per-target `role` templates (`{name}`), per-target `part` overrides (`part header of pane`), `>` vs
  `>>` chains, offscreen filtering, `#n` indexing, retry loops, and Levenshtein suggestions without launching a GUI app.
- **No real mouse movement in default tests**: All unit tests in `Stagecraft.Runner.Tests` and `Stagecraft.Cli.Tests`
  use `ISendInputInterop`, `IWindowInterop`, `IUiaBackend`, and `IRunnerCliServices` fakes so `dotnet test` and
  `./build.ps1` never touch the user's cursor or windows.

## Global Constraints

- .NET 10 SDK 10.0.101; C# `latest`; `Nullable` enable; `TreatWarningsAsErrors` true; .NET analyzers on.
- Use xunit with plain `Assert`. Keep every source file under ~400 lines.
- Chain PowerShell commands with `;`, never `&&`.
- Commit after each task using `git commit -F <file>` with title and body only — no `Co-Authored-By` or AI attribution.
- Never move the real mouse during unit tests. `./build.ps1` must stay green.

## Review Focus

- `SendInputMath.NormalizeVirtualScreen` round-trips every pixel on both primary (`0..2560`) and negative-offset
  secondary (`-1920..4480`) virtual desktops.
- `Win32WindowController` never terminates processes that were attached (`attach`) rather than launched (`launch`) on
  run teardown (the clockt safety rule).
- `SelectorMatcher` honours `TargetDecl.Roles` (`{name}` parameter substitution) and `TargetDecl.Parts` (`part header of pane`),
  skips `IsOffscreen` elements unless `#n` is specified, fails with `STG2102` on unindexed ambiguity, and includes top-5
  Levenshtein/prefix suggestions on `STG2101` not-found.
- `dry-run` and `rehearse` print the pre-run summary (target, monitor, capture rect, duration, panic key) and wait for
  confirmation before touching the screen unless `--yes` is passed.

---

### Task 1: Win32 `SendInputDriver` and High-Resolution Waitable Timer (`HighResTimer` & `TakeClock`)

**Files:**
- Create: `src/Stagecraft.Runner/Win32/NativeInputMethods.cs`,
  `src/Stagecraft.Runner/Win32/SendInputDriver.cs`,
  `src/Stagecraft.Runner/Win32/HighResTimer.cs`,
  `tests/Stagecraft.Runner.Tests/SendInputDriverTests.cs`
- Modify: `src/Stagecraft.Runner/Abstractions/ITakeClock.cs`

**Interfaces & Behaviour:**
- `ISendInputInterop`:
  - `VirtualScreenBounds GetVirtualScreenBounds()` (`SM_XVIRTUALSCREEN`, `SM_YVIRTUALSCREEN`, `SM_CXVIRTUALSCREEN`, `SM_CYVIRTUALSCREEN`).
  - `PixelPoint GetCursorPos()`, `uint GetDoubleClickTimeMs()`, `ushort MapVirtualKeyToScanCode(ushort vk)`.
  - `uint SendInputs(ReadOnlySpan<NativeInput> inputs)`.
- `SendInputMath`:
  - `NormalizeVirtualScreen(int pixel, int origin, int span)` → `int` in `[0, 65535]`.
  - `IsExtendedKey(ushort vk)` → `true` for arrows (`0x25..0x28`), `Insert` (`0x2D`), `Delete` (`0x2E`), `Home` (`0x24`),
    `End` (`0x23`), `PageUp` (`0x21`), `PageDown` (`0x22`), `LWin`/`RWin` (`0x5B`/`0x5C`), `Apps`/`Menu` (`0x5D`),
    `PrintScreen` (`0x2C`), `RControl` (`0xA3`), `RMenu` (`0xA5`).
- `SendInputDriver(ISendInputInterop? interop = null) : IInputDriver`:
  - Implements `MoveCursor`, `MouseButton`, `MouseWheel`, `Key`, `UnicodeChar`, `GetCursorPosition`, `DoubleClickIntervalSeconds`.
- `HighResTimer`:
  - Uses `CreateWaitableTimerExW(IntPtr.Zero, null, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS)` and
    `SetWaitableTimer` (100-ns relative negative intervals) for sub-millisecond delays in `TakeClock.DelayAsync`.

- [x] **Step 1: Write failing tests in `SendInputDriverTests.cs`**
- [x] **Step 2: Run tests to verify they fail**
- [x] **Step 3: Implement `NativeInputMethods`, `SendInputDriver`, `HighResTimer`, and update `TakeClock`**
- [x] **Step 4: Run tests to verify they pass**
- [x] **Step 5: Commit** — `Add Win32 SendInput driver and high-resolution waitable timer`

---

### Task 2: Win32 Window Controller, Target Host, UIPI Check, and Shell Runner

**Files:**
- Create: `src/Stagecraft.Runner/Win32/NativeWindowMethods.cs`,
  `src/Stagecraft.Runner/Win32/Win32WindowController.cs`,
  `src/Stagecraft.Runner/Win32/ProcessShellRunner.cs`,
  `tests/Stagecraft.Runner.Tests/Win32WindowControllerTests.cs`

**Interfaces & Behaviour:**
- `IWindowInterop`:
  - Abstracts Win32 window enumeration (`EnumTopLevelWindows`), monitor enumeration (`GetMonitors`), window rect & DWM
    extended frame bounds (`GetWindowRect`, `GetExtendedFrameBounds`), window state (`IsMinimized`, `IsMaximized`,
    `ShowWindowRestore`, `SetWindowPosition`), foreground activation (`GetForegroundWindow`, `TryForceForeground`),
    elevation check (`IsCurrentProcessElevated`, `IsProcessElevated`), process launch (`StartProcess`), process tree
    discovery (`GetDescendantPids`), and `CloseWindowMessage` / `KillProcessTree`.
- `Win32WindowController : IWindowController`:
  - `LaunchOrAttachAsync`:
    - When `target.Launch` is set and `!target.Attach`: starts the process with interpolated `Launch`, `Args`, `Cwd`,
      and `Env` overrides; polls up to `ReadyTimeout` for a visible top-level window matching `target.Window` (`Title`
      exact/regex, `Process`, `ClassName`) and belonging to the launched PID or its descendants.
    - When `target.Attach`: finds all visible top-level windows matching `target.Window`. Fails with `STG2104` if 0
      match, or `STG2105` if >1 match (listing matched window titles and HWNDs).
    - Checks UIPI: if target PID is elevated and Stagecraft is not, throws `RunnerException("STG2204", ...)`.
  - `PlaceAsync`:
    - Resolves `MonitorRef` (`Primary`, 1-based `Index`, or `Device` name), computes target extended bounds relative to
      monitor `WorkArea` (or `Bounds`), restores window if minimized/maximized, compensates for the invisible DWM frame
      margin (`windowRect - extendedFrameRect`), calls `SetWindowPosition`, verifies `GetExtendedFrameBounds` matches
      within 2 px, and retries once if needed.
  - `FocusAsync`:
    - Uses `TryForceForeground` (`AllowSetForegroundWindow` + `AttachThreadInput` + `SetForegroundWindow`), verifies
      `GetForegroundWindow() == hwnd`, retries once after 25 ms, and throws `RunnerException("STG2203", ...)` on failure.
  - `CloseAsync`:
    - Sends `WM_CLOSE`, waits up to 3 s for exit, then kills the process tree only if the process was launched by this
      run or `force == true`. Never kills an attached process on normal teardown.
- `ProcessShellRunner : IShellRunner`:
  - Runs `run "..."` commands via `cmd.exe /d /s /c` (default) or `powershell.exe` / `pwsh`, capturing stdout and stderr
    and enforcing `timeoutSeconds`.

- [x] **Step 1: Write failing tests in `Win32WindowControllerTests.cs`**
- [x] **Step 2: Run tests to verify they fail**
- [x] **Step 3: Implement `NativeWindowMethods`, `Win32WindowController`, and `ProcessShellRunner`**
- [x] **Step 4: Run tests to verify they pass**
- [x] **Step 5: Commit** — `Add Win32 window controller, target host, UIPI check and shell runner`

---

### Task 3: Win32 Low-Level Safety Hooks & Panic Hotkey (`Win32SafetyHook`)

**Files:**
- Create: `src/Stagecraft.Runner/Win32/Win32SafetyHook.cs`,
  `tests/Stagecraft.Runner.Tests/Win32SafetyHookTests.cs`

**Interfaces & Behaviour:**
- `Win32SafetyHook : IDisposable`:
  - Connects OS low-level mouse/keyboard hooks (`WH_MOUSE_LL = 14`, `WH_KEYBOARD_LL = 13`) and `RegisterHotKey`
    (`MOD_CONTROL | MOD_ALT`, `VK_PAUSE = 0x13`) to `SafetyMonitor`.
  - Exposes static/internal packet processors `ProcessMouseHookEvent(int msg, MouseLowLevelHookStruct data, SafetyMonitor monitor)`
    and `ProcessKeyboardHookEvent(int msg, KeyboardLowLevelHookStruct data, SafetyMonitor monitor)`:
    - Ignores any event with `LLMHF_INJECTED` (`0x01`) or `LLMHF_LOWER_IL_INJECTED` (`0x02`) or `LLKHF_INJECTED` (`0x10`).
    - Forwards physical mouse moves (`WM_MOUSEMOVE = 0x0200`) and physical mouse buttons (`WM_LBUTTONDOWN`, `WM_RBUTTONDOWN`,
      `WM_MBUTTONDOWN`) or physical keys (`WM_KEYDOWN = 0x0100`, `WM_SYSKEYDOWN = 0x0104`) to `SafetyMonitor`.
    - Handles `WM_HOTKEY = 0x0312` by calling `monitor.TriggerPanicHotkey()`.
  - Can start/stop a background STA message-loop thread when `Start()` is called for a live run, and cleanly posts
    `WM_QUIT` on `Dispose()`.

- [x] **Step 1: Write failing tests in `Win32SafetyHookTests.cs`**
- [x] **Step 2: Run tests to verify they fail**
- [x] **Step 3: Implement `Win32SafetyHook`**
- [x] **Step 4: Run tests to verify they pass**
- [x] **Step 5: Commit** — `Add Win32 low-level safety hooks and panic hotkey monitor`

---

### Task 4: UIA Target Resolver (`IUiaBackend`, `FlaUiaBackend`, `SelectorMatcher`, `LiveTargetResolver`, `LiveConditionProbe`)

**Files:**
- Modify: `Directory.Packages.props`, `src/Stagecraft.Runner/Stagecraft.Runner.csproj`
- Create: `src/Stagecraft.Runner/Resolution/IUiaBackend.cs`,
  `src/Stagecraft.Runner/Resolution/FlaUiaBackend.cs`,
  `src/Stagecraft.Runner/Resolution/SelectorMatcher.cs`,
  `src/Stagecraft.Runner/Resolution/LiveTargetResolver.cs`,
  `src/Stagecraft.Runner/Resolution/LiveConditionProbe.cs`,
  `tests/Stagecraft.Runner.Tests/TargetResolutionTests.cs`

**Interfaces & Behaviour:**
- `IUiaBackend` & `UiaElementNode`:
  - `UiaElementNode`: `Name`, `AutomationId`, `ControlType`, `ClassName`, `HelpText`, `RuntimeId`, `Bounds` (`PixelRect`),
    `IsOffscreen`, `IsEnabled`, `HasKeyboardFocus`, `ValueText`, `Children` (`IReadOnlyList<UiaElementNode>`).
  - `IUiaBackend`: `UiaElementNode? GetWindowRoot(nint hwnd)`, `UiaElementNode? GetFocusedElement()`,
    `UiaElementNode? GetElementAtPoint(PixelPoint screenPoint)`.
- `SelectorMatcher`:
  - Expands role shorthands (`tab:"web"`) using `TargetDecl.Roles` if overridden (substituting `ParameterName("name")`
    with `"web"`), else `SelectorVocabulary.RoleControlTypes`.
  - Evaluates `SimpleSelector` and `ChainSelector` (`>` descendants, `>>` direct children).
  - Filters out `IsOffscreen == true` unless `SimpleSelector.Index` (`#n`) is specified.
  - Applies 1-based `#n` index in document order; throws `RunnerException("STG2102", ...)` if multiple elements match
    without `#n` (listing matched element names, control types, and rects).
  - When 0 elements match, builds a `STG2101` message with up to 5 closest element names in the window ranked by
    Levenshtein distance (≤ 3) and case-insensitive prefix/substring match, formatted as `"Name" (ControlType)`.
  - Supports `TargetDecl.Parts` (e.g. `part header of pane = ui[id="pane-header"]`) when an `AnchoredTarget` uses a part
    name (`.header` / `.title`).
- `LiveTargetResolver : ITargetResolver`:
  - Retries selector resolution every 50 ms on `ITakeClock` up to `context.TimeoutSeconds` before throwing `STG2101`.
  - Resolves `WindowPointTarget` (`px`, `dp`, `%`), `ScreenPointTarget`, `MarkerTarget`, `CursorTarget`, `FocusedTarget`,
    `WindowTarget`, `AnchoredTarget`, `OffsetTarget`, `BetweenTarget`, and all `RectExpr` variants.
- `LiveConditionProbe : IConditionProbe`:
  - Evaluates `ElementCondition` (`visible`, `hidden`, `enabled`, `focused`), `TextCondition` (`contains` exact or regex),
    `WindowCondition`, `FileExistsCondition`, `IdleCondition`, `NotCondition`, `AndCondition`, `OrCondition`.

- [x] **Step 1: Write failing tests in `TargetResolutionTests.cs`**
- [x] **Step 2: Run tests to verify they fail**
- [x] **Step 3: Add `FlaUI.UIA3` package and implement `IUiaBackend`, `FlaUiaBackend`, `SelectorMatcher`, `LiveTargetResolver`, and `LiveConditionProbe`**
- [x] **Step 4: Run tests to verify they pass**
- [x] **Step 5: Commit** — `Add UIA target resolver, role/part overrides, suggestions and condition probe`

---

### Task 5: Highlight Overlay (`IHighlightOverlay`, `Win32HighlightOverlay`) and `DryRunInspector`

**Files:**
- Create: `src/Stagecraft.Runner/Execution/DryRunInspector.cs`,
  `src/Stagecraft.Runner/Win32/Win32HighlightOverlay.cs`,
  `tests/Stagecraft.Runner.Tests/DryRunInspectorTests.cs`

**Interfaces & Behaviour:**
- `IHighlightOverlay`:
  - `Task HighlightAsync(PixelRect screenRect, string label, double durationSeconds = 0.25, CancellationToken ct = default)`.
- `Win32HighlightOverlay : IHighlightOverlay, IDisposable`:
  - Creates a topmost, layered, click-through (`WS_EX_TOPMOST | WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW`)
    popup window that renders a 3 px high-contrast border around `screenRect` for `durationSeconds`, then hides.
- `DryRunInspector`:
  - Launches/attaches declared targets via `IWindowController` (and waits for `ready when`), then walks every statement
    in `Plan.Root` in order **without injecting mouse or keyboard input**.
  - Resolves every `TargetExpr` (`target`, `to`, `from`, `pointing`, `around`, `at`) and `RectExpr` (`rect`) via
    `ITargetResolver`, recording `DryRunEntry(StepId, Verb, Src, ExpressionText, ScreenPoint, ScreenRect, Element)`
    and optionally calling `IHighlightOverlay.HighlightAsync`.
  - Always closes targets that were launched by the dry-run in `finally`.

- [x] **Step 1: Write failing tests in `DryRunInspectorTests.cs`**
- [x] **Step 2: Run tests to verify they fail**
- [x] **Step 3: Implement `DryRunInspector` and `Win32HighlightOverlay`**
- [x] **Step 4: Run tests to verify they pass**
- [x] **Step 5: Commit** — `Add DryRunInspector and Win32 highlight overlay`

---

### Task 6: CLI `dry-run [--highlight] [--yes]` and `rehearse [--speed <n>] [--yes] [--from <checkpoint>]`

**Files:**
- Modify: `src/Stagecraft.Cli/Stagecraft.Cli.csproj`,
  `src/Stagecraft.Cli/CliApp.cs`,
  `src/Stagecraft.Cli/HelpText.cs`
- Create: `src/Stagecraft.Cli/RunnerCliServices.cs`,
  `src/Stagecraft.Cli/Commands/PreRunPrompt.cs`,
  `src/Stagecraft.Cli/Commands/DryRunCommand.cs`,
  `src/Stagecraft.Cli/Commands/RehearseCommand.cs`,
  `tests/Stagecraft.Cli.Tests/DryRunAndRehearseCliTests.cs`

**Interfaces & Behaviour:**
- `CommandArgs`:
  - Extended with `IReadOnlyDictionary<string, string> Options` so flags taking values (`--speed 2`, `--from setup`) work
    alongside boolean flags (`--highlight`, `--yes`, `--json`, `--check`).
- `PreRunPrompt`:
  - Prints the pre-run summary before any real-screen action (`dry-run` / `rehearse`): target app/window, monitor,
    capture rectangle, estimated duration, panic key (`Ctrl+Alt+Pause`), and whether the mouse/keyboard will move.
  - Waits for Enter from `TextReader stdin` unless `--yes` is passed; returns `false` (exit 3 `Aborted`) if the user
    types `n`/`q` or EOF.
- `DryRunCommand`:
  - `stagecraft dry-run <script> [--highlight] [--yes]`
  - Validates script (exit 1 on errors), prompts if `--highlight` (unless `--yes`), runs `DryRunInspector`, prints each
    resolved target with its coordinates and element metadata, and returns `0` on success or `2` (`RuntimeFailure`) if
    any target could not be resolved.
- `RehearseCommand`:
  - `stagecraft rehearse <script> [--speed <n>] [--yes] [--from <checkpoint>]`
  - Validates and plans script, prints the pre-run summary and waits for Enter unless `--yes`, runs `RunOrchestrator`
    without video capture (`WriteTakeFiles = false` by default for rehearse, logging step timings to stdout), and maps
    `Complete` → `0`, `Failed` → `2`, `Aborted` → `3`.

- [x] **Step 1: Write failing tests in `DryRunAndRehearseCliTests.cs`**
- [x] **Step 2: Run tests to verify they fail**
- [x] **Step 3: Implement `RunnerCliServices`, `PreRunPrompt`, `DryRunCommand`, `RehearseCommand`, and update `CliApp` / `HelpText`**
- [x] **Step 4: Run tests to verify they pass; run `./build.ps1` to verify release build and packaging**
- [x] **Step 5: Commit** — `Add dry-run and rehearse CLI commands`, then update `CLAUDE.md` and commit `Update project status after plan 1c`.
