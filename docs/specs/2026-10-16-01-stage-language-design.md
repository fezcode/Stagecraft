# The `.stage` language

Status: **draft for review** (2026-10-16) · Shared by all phases · Parent: [00 overview](2026-10-16-00-overview-design.md)

The owner chose the **scenes and blocks** style:

```stage
scene "Merge tabs" {
  slide title 2s
  move to tab:"web"
  together {
    drag to tab:"api".middle 0.9s
    caption "drop on the middle" 2s
  }
}

scene "Drag panes" {
  together {
    zoom pane:"worker".header 1.4x
    drag to pane:"api".bottom 1.1s
  }
  zoom out
}
```

This spec makes that precise: lexical rules, grammar, semantics of time, every statement, targets, the
standard library of cursors/effects/transitions, and diagnostics. Phase 1 must parse **everything** in this
document (so scripts written for later phases already validate) but only **executes** live actions; render
directives are validated and logged (spec 02 §6.3).

---

## 1. Design principles

1. **Reads like a storyboard.** A non-programmer should understand a script aloud.
2. **Relative time by default.** Statements run one after another; inserting a step never requires renumbering.
   Absolute pinning exists (`at`) but is the exception.
3. **Every action has a sensible default duration**; explicit durations override.
4. **Live vs. render is explicit in the reference** (each statement is tagged *live*, *render* or *both*), but the
   author never has to care — they write one script.
5. **Forgiving parser, strict validator.** The parser recovers from errors and reports all of them with precise
   line/column ranges; the validator catches unknown targets, impossible durations, unknown styles, etc.
6. **Extensible by name.** Cursors, effects, transitions, easings, slide layouts, selector kinds are looked up by
   name in registries, so new ones never need grammar changes.

## 2. Lexical structure

- Encoding UTF-8 (BOM tolerated). Line endings LF or CRLF.
- **Comments**: `#` to end of line, and `//` to end of line. Block comments `/* … */` (non-nesting).
- **Statements are newline-terminated.** A statement may continue on the next line when the line ends with `\`,
  or while inside `(` `)` or `[` `]`. `;` may separate statements on one line.
- **Indented continuation lines**: a line indented deeper than the statement above it that does **not** start a
  statement keyword is an *option continuation* of that statement (see `caption` in the example of §8). Rule: if
  the first token of an indented line is a known *option name* of the previous statement, it continues it.
- **Identifiers**: `[A-Za-z_][A-Za-z0-9_-]*` (hyphen allowed inside: `arrow-modern`, `ease-out`).
- **Keywords** are contextual (a keyword can be used as an identifier where unambiguous), except the block/flow
  words: `scene together sequence repeat define use import let at`.
- **Strings**: `"…"` with escapes `\" \\ \n \t \u{1F600}`; raw strings `r"C:\path\no-escapes"`;
  triple-quoted `"""…"""` for multi-line text (common leading indentation removed, like C# raw strings).
  **Interpolation**: `"{name}"` inside a normal string substitutes a `let` variable or a parameter; `{{` and `}}`
  are literal braces.
- **Numbers**: `12`, `0.5`, `.5`, `-3`, `1_000`.
- **Durations**: number + unit, no space: `ms`, `s`, `m` → `600ms`, `0.6s`, `1.5m`. A bare number where a duration is
  expected is an error (forces clarity). Frames: `12f` (converted using the canvas fps).
- **Scale factors**: `1.4x`. **Percentages**: `50%`. **Angles**: `15deg`.
- **Colors**: `#rgb`, `#rrggbb`, `#rrggbbaa`, named theme tokens `accent`, `ink`, `paper`, … (spec 03 §9), and
  `rgb(…)`/`hsl(…)` functions.
- **Sizes / points**: `1600x960`, `(120, 225)`, `(50%, 80%)`, `(12dp, 40dp)`.
- **Key chords**: `ctrl+shift+p`, `alt+f4`, `win+d`, `enter`, `f5`, `ctrl+alt+delete` (rejected: never injectable).
  Names are case-insensitive; full list in §7.4.

## 3. File structure

```
file        := header* (definition | scene | statement)*
header      := title | output | canvas | target | capture | theme | cursor-default | speed | import | let | use-preset
```

A script is **one file**, optionally importing others (`import "common.stage"` brings in its `define`s, `let`s and
`marker`s, never its scenes). Top-level statements outside any scene form an implicit scene named after the file.

### 3.1 Header statements

```stage
title "clockt — merge tabs and drag panes"
output "out/merge-and-drag.mp4"                  # default: <script-name>.mp4 next to the script
canvas 1920x1080 fps 60                          # final video size and frame rate (render). Default: target size, 60
speed 1.0                                        # global multiplier for all durations (rehearse fast with 2.0)
theme "midnight"                                 # render/slide theme (spec 03 §9, spec 04 §6)
cursor arrow-modern size 1.2 tilt on             # default cursor (render)
use preset "screen-studio"                       # bundle of render defaults (spec 03 §12)

target "clockt" {
  launch r"D:\Apps\clockt\clockt.exe" cwd r"D:\clockt-demo"
  env CLOCKT_HOME = "{take}/clockt-home"          # {take} = this take's folder; isolates app data
  env CLOCKT_PIPE = "stagecraft-{run-id}"
  window title ~ "clockt" process "clockt.exe"    # how to find its window (regex with ~, exact with =)
  place on monitor 2 at (240, 120) size 1600x960  # move/resize before recording
  ready when ui:"New Terminal" visible timeout 20s
  close on finish                                  # kill what we launched when the run ends (default: on)
}

capture window "clockt"                          # default: the first target's window
# capture monitor 2                              # explicit monitor capture (privacy preflight applies)
# capture region monitor 2 (0,0) 1920x1080
```

- Multiple `target` blocks are allowed (e.g. the app + a browser); actions address them with `in "name"` or by
  selector prefixes (§5). The capture follows exactly one window or region for the whole take.
- `attach` instead of `launch` uses an already running instance (`window title ~ "…"` must match exactly one).
- `place` is applied before capture starts and re-applied if the window moves (logged as an event).

### 3.2 Variables and definitions

```stage
let pace = 0.8s
let api = tab:"api"

define merge(src, dst) {
  move to {src}
  drag to {dst}.middle {pace}
}

scene "…" {
  use merge(tab:"web", {api})
}
```

- `let` binds a value (string, number, duration, selector, point, color). Scope: file/scene/block lexical.
- `define name(params) { … }` defines a reusable block; `use name(args)` expands it inline (hygienic: its own `let`s
  stay local). Recursion is an error.
- `marker @name = <point-expression>` defines a named point (§5.4). Markers live in the script or in a sidecar
  `<script>.markers.stage` written by the picker; both are merged (script wins on conflict, with a warning).

## 4. Time model

Every statement occupies an interval `[start, end)` on the take's timeline.

- **Sequence** (default inside `scene`, `sequence`, `repeat`, `define` bodies): each child starts when the previous
  ends.
- **`together { … }`**: all children start at the block's start; the block ends when the **longest** child ends.
  Children of a `together` may themselves be `sequence { … }` blocks.
- **Duration-less render directives** (e.g. `cursor hand`) take 0 s and apply from their start.
- **Duration-bearing directives that do not block** (`caption "x" 2s` inside a sequence): by default they *do*
  occupy their duration. Add `async` to let the sequence continue immediately while the directive keeps running:
  `caption "x" 2s async`. (Inside `together`, `async` is redundant.)
- **`wait <duration>`** — idle time. **`wait until <condition> [timeout <d>]`** — live condition (§7.6).
- **`at <time>`** — pins a statement to an absolute time from the scene start (`at 4s`) or the take start
  (`at take 12s`). If the previous statement has not finished by then, it is a validation **warning** at check time
  (when estimable) and a **runtime warning** (the statement starts late) at run time.
- **`hold <duration>`** after any live action extends its end (e.g. keep the mouse button down: `drag … hold 400ms`).
- **Global `speed`** multiplies every authored duration except `at` pins and `wait until` timeouts.
- **Scene boundaries** are logged (`scene.begin/end`) and become chapter markers in the render.
- **Slides** (`slide …`) are *insertions*: by default the live recording **pauses** (no input, capture continues but
  the renderer cuts those frames) while the slide shows; `slide … over` overlays the slide on top of live video
  instead (spec 04 §3).

## 5. Targets — saying *where*

Every pointer action takes a **target expression** resolving to a point (and usually a rectangle, for zooms and
highlights).

### 5.1 Selector kinds

| Form | Meaning | Resolution |
|---|---|---|
| `ui:"Merge Into"` | UI Automation element whose **Name** equals the string (case-sensitive, trimmed) | FlaUI, scoped to the current target window by default |
| `ui:~"^Merge"` | Name matches regex | |
| `ui[type=Button, name="Close", id="closeBtn", class="…"]` | Attribute match (any of `name`, `id`=AutomationId, `type`=ControlType, `class`=ClassName, `help`=HelpText) | |
| `ui:"Workspaces" > ui:"api"` | **descendant** (`>`) / **child** (`>>`) chains | |
| `ui:"api" #2` | the 2nd match (1-based) in document order | ambiguity without an index is an error at run time |
| `tab:"web"`, `pane:"worker"`, `button:"Split Right"`, `menu:"Merge Into"`, `item:"api"`, `field:"Filter"`, `link:"…"`, `text:"…"` | **role shorthands**: `ui[type=<mapped>, name=…]` | Mapping table §5.2; extendable per target with `role` (§5.3) |
| `window:"clockt"` | the target window itself | |
| `(120, 225)` | point relative to the **capture window's** top-left, physical px | |
| `(50%, 90%)` / `(12dp, 40dp)` | percent of window / logical px | |
| `screen(4320, 500)` | absolute virtual-desktop px (discouraged; warns) | |
| `@webRow` | named marker (§5.4) | |
| `cursor` | the current cursor position | |
| `focused` | the element with keyboard focus | |

### 5.2 Default role → ControlType mapping

`button`→Button, `tab`→TabItem, `item`→ListItem|TreeItem|MenuItem|DataItem, `menu`→MenuItem, `field`→Edit,
`check`→CheckBox, `radio`→RadioButton, `combo`→ComboBox, `link`→Hyperlink, `text`→Text, `pane`→Pane|Group|Custom,
`header`→Header|HeaderItem, `slider`→Slider, `window`→Window.

### 5.3 Per-app role overrides (for apps that do not expose standard control types)

Some apps (including clockt today) render custom controls whose ControlType is `Custom` or `Group`. Targets can
teach the resolver what a role means:

```stage
target "clockt" {
  …
  role tab   = ui[type=ListItem, class="SidebarItem", name={name}]
  role pane  = ui[type=Custom, id="pane:{name}"]
  part header of pane = ui[id="pane-header"]      # makes pane:"x".header resolve to a child, not a geometric band
}
```

`{name}` is the string given in the script (`tab:"web"` → name="web").

### 5.4 Markers

```stage
marker @webRow   = (120, 225)                     # window-relative
marker @plusBtn  = ui:"New Terminal".right + (-12, 0)
marker @dropZone = between(@webRow, @plusBtn) at 0.3
```

The phase 1 CLI picker (`stagecraft pick`, spec 02 §9) and the Studio picker write markers to the sidecar file.

### 5.5 Anchors, offsets, geometry

A selector resolving to an element has a rectangle; **anchors** pick a point on it:

`.center` (default) `.middle` (= center) `.top` `.bottom` `.left` `.right` `.top-left` `.top-right`
`.bottom-left` `.bottom-right` `.at(0.3, 0.9)` (fractions of the rect) — plus **parts**: `.header` (if a `part`
is defined, else the top band of height 32dp), `.title` (alias of header).

Edge anchors are inset: `.bottom` is 10% above the bottom edge (so dropping "on the bottom edge" of a pane lands
inside it). Override with `.bottom(0)` for the true edge, `.bottom(25%)` for deeper.

**Offsets**: `ui:"x".right + (8, 0)`, `- (0, 4dp)`. **Interpolation**: `between(a, b) at 0.5`.
**Rect expressions** (for zoom/highlight/redact): `rect(ui:"x")`, `rect(ui:"x") padded 24`, `union(a, b)`,
`rect((0,0), 400x300)`, `window`.

### 5.6 Resolution timing and failure

- Targets are resolved **when the statement starts** (not at parse time), because UI changes during the demo.
- If not found: retry every 50 ms until `target-timeout` (default 3 s, settable per statement `timeout 5s` or
  globally `set target-timeout 5s`); then fail the run with a diagnostic naming the selector, the window searched,
  and the closest names found (Levenshtein ≤ 3) — e.g. *"ui:"Merge in" not found; did you mean "Merge Into"?"*.
- Ambiguity (several matches, no `#n`) is an error listing the matches with their rectangles.
- Resolved targets are written to `resolved.json` (spec 02 §6.4) so renders and reviews can show what was hit.

## 6. Statement reference — structure

```
scene "Title" [options] { … }              # options: transition <name> <d>, background <color|preset>, chapter off,
                                            #   hidden (runs live but is cut from the render: setup/teardown scenes)
sequence { … }                              # explicit sequential group (mostly inside together)
together { … }                              # parallel group
repeat <n> { … }                            # n ≥ 1
use name(args)                              # expand a define
at <time> <statement>                       # pin
<statement> async                           # do not block the enclosing sequence
```

## 7. Live actions (executed by the runner)

Notation: `[x]` optional, `a|b` alternatives, `<d>` duration. Defaults in parentheses.

### 7.1 Pointer

```
move to <target> [<d>] [ease <easing>] [path straight|arc|human]       # (auto by distance: 0.35–0.9 s, ease in-out, arc)
click [<target>] [<d>] [button left|right|middle] [hold <d>]            # if target given: move there first (auto d)
double-click [<target>]   right-click [<target>]   middle-click [<target>]
press [<target>] [button …]      release [button …]                     # split down/up
drag [from <target>] to <target> [<d>] [ease …] [path …] [hold <d>] [pause-before <d>(150ms)] [pause-after <d>(150ms)]
hover <target> [<d>(600ms)]                                              # move there and dwell
scroll [<target>] up|down|left|right <amount> [<d>]                      # amount: notches (3) or px (120px)
```

- **Durations** of pointer motion: if omitted, `d = clamp(0.35 s, 0.9 s, 0.25 s + distance_px / 2200 px/s)`.
- **Paths**: `straight` (line), `arc` (default; a gentle quadratic Bézier bowed 6–10% of the distance,
  perpendicular, side chosen to avoid crossing the window edge), `human` (arc + slight overshoot-and-settle and
  micro-jitter ≤ 1.5 px; deterministic from a per-take seed).
- **Easings**: `linear`, `ease-in`, `ease-out`, `ease-in-out` (default, cubic), `smoothstep`, `expo-out`,
  `back-out`, `spring(stiffness, damping)`; registry-extensible.
- Pointer events are injected with `SendInput` at ≥ 240 Hz sampling of the path (configurable), absolute
  virtual-desktop coordinates. Every injected sample is also written to the event log (spec 02 §6.3).
- `drag` = press at source, `pause-before`, move along the path, `pause-after` (lets drop highlights show),
  release. Default `pause-after` is 150 ms; the clockt demo used 800 ms to let the drop hint be seen.

### 7.2 Keyboard

```
keys <chord> [<chord> …] [gap <d>(120ms)] [show|hide]        # e.g. keys ctrl+shift+p; `show` forces keycast
type "text" [<d>/char (40ms)] [jitter <d>(15ms)] [show|hide]   # unicode text via KEYEVENTF_UNICODE
hold-key <chord> for <d>                                       # hold modifiers while other things happen (in together)
```

`show`/`hide` override the keycast setting for that statement (render). Secrets: `type secret "…"` is typed but
logged as `•••` and never shown by keycast.

### 7.3 Windows and apps

```
focus <window-target>            # bring to front (SetForegroundWindow with the AttachThreadInput dance)
place <window-target> [on monitor n] [at (x,y)] [size WxH]
maximize|restore|minimize <window-target>
launch "<exe>" [args "…"] [cwd "…"] [env K="v" …] [as "name"]  # mid-script launches (e.g. a second app)
close <window-target> [force]
run "<shell command>" [shell pwsh|cmd] [wait|no-wait] [timeout <d>]   # setup/teardown; output to run.log
```

### 7.4 Key names

Modifiers `ctrl shift alt win`; letters/digits; `f1`–`f24`; `enter tab space backspace delete escape esc insert
home end pageup pagedown up down left right capslock printscreen pause menu`; punctuation by name or char
(`comma`, `,`, `period`, `slash`, `minus`, `plus`, `equals`, `semicolon`, `quote`, `backquote`, `lbracket`,
`rbracket`, `backslash`); media keys (`volumeup` …). Rejected: `ctrl+alt+delete` (secure attention sequence).

### 7.5 Synchronisation

```
wait <d>
wait until <condition> [timeout <d>(10s)] [poll <d>(50ms)]
```

Conditions: `<selector> visible|hidden|enabled|focused`, `<selector> text = "…"|~ "regex"`,
`window "<title>" open|closed`, `idle <d>` (no repaint in the capture for d — uses capture frame diffs),
`file "<path>" exists`, `not <cond>`, `<cond> and|or <cond>`.

### 7.6 Script control

```
set <option> <value>        # target-timeout, keycast on|off, sample-rate 240, on-interference pause|abort, seed 42
log "message {var}"         # to run.log and as an event (shows in Studio timeline)
checkpoint "name"           # named point; `stagecraft run --from "name"` resumes there (state permitting)
fail "message"              # abort with message (e.g. inside a define for guard rails)
```

## 8. Render directives (logged by the runner, executed by the renderer)

All take effect at their timeline position. Durations given are *animation* durations; most are `async` by
default where noted.

### 8.1 Cursor

```
cursor <style> [size <x>(1.0)] [color <c>] [tilt on|off] [trail on|off] [ripple on|off] [hide-when-idle <d>|off]
cursor hide [<d> fade]      cursor show [<d> fade]
```

Styles (registry, spec 03 §4): `arrow-modern` (default), `arrow-classic`, `arrow-mac`, `hand`, `grab`, `grabbing`,
`ibeam`, `crosshair`, `dot`, `ring`, `spotlight`, `custom "file.svg" hotspot (x,y)`.
`tilt on` (default) = the **direction-aware rotation** the owner asked for: the cursor rotates toward its direction of
travel while moving and eases back upright when it stops (spec 03 §4.3). During `drag`, `grab`/`grabbing` are used
automatically if `auto-cursor on` (default).

### 8.2 Camera

```
zoom to <rect-or-target> [<scale>x | fit] [<d>(0.8s)] [ease …] [hold]   # "dramatic zoom"
zoom out [<d>(0.6s)]
zoom by <scale>x around <target> [<d>]
follow cursor [<scale>x] [deadzone <pct>(20%)] [lag <d>(250ms)]          # camera tracks the cursor while zoomed
follow off
pan to <target> [<d>]
shake [<amount>(6px)] [<d>(300ms)]                                     # emphasis effect
```

`zoom to` with a target element uses its rectangle padded by 10% and the given scale cap; `fit` fills the canvas.
A zoom directive inside `together` with a drag produces the "zoom while dragging" look from the owner's example.

### 8.3 Captions and keycast

```
caption "text" [<d>(2.5s)] [at top|bottom|<target>] [style lower-third|bubble|tag|subtitle] [async]
callout "text" pointing <target> [<d>] [side auto|left|right|top|bottom]
keycast on|off [style pill|bar|minimal] [position bottom|top|cursor] [show-mouse on|off]
title-card "text" [subtitle "…"] [<d>]      # quick in-video title (lighter than a slide)
```

`keycast` renders keys from `keys`/`type` and, with `show-mouse on`, mouse buttons ("Left click", "Drag").

### 8.4 Emphasis and privacy effects

```
highlight <target> [<d>] [style ring|glow|box|underline] [color <c>]
spotlight <target> [<d>] [dim 60%]                 # darken everything else
blur <rect-or-target> [<d>|until <time>|scene] [radius 12]
redact <rect-or-target> [style blur|pixelate|bar] [scene|take|<d>] [sensitive]   # tracked: follows the element
magnify <target> [<scale>x] [radius 120]           # loupe
annotate arrow from <target> to <target> [<d>] [style hand-drawn|clean]
annotate box|circle <target> [<d>]
confetti [at <target>] [<d>]                       # fun, for "done!" moments
```

### 8.5 Scene transitions and global effects

```
transition <name> [<d>(0.5s)]    # applies between the previous scene and this one; usually as a scene option
effect <name> [params…] [<d>|scene|take]
```

Transitions (spec 03 §8): `cut`, `fade`, `dip-to-black`, `dip-to-color <c>`, `slide-left|right|up|down`,
`push-*`, `zoom-in`, `zoom-out`, `zoom-blur`, `whip-pan`, `iris`, `wipe-*`, `morph` (camera continues across).
Effects: `vignette`, `film-grain`, `motion-blur on|off`, `color-grade <preset>`, `background <preset>`,
`frame rounded <radius> shadow <preset> padding <px>` (Screen-Studio-style framing; usually set by preset).

### 8.6 Slides (phase 3; parsed from phase 1)

```
slide <layout> [<d>(3s)] [over] [transition <name>] { …slide body… }
slide <layout> "Title" [<d>]                      # shorthand
deck "file.deck.stage"                             # import slides defined elsewhere
```

Full slide language in spec 04.

### 8.7 Timeline marks

```
chapter "Name"          # explicit chapter (scenes create them automatically)
beat "name"             # named instant for syncing (Studio timeline label)
cut [<d>]               # tell the renderer to remove the next d of footage (e.g. a slow app start)
speed-ramp <factor>x [<d>]  # render-time speed up/down (e.g. fast-forward a build at 4x)
```

## 9. Option and value conventions

- Options follow the statement as `name value` pairs in any order: `drag to x 0.9s ease back-out path arc hold 200ms`.
- Boolean options accept `on|off|true|false|yes|no`.
- Unknown options are validation errors with suggestions.
- Every statement accepts `as "label"` to name it for logs/timeline, and `note "…"` for author comments that
  survive into the event log.

## 10. Diagnostics

Each diagnostic: severity (error/warning/info), code (`STG####`), message, primary range (line:col–line:col),
optional related ranges, optional fix suggestions (text edits). Codes are stable (documented in
`docs/language-reference.md`). Examples:

| Code | Severity | Message |
|---|---|---|
| STG0001 | error | Unexpected token `}`; expected a statement |
| STG0101 | error | Duration needs a unit: `0.9` → `0.9s` (fix offered) |
| STG0201 | error | Unknown cursor style `arrow-modrn`; did you mean `arrow-modern`? |
| STG0301 | warning | `at 4s` starts before the previous statement is estimated to end (~4.6 s) |
| STG0401 | error | Marker `@dropZone` is not defined |
| STG0501 | warning | Capture is `monitor 2`: the privacy preflight will ask for confirmation |
| STG0601 | error | `ctrl+alt+delete` cannot be injected |

The parser recovers at statement and block boundaries, so a file with several errors reports all of them.

## 11. Formatting and tooling

- `stagecraft fmt` canonical formatting (2-space indent, one statement per line, options in canonical order).
- The AST keeps trivia (comments, blank lines) to round-trip formatting losslessly.
- A TextMate grammar (`stage.tmLanguage.json`) is part of the deliverables (phase 1, for VS Code + Studio).
- A JSON schema of the AST is not exposed publicly; the event log is the stable public format.

## 12. Grammar (EBNF, normative)

```ebnf
file          = { blank | header | definition | marker | scene | statement } ;
header        = title | output | canvas | speed | theme | cursor-stmt | use-preset | target | capture | import | let ;
title         = "title" string NL ;
output        = "output" string NL ;
canvas        = "canvas" size [ "fps" number ] NL ;
speed         = "speed" number NL ;
theme         = "theme" string NL ;
use-preset    = "use" "preset" string NL ;
import        = "import" string NL ;
let           = "let" ident "=" value NL ;
target        = "target" string block ;                 (* body: launch|attach|env|window|place|ready|close|role|part *)
capture       = "capture" ( "window" string | "monitor" monitor-ref | "region" "monitor" monitor-ref point size ) NL ;
definition    = "define" ident "(" [ ident { "," ident } ] ")" block ;
marker        = "marker" "@" ident "=" point-expr NL ;
scene         = "scene" string { option } block ;
block         = "{" NL { blank | statement | definition | marker } "}" NL ;
statement     = [ "at" time ] ( group | simple ) [ "async" ] NL ;
group         = ( "together" | "sequence" | "repeat" number ) block ;
simple        = verb { argument } { option } ;
argument      = target-expr | string | duration | scale | value ;
option        = ident value ;
target-expr   = selector { anchor } [ offset ] | point | "@" ident | "cursor" | "focused" | "window" ;
selector      = ( kind ":" ( string | "~" string ) | "ui" "[" attr { "," attr } "]" ) [ "#" number ]
                { ( ">" | ">>" ) selector } ;
anchor        = "." ident [ "(" args ")" ] ;
offset        = ( "+" | "-" ) point ;
point         = "(" coord "," coord ")" | "screen" "(" number "," number ")" ;
coord         = number [ "%" | "dp" | "px" ] ;
duration      = number ( "ms" | "s" | "m" | "f" ) ;
scale         = number "x" ;
time          = [ "take" ] duration ;
```

(`verb` is any statement keyword from §§7–8; per-verb argument/option schemas live in the statement registry in code,
generated into `docs/language-reference.md`.)

## 13. Implementation notes for `Stagecraft.Lang`

- Hand-written lexer + recursive-descent parser (no generator) for best error recovery and messages.
- AST nodes are immutable records with `SourceSpan`; a separate `StatementRegistry` describes each verb: argument
  shapes, options (name, type, default), live/render/both, default duration function. The validator and the
  formatter are driven by the registry; adding a verb = adding a registry entry + an executor/renderer.
- Expansion pass: imports → lets → defines/use → markers, producing a **flat, timed plan**: a tree of scheduled nodes
  with estimated `[start,end)` (estimates use default durations; `wait until` uses its timeout as the upper bound
  and 0 as the lower bound).
- Public API sketch:

```csharp
ParseResult  StageParser.Parse(string text, string path);
CheckResult  StageChecker.Check(ParseResult parsed, IFileSystem fs);   // imports, registry validation, diagnostics
Plan         Planner.Build(CheckResult checkedScript);                  // timed plan consumed by Runner & Studio
string       StageFormatter.Format(ParseResult parsed);
```
