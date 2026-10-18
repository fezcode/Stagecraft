# `--ipc` protocol (version 1)

The Studio runs live work in a child process so a stuck run can be killed and the Studio window is never part of
the input it drives (spec 05 §5):

```
stagecraft run <script> --ipc [--out <dir>] [--preflight] [--from <checkpoint>] [--fps n] [--encoder …] …
stagecraft rehearse <script> --ipc [--speed n] [--from <checkpoint>]
stagecraft dry-run <script> --ipc [--highlight]
```

- **stdout** carries only protocol messages: UTF-8 JSON, one object per line (`\n`), every object has `"type"`.
- **stderr** carries human text (the lines the command would print on a console, diagnostics, warnings).
- **stdin** carries the Studio's replies, also one JSON object per line. Unknown types and non-JSON lines are
  ignored (with a note on stderr).
- `--ipc` means the user already confirmed in the Studio: the pre-run prompt is skipped. The panic hotkey
  (Ctrl+Alt+Pause), the low-level interference hooks and Ctrl+C stay armed exactly as on a console; the
  interference prompt is sent as `paused` instead of being asked on the console.
- Exit codes are the CLI's: 0 ok, 1 script or usage error, 2 runtime failure, 3 aborted, 4 environment.

## Messages out (stdout)

In order of appearance. Only `hello` and `done` are always sent; a script error goes straight from `hello` to `done`.

| type | fields | when |
|---|---|---|
| `hello` | `protocol` (1), `command` (`run`/`rehearse`/`dry-run`), `script` (full path) | first line, always |
| `plan` | `duration` `{lo, hi}`, `nodes` — the same node objects as `stagecraft plan --json` (`id`, `kind`, `verb`, `label`, `text`, `line`, `start {lo,hi}`, `end {lo,hi}`, `async`, `hidden`, `repeat`, `depth`), flattened in document order | after the script checked clean |
| `phase` | `phase`: `launching` → `ready` → [`preflight`] → [`recording`] → `running` → `stopping` | as the run enters each stage (`preflight` only when a snapshot is asked for, `recording` only for `run`; `dry-run` sends `launching`, `running`, `stopping`) |
| `step` | `id` (`s3`), `verb`, `line`, `col`, `state` (`begin`/`end`), `status` (`ok`/`late`/`failed` on `end`, `null` on `begin`), `t` (take seconds) | for every executed statement |
| `event` | `event`: the take event object exactly as written to `events.jsonl` | for `target.resolved`, `warning`, `error` and `log` events (not pointer/key samples). Events before t0 (launch, ready-wait) are sent too, with `t` = 0, although they never reach `events.jsonl`. In `dry-run`, `target.resolved` carries **screen** pixels (no capture runs). |
| `preflight` | `path` of `preflight.png` | then the run waits for a `preflight` reply (only when a snapshot is taken: monitor/region capture or `--preflight`, and not `--yes`) |
| `paused` | `reason` (e.g. `human key 'a' pressed at 3.20s`) | interference with `on-interference pause`; the run waits for `resume` or `abort` |
| `done` | `status` (`complete`/`failed`/`aborted`), `exitCode` (0–4), `take` (take folder for `run`, else `null`), `code` (`STGxxxx` or `null`), `message` (human text or `null`; failures read `demo.stage:14:5  error STG2101  …`) | last line, always |

## Messages in (stdin)

| type | fields | effect |
|---|---|---|
| `preflight` | `approve`: `true`/`false` | answers a pending `preflight`; `false` aborts before recording starts (exit 3) |
| `resume` | — | ends a pending `paused` |
| `abort` | — | at any time: releases held buttons and keys (logged as `key.up`/`pointer.up`) and aborts (`SafetyMonitor.Abort`), message "aborted from the Studio", exit 3 |
| (end of file) | — | same as `abort`: a Studio that exits or crashes never leaves a run driving the desktop |

An abort that arrives before the run has started (for example stdin already closed) aborts it as soon as it
starts. While a `preflight` or `paused` reply is pending, `abort` or end of file answer it negatively.

## Example

```
{"type":"hello","protocol":1,"command":"run","script":"D:\\demos\\demo.stage"}
{"type":"plan","duration":{"lo":4.2,"hi":5.1},"nodes":[{"id":"s1","kind":"scene",…}]}
{"type":"phase","phase":"launching"}
{"type":"phase","phase":"ready"}
{"type":"phase","phase":"recording"}
{"type":"phase","phase":"running"}
{"type":"step","id":"s2","verb":"click","line":3,"col":3,"state":"begin","status":null,"t":0.5}
{"type":"event","event":{"t":0.5,"type":"target.resolved","step":"s2","src":"3:3","selector":"ui:\"Go\"",…}}
{"type":"step","id":"s2","verb":"click","line":3,"col":3,"state":"end","status":"ok","t":1.02}
{"type":"phase","phase":"stopping"}
{"type":"done","status":"complete","exitCode":0,"take":"D:\\demos\\takes\\2026-10-18_10-00-00_demo","code":null,"message":null}
```
