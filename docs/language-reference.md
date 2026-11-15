# `.stage` language reference

<!-- Generated from the statement registry by Stagecraft.Lang.Docs.LanguageReferenceWriter. Do not edit by hand. -->
<!-- Regenerate: $env:STAGECRAFT_UPDATE_DOCS=1; dotnet test --filter DocsTests -->

The design and rationale live in [spec 01](specs/2026-10-16-01-stage-language-design.md); this page lists what the
implementation accepts. `stagecraft check <script>` validates a script against it.

## Lexical notes

- Comments: `# …` (a `#` followed by a space or punctuation), `// …`, `/* … */`. A `#` directly followed by a letter or
  digit is a colour (`#7c5cff`) or a selector index (`ui:"api" #2`).
- Statements end at the end of the line or at `;`. A line ending in `\` continues; so does an indented line that
  starts with an option of the statement above. Line breaks inside `( )` and `[ ]` are ignored.
- Strings: `"…"` with `\" \\ \n \t \u{hex}` escapes and `{name}` interpolation (`{{` `}}` for braces); `r"…"` raw
  (no escapes, no interpolation); `"""…"""` multi-line, dedented, interpolated, no escapes.
- `{name}` outside a string (no spaces inside the braces) is a variable; `{ … }` with spaces is a block.
- Durations need a unit: `600ms`, `0.6s`, `1.5m`, `12f` (frames at the canvas fps). Scales `1.4x`, percentages `50%`,
  angles `15deg`, lengths `12dp`/`120px`, sizes `1600x960`, points `(120, 225)`.
- Key chords are written without spaces: `ctrl+shift+p`. Spell `[`, `]`, `(` and `)` keys by name (`lbracket`).
- Runtime interpolation names: `{run-id}`, `{script-dir}`, `{take}`.

## File header

Top level of the script only.

| Statement | Arguments | Options | Summary |
|---|---|---|---|
| `title` | `"text"` |  | Title of the video |
| `output` | `"path"` |  | Output file of the render (default: the script name with .mp4, next to it) |
| `canvas` | `<W>x<H>` | `fps <integer>` | Final video size and frame rate (default: target size, 60 fps) |
| `speed` | `<number>` |  | Multiplier for all authored durations (2.0 = twice as fast) |
| `theme` | `"name"` |  | Render and slide theme |
| `use preset` | `"name"` |  | Bundle of render defaults |
| `import` | `"path"` |  | Bring in another file's defines, lets and markers |
| `target` | `"name"` `{ … }` |  | An application to drive: how to launch or attach, find, place and wait for it |
| `capture window` | `"target"` |  | Record only this target's window (default: the first target) |
| `capture monitor` | `<n>\|primary\|"device"` |  | Record a whole monitor (privacy preflight applies) |
| `capture region` | `(x, y)` `<W>x<H>` | `monitor <n>\|primary\|"device"` (required) | Record a region of a monitor (privacy preflight applies) |

## Structure and control

Scenes, groups, variables, defines, markers and runtime options.

| Statement | Arguments | Options | Summary |
|---|---|---|---|
| `scene` | `"name"` `{ … }` | `transition <transition> [<duration>]`, `background <colour>`, `chapter on\|off`, `hidden` | A named part of the video; `hidden` runs live but is cut from the render |
| `together` | `{ … }` |  | Run children at the same time; ends with the longest |
| `sequence` | `{ … }` |  | Run children one after another (inside together) |
| `repeat` | `<integer>` `{ … }` |  | Run the block n times |
| `use` | `name(args…)` |  | Expand a define inline |
| `let` | `name = value` |  | Bind a value (string, number, duration, selector, point, colour) |
| `define` | `name(param, …)` `{ … }` |  | A reusable block, expanded by `use` |
| `marker` | `@name = <target> [at <fraction>]` |  | A named point |
| `set` | `<option> <value>` |  | Runtime option: `target-timeout`, `keycast`, `sample-rate`, `on-interference`, `seed`, `auto-cursor`, `theme.<token>` |
| `log` | `"message"` |  | Write to run.log and the event log |
| `checkpoint` | `"name"` |  | Named point; `run --from` resumes there |
| `fail` | `"message"` |  | Abort the run with a message |

## Target block

Inside `target "name" { … }`.

| Statement | Arguments | Options | Summary |
|---|---|---|---|
| `launch` | `"path"` | `args "args"`, `cwd "cwd"` | Start the application (isolated data via `env`) |
| `attach` |  |  | Use an already running instance (the window must match exactly one) |
| `env` | `NAME = "value"` |  | Environment variable for the launched process |
| `window` |  | `title ~ "regex" \| = "text"`, `process "process"`, `class "class"` | How to find the window: title (= exact, ~ regex), process, class |
| `place` |  | `on <n>\|primary\|"device"`, `at (x, y)`, `size <W>x<H>` | Move/resize the window before recording |
| `ready when` | `<condition>` | `timeout <duration>` | Wait for a condition after launch (default timeout 20 s) |
| `close` | `on\|off` `[finish]` |  | Close what was launched when the run ends (default: on) |
| `role` | `<name> = <selector with {name}>` |  | Teach the resolver what a role shorthand means for this app |
| `part` | `<part> of <role> = <selector>` |  | Make `role:"x".part` resolve to a child element |

## Live actions

Executed by the runner: they drive the real application.

| Statement | Arguments | Options | Summary |
|---|---|---|---|
| `move` | `[<duration>]` | `to <target>` (required), `ease <easing>`, `path <path>` | Glide the pointer to a target (auto duration 0.35–0.9 s by distance) |
| `click` | `[<target>]` `[<duration>]` | `button <mouse button>`, `hold <duration>` | Click (moving to the target first when given) |
| `double-click` | `[<target>]` `[<duration>]` | `hold <duration>` | Double-click (moving to the target first when given) |
| `right-click` | `[<target>]` `[<duration>]` | `hold <duration>` | Right-click (moving to the target first when given) |
| `middle-click` | `[<target>]` `[<duration>]` | `hold <duration>` | Middle-click (moving to the target first when given) |
| `press` | `[<target>]` | `button <mouse button>` | Press a mouse button and keep it down |
| `release` |  | `button <mouse button>` | Release a pressed mouse button |
| `drag` | `[<duration>]` | `from <target>`, `to <target>` (required), `ease <easing>`, `path <path>`, `hold <duration>`, `pause-before <duration>`, `pause-after <duration>` | Press, pause, move along a path, pause (drop hints show), release |
| `hover` | `<target>` `[<duration>]` |  | Move to a target and dwell (default 600 ms) |
| `scroll` | `[<target>]` `up\|down\|left\|right` `<n>\|<n>px` `[<duration>]` |  | Scroll by notches (3) or pixels (120px) |
| `keys` | `<chord> …` | `gap <duration>`, `show`, `hide` | Press key chords in order (ctrl+shift+p escape) |
| `type` | `"text"` `[<duration>/char]` | `secret`, `jitter <duration>`, `show`, `hide` | Type text (default 40ms/char); `secret` is never shown or logged |
| `hold-key` | `<chord>` | `for <duration>` (required) | Hold modifiers while other things happen (inside together) |
| `focus` | `"target"` |  | Bring a window to the front |
| `maximize` | `"target"` |  | Maximize a window |
| `restore` | `"target"` |  | Restore a window |
| `minimize` | `"target"` |  | Minimize a window |
| `place` | `"target"` | `on <n>\|primary\|"device"`, `at (x, y)`, `size <W>x<H>` | Move/resize a window |
| `launch` | `"path"` | `args "args"`, `cwd "cwd"`, `env NAME = "value"` (repeatable), `as "as"` | Start another application mid-script (`as` names it) |
| `close` | `"target"` | `force` | Close a window this run launched |
| `run` | `"command"` | `shell pwsh\|powershell\|cmd`, `wait`, `no-wait`, `timeout <duration>` | Run a setup/teardown command; output goes to run.log |
| `wait` | `<duration>` |  | Idle time |
| `wait until` | `<condition>` | `timeout <duration>`, `poll <duration>` | Wait for a UI condition (default timeout 10 s, poll 50 ms) |

## Render directives

Validated and logged by the runner, drawn by the renderer.

| Statement | Arguments | Options | Summary |
|---|---|---|---|
| `cursor` | `<cursor style>` `["file"]` | `size <number>`, `color <colour>`, `tilt on\|off\|full`, `trail on\|off`, `ripple on\|off`, `hide-when-idle <duration>\|off`, `hotspot (x, y)`, `stretch on\|off`, `smooth <number>`, `scale-with-zoom on\|off` | Cursor style (tilt on = rotates toward its direction of travel) |
| `cursor hide` | `[<duration>]` | `fade` | Hide the cursor (optionally fading) |
| `cursor show` | `[<duration>]` | `fade` | Show the cursor again |
| `zoom to` | `<rect>` `[<scale>x\|fit]` `[<duration>]` | `ease <easing>`, `hold` | Dramatic zoom onto a target or rect (`zoom <rect>` means `zoom to`) |
| `zoom out` | `[<duration>]` | `ease <easing>` | Zoom back to the whole frame |
| `zoom by` | `<scale>x` `[<duration>]` | `around <target>` (required), `ease <easing>` | Zoom by a factor around a point |
| `zoom punch` | `<rect>` `[<scale>x]` `[<duration>]` | `hold <duration>`, `ease <easing>` | Snap zoom onto a target with a small overshoot, hold (default 1 s), then zoom back out |
| `zoom drift` | `[<scale>x]` `[<duration>]` | `around <target>`, `ease <easing>` | Slow Ken Burns push (default 1.12x over 6 s) that runs while the script continues |
| `zoom pulse` | `[<scale>x]` `[<duration>]` | `at <target>` | Quick zoom bump that returns by itself (default 1.08x, 0.45 s, at the cursor) |
| `follow cursor` | `[<scale>x]` | `deadzone <percent>%`, `lag <duration>` | Camera tracks the cursor while zoomed |
| `follow off` |  |  | Stop following the cursor |
| `pan` | `[<duration>]` | `to <target>` (required), `ease <easing>` | Move the camera to a target |
| `shake` | `[<n>\|<n>px]` `[<duration>]` |  | Camera shake for emphasis |
| `caption` | `"text"` `[<duration>]` | `at <target>\|top\|bottom`, `style <caption style>`, `animate typewriter\|words\|fade` | On-screen caption (default 2.5 s, lower-third) |
| `callout` | `"text"` `[<duration>]` | `pointing <target>` (required), `side <callout side>` | Label with an arrow pointing at a target |
| `keycast` | `on\|off` | `style <keycast style>`, `position <keycast position>`, `show-mouse on\|off`, `key-labels symbols\|words` | Show pressed keys (and mouse buttons with show-mouse on) |
| `title-card` | `"text"` `[<duration>]` | `subtitle "subtitle"` | Quick in-video title (lighter than a slide) |
| `highlight` | `<rect>` `[<duration>]` | `style <highlight style>`, `color <colour>` | Animated ring, glow, box or underline around a target |
| `spotlight` | `<rect>` `[<duration>]` | `dim <percent>%` | Darken everything except the target |
| `blur` | `<rect>` `[<duration>\|scene\|take]` | `until [take] <duration>`, `radius <number>` | Blur a tracked region for a duration, until a time, or the scene |
| `redact` | `<rect>` `[<duration>\|scene\|take]` | `style <redact style>`, `sensitive` | Privacy: blur, pixelate or bar a tracked region in the render |
| `magnify` | `<target>` `[<scale>x]` `[<duration>]` | `radius <number>` | Loupe magnifying around a target |
| `annotate arrow` | `[<duration>]` | `from <target>` (required), `to <target>` (required), `style <annotation style>` | Draw an arrow between two targets |
| `annotate box` | `<rect>` `[<duration>]` | `style <annotation style>` | Draw a box around a target |
| `annotate circle` | `<rect>` `[<duration>]` | `style <annotation style>` | Draw a circle around a target |
| `confetti` | `[<duration>]` | `at <target>` | Particle burst for "done!" moments |
| `transition` | `<transition> [<duration>]` |  | Transition into the current scene (usually a scene option) |
| `effect` | `<effect>` `…` |  | Global effect with parameters (vignette, frame rounded 14 …) |
| `chapter` | `"name"` |  | Explicit chapter mark |
| `beat` | `"name"` |  | Named instant (timeline label, poster frame) |
| `cut` | `[<duration>]` |  | Remove the next stretch of footage from the render |
| `speed-ramp` | `<scale>x` `[<duration>]` |  | Render-time speed change (fast-forward a build) |
| `deck` | `"path"` |  | Import slides defined in another file |
| `slide` | `<slide layout>` `["title"]` `[<duration>]` `[{ … }]` | `over`, `transition <transition> [<duration>]`, `position top\|bottom\|left\|right\|center`, `height <percent>%`, `width <percent>%` | Hero slide (live recording pauses; `over` overlays it on live footage instead) |

## Slide elements

Inside `slide … { … }`. Phase 1 checks element names; arguments are kept for the slide engine.

| Statement | Arguments | Options | Summary |
|---|---|---|---|
| `kicker` | `"text"` `…` |  | Slide element `kicker` |
| `title` | `"text"` `…` |  | Slide element `title` |
| `subtitle` | `"text"` `…` |  | Slide element `subtitle` |
| `body` | `"text"` `…` |  | Slide element `body` |
| `quote` | `"text"` `…` |  | Slide element `quote` |
| `author` | `"text"` `…` |  | Slide element `author` |
| `code` | `"text"` `…` |  | Slide element `code` |
| `image` | `"text"` `…` |  | Slide element `image` |
| `video` | `"text"` `…` |  | Slide element `video` |
| `logo` | `"text"` `…` |  | Slide element `logo` |
| `qr` | `"text"` `…` |  | Slide element `qr` |
| `id` | `"text"` `…` |  | Slide element `id` |
| `label` | `"text"` `…` |  | Slide element `label` |
| `stat` | `"text"` `…` |  | Slide element `stat` |
| `bullets` | `[ "…", … ]` `…` |  | Bullet list |
| `icon` | `lucide:"name"` `…` |  | Icon from a bundled set (lucide:"git-merge") |
| `media` | `…` |  | Slide element `media` |
| `chip` | `…` |  | Slide element `chip` |
| `shape` | `…` |  | Slide element `shape` |
| `text` | `…` |  | Slide element `text` |
| `background` | `…` |  | Slide element `background` |
| `divider` | `…` |  | Slide element `divider` |
| `animate` | `` `…` |  | Animate an element: entrance, emphasis, stagger |
| `group` | `[{ … }]` `…` |  | Group elements |
| `left` | `{ … }` `…` |  | The left half of a split slide |
| `right` | `{ … }` `…` |  | The right half of a split slide |

## Options every statement accepts

- `as "as"`, `note "note"` — a label for logs and the timeline, and an author note.
- Live actions and render directives also accept `timeout <duration>`, `in "in"` (target timeout; which target to address).
- Any statement may end with `async` (do not block the sequence) and start with `at <duration>` or `at take <duration>`.

## Names

| Set | Names |
|---|---|
| selector kind | `button` `check` `combo` `field` `header` `item` `link` `menu` `pane` `radio` `slider` `tab` `text` `ui` `window` |
| easing | `back-out` `ease-in` `ease-in-out` `ease-out` `expo-out` `linear` `smoothstep` |
| path | `arc` `human` `straight` |
| mouse button | `left` `middle` `right` |
| theme colour | `accent` `danger` `ink` `muted` `paper` `success` |
| cursor style | `arrow-classic` `arrow-dark` `arrow-mac` `arrow-modern` `arrow-neon` `arrow-sharp` `crosshair` `custom` `dot` `grab` `grabbing` `halo` `hand` `ibeam` `magnifier` `move` `pen` `ring` `spotlight` `target` |
| transition | `cut` `dip-to-black` `dip-to-color` `fade` `iris` `morph` `push-down` `push-left` `push-right` `push-up` `slide-down` `slide-left` `slide-right` `slide-up` `whip-pan` `wipe-down` `wipe-left` `wipe-right` `wipe-up` `zoom-blur` `zoom-in` `zoom-out` |
| effect | `auto-zoom` `background` `click-pulse` `color-grade` `film-grain` `frame` `letterbox` `motion-blur` `progress-bar` `vignette` `watermark` |
| caption style | `bubble` `lower-third` `subtitle` `tag` |
| callout side | `auto` `bottom` `left` `right` `top` |
| keycast style | `bar` `minimal` `pill` |
| keycast position | `bottom` `cursor` `top` |
| highlight style | `box` `glow` `ring` `underline` |
| redact style | `bar` `blur` `pixelate` |
| annotation style | `clean` `hand-drawn` |
| slide layout | `blank` `cards` `code` `end` `feature` `grid` `hero` `quote` `split` `stats` `steps` `timeline` `title` |
| control type | `AppBar` `Button` `Calendar` `CheckBox` `ComboBox` `Custom` `DataGrid` `DataItem` `Document` `Edit` `Group` `Header` `HeaderItem` `Hyperlink` `Image` `List` `ListItem` `Menu` `MenuBar` `MenuItem` `Pane` `ProgressBar` `RadioButton` `ScrollBar` `SemanticZoom` `Separator` `Slider` `Spinner` `SplitButton` `StatusBar` `Tab` `TabItem` `Table` `Text` `Thumb` `TitleBar` `ToolBar` `ToolTip` `Tree` `TreeItem` `Window` |
| anchor | `at` `bottom` `bottom-left` `bottom-right` `center` `header` `left` `middle` `right` `title` `top` `top-left` `top-right` |
| icon set | `lucide` `phosphor` `svg` |

Role shorthands map to UI Automation control types: `button` → Button, `tab` → TabItem, `item` → ListItem/TreeItem/MenuItem/DataItem, `menu` → MenuItem, `field` → Edit, `check` → CheckBox, `radio` → RadioButton, `combo` → ComboBox, `link` → Hyperlink, `text` → Text, `pane` → Pane/Group/Custom, `header` → Header/HeaderItem, `slider` → Slider, `window` → Window.
Attribute selectors take `name`, `id`, `type`, `class`, `help`.

## Key names

`alt` `backquote` `backslash` `backspace` `capslock` `comma` `ctrl` `delete` `down` `end` `enter` `equals` `escape` `f1` `f10` `f11` `f12` `f13` `f14` `f15` `f16` `f17` `f18` `f19` `f2` `f20` `f21` `f22` `f23` `f24` `f3` `f4` `f5` `f6` `f7` `f8` `f9` `home` `insert` `lbracket` `left` `medianext` `mediaplay` `mediaprev` `mediastop` `menu` `minus` `pagedown` `pageup` `pause` `period` `plus` `printscreen` `quote` `rbracket` `right` `semicolon` `shift` `slash` `space` `tab` `up` `volumedown` `volumemute` `volumeup` `win`, plus `a`–`z` and `0`–`9`. Aliases: `esc`, `del`, `control`, `windows`, `return`, and the characters `, . / - = ; ' [ ] \` and `` ` ``. `ctrl+alt+delete` can never be injected.

## Diagnostics

| Code | Severity | Meaning |
|---|---|---|
| STG0001 | error | Unexpected token; expected something else |
| STG0002 | error | Unterminated string |
| STG0003 | error | Unterminated block comment |
| STG0004 | error | Unexpected character |
| STG0005 | error | Missing closing `}`, `)` or `]` |
| STG0006 | error | Invalid escape sequence |
| STG0101 | error | Duration needs a unit |
| STG0102 | error | Unknown unit suffix |
| STG0103 | error | Value has the wrong type |
| STG0104 | error | Value out of range |
| STG0201 | error | Unknown name (cursor, easing, transition, layout, role, …) |
| STG0202 | error | Unknown statement |
| STG0203 | error | Unknown option |
| STG0204 | error | Missing required argument |
| STG0205 | error | Option given twice |
| STG0206 | error | Unexpected argument |
| STG0207 | error | Statement not allowed here |
| STG0208 | error | Block required or not allowed |
| STG0301 | warning | Pinned statement starts before the previous one ends |
| STG0302 | error | Two pointer actions run at the same time |
| STG0401 | error | Marker is not defined |
| STG0402 | error | Unknown variable |
| STG0403 | error | Unknown define |
| STG0404 | error | Wrong number of arguments |
| STG0405 | error | Recursive define |
| STG0406 | error | Import not found or cyclic |
| STG0407 | warning | Marker defined in both script and sidecar |
| STG0408 | error | Duplicate definition |
| STG0409 | error | Unknown target |
| STG0501 | warning | Monitor/region capture needs privacy confirmation |
| STG0502 | warning | Absolute screen coordinates are fragile |
| STG0503 | warning | Live actions but no target declared |
| STG0601 | error | Key chord cannot be injected |
| STG0602 | error | Unknown key name |
| STG0701 | error | Invalid regular expression |
| STG0702 | warning | Window resized during a take (runtime) |
