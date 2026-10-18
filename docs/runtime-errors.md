# Runtime errors and warnings (STG2xxx)

Codes reported while a script runs (`dry-run`, `rehearse`, `run`, `pick`). Script checking codes (`STG0xxx`) are
listed in [language-reference.md](language-reference.md). Errors that belong to a statement are printed as
`demo.stage:14:5  error STG2101  message`, appear as `error` events in `events.jsonl` (with `src`), and are the
`code` of the `--ipc` `done` message ([ipc-protocol.md](ipc-protocol.md)).

Exit codes: 1 script or usage error, 2 runtime failure, 3 aborted, 4 environment.

## Targets and synchronisation (21xx) — exit 2

| Code | Severity | Meaning |
|---|---|---|
| STG2101 | error | A selector (or `focused`) matched no element in the target window or its popups within `target-timeout`; the message lists the closest names. |
| STG2102 | error | A selector matched several elements and has no `#n` index; the message lists the matches with their rectangles. Also raised by `wait until`/`ready when` conditions on an ambiguous selector. |
| STG2103 | error | A target's `ready when` condition did not hold within its ready timeout (also in `dry-run`). |
| STG2104 | error | The target window was not found: `attach` matched nothing, a launched app created no window within its timeout, or a statement names a target that was never launched or attached. |
| STG2105 | error | `attach` matched more than one window; make the `window` match more specific. |
| STG2106 | warning | A tracked rectangle (`redact`/`highlight` tracking) lost its element; tracking stopped, the run continues. |
| STG2107 | warning | `idle <d>` ran without a capture to watch (rehearse, or a `ready when` before recording starts), so it waited its full duration instead of for the app to stop repainting. |
| STG2108 | error | `wait until` timed out before its condition held. |
| STG2109 | error | `place … on monitor` / `target … place` names a monitor that does not exist; the message lists the connected monitors. |
| STG2110 | error | `pick`: the point or element under the cursor is outside the target window; nothing was saved. |

## Script control, focus and safety (22xx)

| Code | Severity | Exit | Meaning |
|---|---|---|---|
| STG2200 | error | 2 | `fail "message"` in the script, or an unexpected internal error during the run. |
| STG2201 | error | 1 | `--from <checkpoint>` names a checkpoint the script does not have; the message lists the checkpoints. Checked before anything runs. |
| STG2203 | error | 2 | Windows refused to bring the target to the foreground (foreground lock) for `focus` or before keyboard input. Click the window once, then retry. |
| STG2204 | error | 2 | The target runs elevated (Administrator) and Stagecraft does not; Windows (UIPI) blocks input into it. |
| STG2205 | error | 2 | A `run "…" wait` command exited with a non-zero code (its output is in run.log). |
| STG2207 | error | 2 | `close` on a window the run attached to: Stagecraft only closes what it launched. |
| STG2208 | error | 2 | A press or scroll was not sent because another program's window was on top at the cursor, even after bringing the target to the front. Checked before every press, never before a release; scripts without targets are not checked. Move the other window or click the target once, then retry. |
| STG2299 | error | 3 | The run was aborted: panic hotkey (Ctrl+Alt+Pause) or Ctrl+C, human interference with `on-interference abort` (or "abort" at the pause prompt), a declined preflight, an `abort`/closed stdin under `--ipc`, or cancellation by the caller. Held buttons and keys are released and logged as `pointer.up`/`key.up`. |

## Environment: FFmpeg, capture, displays (24xx) — exit 4

| Code | Severity | Meaning |
|---|---|---|
| STG2401 | error | FFmpeg ≥ 6.0 not found or unusable. Discovery: `--ffmpeg <path>`, `STAGECRAFT_FFMPEG`, `%APPDATA%\fezcode\Stagecraft\settings.json` `"ffmpegPath"`, then `PATH`. |
| STG2402 | error | Capture or encoding failed during the take (FFmpeg exited, frames could not be copied); the take is marked failed. |
| STG2403 | error | The capture target produced no frame (minimized, closed, or on a disconnected display). |
| STG2404 | error | The declared capture monitor or region does not exist. |
| STG2405 | error | Windows.Graphics.Capture is not supported on this system (Windows 10 1903+ required). |
| STG2406 | error | No H.264 encoder passed its test encode, the `--encoder` value is unknown (exit 1, checked up front), or the requested encoder failed its test encode. |

## Related runtime warnings with language codes

| Code | Meaning |
|---|---|
| STG0301 | An `at` pin started late at run time; the warning gives the lateness. |
| STG0702 | The captured window was resized during the take; frames are letterboxed to the initial size. |
