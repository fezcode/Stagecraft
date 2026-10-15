# Phase 2 — renderer: cursor, camera, captions, keycast, effects

Status: **draft for review** (2026-10-16) · Parent: [00 overview](2026-10-16-00-overview-design.md) ·
Input: the take format of [02 §6](2026-10-16-02-phase1-runner-recording-design.md) ·
Language: [01 §8](2026-10-16-01-stage-language-design.md)

**Goal.** `stagecraft render <take>` turns a raw take into a produced video: a beautiful vector cursor that
**rotates toward its direction of travel**, smooth dramatic zooms, keycast and captions, emphasis and privacy
effects, scene transitions, Screen-Studio-style framing — and the same take can be re-rendered with a different
look without re-recording.

**Exit demo.** The phase 1 clockt take rendered with preset `screen-studio`: framed on a gradient background with
rounded corners and a soft shadow, rotating cursor with click ripples and auto grab-cursor during drags, a zoom into
the pane header during the pane drag, keycast pills, a caption "drop on the middle to merge", the sidebar blurred
by a `redact` for one scene — exported as MP4 (H.264), WebM (VP9/AV1) and an optimised GIF; then re-rendered with
preset `minimal` to show the look changes without re-recording.

---

## 1. Principles

1. **Pure function of time.** `Frame Render(TakeData take, RenderSettings s, double t)` — no hidden state between
   frames except caches. This makes scrubbing in the Studio (phase 4) and parallel rendering trivial and makes
   golden tests possible. Stateful-looking effects (springs, smoothing) are computed by **pre-simulation passes**
   over the event log into sampled curves, then sampled at t.
2. **Physical, not keyframed.** Camera and cursor motion come from critically-damped springs and smoothing over
   real events, so motion feels alive without the author keyframing anything.
3. **Everything is a layer.** A frame is a stack of layers composed with SkiaSharp; effects are layers or layer
   modifiers registered by name.
4. **Presets bundle taste.** Scripts can say very little (`use preset "screen-studio"`) and still look produced.

## 2. Pipeline

```
           ┌────────────── pre-pass (once per render) ───────────────┐
take ──▶   │ EventIndex · CursorTrack (smoothed, with tilt/speed)    │
           │ CameraTrack (zoom/follow springs) · KeycastTrack        │
           │ Edit decision list (cuts, slides, speed ramps, chapters) │
           └───────────────────────────┬─────────────────────────────┘
                                       │ output time u → source time t (EDL)
raw.mkv ──▶ Decoder (ffmpeg → BGRA, seekable, frame cache) ──▶ Compositor(u) ──▶ Encoder (ffmpeg) ──▶ mp4/webm/gif/png-seq
                                                                  ▲
                                         Slides (phase 3) ────────┘
```

- **Edit decision list (EDL)**: maps output time to source time and segment kind: live footage (with speed ramps
  and cuts applied), slide insertions (`slide` without `over` freezes source time and shows the slide), transitions
  (overlapping two segments). Built from `directive` events (`cut`, `speed-ramp`, `slide`, `transition`) and scene
  marks.
- **Decoder**: FFmpeg child process producing BGRA at source size, sequential read with a small ring buffer; seeking
  re-spawns at the nearest keyframe (`-ss` before `-i`). Raw takes are encoded with short GOPs (phase 1 sets `-g 30`)
  so seeking is fast for the Studio.
- **Compositor**: SkiaSharp `SKSurface` at canvas size (GPU-backed via GRContext when available; CPU fallback).
- **Encoder**: FFmpeg stdin rawvideo → target codecs. Parallelism: frames rendered on N workers in order-preserving
  chunks (pure function of time makes this safe), encoder fed in order.

## 3. Frame composition (layer stack, bottom to top)

1. **Background** — preset or `effect background <preset>`: solid, linear/radial/mesh gradient (animated optional),
   image, blurred-wallpaper, or "studio" (soft gradient + subtle noise).
2. **Framed footage** — the captured window, transformed by the **camera**, inside a frame: padding (px or % of
   canvas), corner radius, drop shadow (soft, multi-layer), optional 1 px inner border; or full-bleed (no frame).
3. **Footage-space overlays** (move with the camera, drawn in capture coordinates then transformed):
   highlight rings, spotlight dim mask, annotations, redact/blur (applied to the footage pixels inside the
   tracked rect *before* framing so nothing leaks into shadows), magnifier loupe source.
4. **Cursor** (footage space, but scaled with `cursor size` rather than with zoom unless `cursor scale-with-zoom on`).
5. **Click effects** — ripples, press squash.
6. **Screen-space overlays** (do not move with the camera): keycast, captions/lower-thirds, callouts (anchored to
   footage points but laid out in screen space), title cards, chapter titles, watermark/logo, progress bar.
7. **Transitions** — composite of two rendered segments.
8. **Global effects** — vignette, color grade (LUT), film grain, motion blur (temporal supersampling), letterbox.

## 4. Cursor

### 4.1 Library and drawing

- Cursors are **SVG** assets (`assets/cursors/*.svg`) rendered with **Svg.Skia** at the needed scale (crisp at any
  zoom), each with metadata: hotspot, natural size (logical px at scale 1), pivot for rotation (default: hotspot),
  shadow, optional variants (`pressed`), allowed rotation (`ibeam`/`crosshair` do not rotate).
- Built-in set: `arrow-modern` (default: slightly rounded, white with dark outline, soft shadow), `arrow-classic`
  (Windows), `arrow-mac`, `hand`, `grab`, `grabbing`, `ibeam`, `crosshair`, `dot` (presentation dot with halo),
  `ring`, `spotlight` (large soft circle), plus `custom "file.svg" hotspot (x,y)`.
- **Auto cursor** (`auto-cursor on`, default): `grabbing` while a drag holds the button, `ibeam` while `type` runs
  into a text field (if the resolved element is an Edit), `hand` when hovering a resolved Hyperlink/Button
  (optional, off by default in `minimal`).

### 4.2 Position

- `CursorTrack` is built from `pointer.*` events (≈240 Hz samples). Position at t = Catmull-Rom interpolation of
  samples (no smoothing needed — phase 1 paths are already smooth), clamped to the capture rect.
- Optional `cursor smooth <amount>` applies an extra one-euro filter for takes recorded from human input in the future.

### 4.3 Direction-aware tilt (the owner's request)

Model: the arrow leans into its motion like a pointer being pulled, and settles upright at rest.

- Velocity `v(t)` from the track (central differences over ±8 ms). Speed `s = |v|` in px/s.
- Target angle `θ* = clamp(-θmax, θmax, k · signedAngle(restDirection, v̂) · w(s))` where:
  - `restDirection` = the direction the cursor art points at rest (up-left for arrows ≈ (-1,-1) normalised, i.e. the
    arrow tip leads);
  - `signedAngle` is the rotation that would align the tip with the travel direction;
  - `w(s) = smoothstep(s0, s1, s)` fades the effect in between `s0 = 40 px/s` and `s1 = 900 px/s`, so slow
    adjustments barely tilt and fast moves tilt fully;
  - `θmax` default 28°, `k` default 0.6 (partial alignment looks natural; full alignment looks like a paper plane —
    available as `tilt full`).
- Actual angle `θ(t)` = critically damped spring toward `θ*` (ω ≈ 18 rad/s), pre-simulated over the whole take at
  1 kHz and sampled — so it eases back upright when the cursor stops ("settle").
- **Squash & stretch** (optional, `cursor stretch on`): scale along v by `1 + 0.08·w(s)`, perpendicular by the
  inverse, and a press squash (0.88 for 90 ms) on `pointer.down`.
- **Motion trail** (optional): 6–10 previous positions as fading ghosts or a tapered ribbon.
- Rotation pivot = hotspot, so the click point never moves — the tip stays exactly on target while the body swings.

### 4.4 Clicks

- Ripple: expanding ring from the hotspot (accent color, 380 ms, ease-out), double ring on double-click, filled
  pulse on right-click with a small "R" badge when keycast `show-mouse` is on.
- Optional click sound is out of scope (no audio in v1).

### 4.5 Visibility

- `hide-when-idle 2s` fades out the cursor after 2 s without motion and back in on motion.
- `cursor hide/show` directives fade over their duration.
- During slides (full insertions) the cursor is hidden.

## 5. Camera ("dramatic zooms")

- State: center `c` (footage px) and scale `z` (1 = fit footage in frame).
- **Directives** become targets on a timeline: `zoom to <rect> <scale>x <d>` sets target (center of rect, scale =
  min(cap, fit-to-rect)), `zoom out` returns to (footage center, 1), `zoom by`, `pan to`, `follow cursor` (target
  center tracks the cursor with a dead zone: only moves when the cursor leaves the central `deadzone` % of the
  visible area; lag via spring).
- **Motion**: scale animates in **log space** (zoom feels linear to the eye); center animates with a critically
  damped spring whose stiffness is chosen so the move completes in the authored duration (`d` → ω = 4.6/d for 99%),
  or with the authored easing curve when `ease` is given explicitly.
- **Dramatic** preset adds: slight anticipation (scale dips 2% before zooming in), overshoot (`back-out`, 3%), and
  optional **zoom motion blur** (radial blur strength ∝ d(log z)/dt).
- **Constraints**: the visible area never leaves the footage (clamped, with a soft spring at the edges); minimum
  scale 1 (no zooming out beyond the frame unless `allow-zoom-out-beyond on` for picture-in-picture style).
- **Auto-zoom** (`effect auto-zoom on`, off by default; on in `screen-studio` preset): generates zoom targets
  automatically around clusters of clicks/typing (like Screen Studio): a click cluster within 1.5 s and 300 px →
  zoom 1.6× centred on the cluster, out after 1.2 s idle. Explicit `zoom` directives always override.
- **Shake**: decaying noise offset for emphasis.

## 6. Keycast and mouse cast

- Source: `key.down/up`, `text.typed`, `pointer.down/up` events.
- Styles: `pill` (default: rounded pill per key, ⌃⇧ glyphs or words per `key-labels symbols|words`), `bar`
  (single bar with "Ctrl + Shift + P"), `minimal` (small text bottom-right).
- Grouping: keys of one chord shown together; typed text shown as a growing string (`type "merge"` →
  "merge" typed out), cleared 1.2 s after the last key; secrets as •••.
- Positions: bottom-center (default), top-center, near cursor.
- Mouse cast (`show-mouse on`): "Click", "Double-click", "Right-click", "Drag" labels with a tiny mouse glyph
  highlighting the button.
- Entrance/exit animations: rise + fade 160 ms; replacement crossfade.

## 7. Captions, callouts, title cards

- `caption` styles: `lower-third` (default: blurred-glass panel, title weight), `subtitle` (centered bottom text with
  backdrop), `bubble` (speech bubble near a target), `tag` (small label chip).
- `callout "text" pointing <target>`: a label with a curved arrow to the target point; placement auto-chosen to
  avoid covering the target and the cursor (try 8 sides/corners, pick the first that fits within safe margins).
- `title-card`: in-video centered title with subtitle, background dim, 2.5 s default.
- Text rendering: SkiaSharp + HarfBuzzSharp for shaping, bundled fonts (OFL: Inter, IBM Plex Sans, JetBrains Mono),
  emoji via Segoe UI Emoji / Noto Color Emoji fallback.
- Typewriter / word-by-word animations available on captions (`animate typewriter|words|fade`).

## 8. Transitions

Registered by name; each is `Composite(SKCanvas, FrameA, FrameB, p ∈ [0,1], params)` with an easing:
`cut`, `fade`, `dip-to-black`, `dip-to-color`, `slide-*`, `push-*`, `zoom-in`, `zoom-out`, `zoom-blur`, `whip-pan`
(directional motion blur), `iris`, `wipe-*`, `morph` (no crossfade: camera continues from A's last state into B's
first — for scenes that are continuous footage). Default between scenes: `fade 0.4s` (preset-dependent).

## 9. Themes and tokens

A render theme provides tokens: `accent`, `ink`, `paper`, `muted`, `danger`, `success`, fonts (`ui`, `display`,
`mono`), corner radii, shadow presets, caption glass blur, keycast colors. Themes are JSON files in
`assets/themes/` (`midnight`, `daylight`, `mono`, `sakura`, `phosphor`), selectable with `theme "…"`, overridable
per value (`set theme.accent #7c5cff`). Slides (phase 3) use the same token set so videos are visually consistent.

## 10. Emphasis, privacy and fun effects

| Effect | Behaviour |
|---|---|
| `highlight` ring/glow/box/underline | animated stroke around the tracked rect (draw-on 250 ms) |
| `spotlight` | dims everything except the tracked rect (feathered), animated |
| `blur` / `redact` | Gaussian blur / pixelate / solid bar on the tracked rect *in footage space before framing*; follows `track.rect` updates; `sensitive` regions are recorded in the render report |
| `magnify` | circular loupe showing scale× footage around the target, with a subtle lens edge |
| `annotate arrow/box/circle` | hand-drawn (rough.js-style jitter, deterministic seed) or clean strokes, draw-on animation |
| `confetti` | particle burst (deterministic seed), physics pre-simulated |
| `shake` | camera shake |
| `vignette`, `film-grain`, `color-grade <lut>` | global |
| `motion-blur` | temporal supersampling (N sub-frames, default 5) for cursor and camera only (cheap) or full-frame (expensive) |
| `progress-bar` | thin bar at the bottom showing video progress / chapter ticks |
| `watermark "logo.svg"` | corner logo |

## 11. Outputs

- `render <take> [--preset name] [--out file] [--format mp4|webm|gif|png-seq|apng] [--size 1920x1080] [--fps 60]
  [--from t --to t] [--scene "name"] [--draft] [--report]`.
- MP4: H.264 High (`libx264 -crf 18 -preset slow`, or NVENC), `+faststart`, yuv420p, BT.709 tagged.
- WebM: VP9 (`-crf 30 -b:v 0`) or AV1 (`libsvtav1`).
- GIF: palette per scene (`palettegen stats_mode=diff`, `paletteuse` with bayer/sierra dithering), fps 12–15,
  width ≤ 960 by default; warns when > 8 MB (README-friendly target, like the 2.7 MB GIF made by hand).
- Poster frame PNG (chosen `beat "poster"` or the middle of the first scene) and chapter list (`chapters.txt`,
  YouTube format; `ffmetadata` chapters embedded in MP4).
- Render report (`--report`): settings, warnings (sensitive regions, late steps), timings.
- `--draft`: half resolution, no motion blur, fast encoder — for quick checks.

## 12. Presets

Presets are JSON bundles of render settings (theme, framing, cursor, camera behaviour, keycast style, default
transition, effects). Built-in:

| Preset | Look |
|---|---|
| `screen-studio` | gradient background, padding 6%, radius 14, shadow, `arrow-modern` with tilt + ripple, auto-zoom on, keycast pills, fade transitions |
| `minimal` | full-bleed, `arrow-classic`, no tilt, no auto-zoom, minimal keycast |
| `presentation` | `dot` cursor with halo, spotlight on clicks, big captions, dip-to-black transitions |
| `docs-gif` | tuned for README GIFs: 960 px, 15 fps, high-contrast cursor, no grain/blur |
| `cinematic` | letterbox, color grade, dramatic zooms with overshoot + zoom blur, whip-pan transitions |

Scripts pick with `use preset "…"`, CLI overrides with `--preset`. Users can add presets in a project `presets/`
folder.

## 13. Performance

- Pre-pass simulations are O(events) and cached in `render-cache/` keyed by take hash + settings hash.
- GPU Skia surface when available; footage frame uploaded once per output frame; blur/shadow cached per layer when
  the camera is static.
- Target: ≥ real-time 1080p60 with `screen-studio` (no full-frame motion blur) on a mid-range GPU.

## 14. Testing

- Math: unit tests for tilt angle (direction cases: right, left, up, down, diagonal; slow vs fast; settle to 0),
  spring convergence within authored duration, log-space zoom, dead-zone follow, EDL mapping with cuts/slides/ramps.
- Golden frames: render chosen times of a tiny synthetic take (generated test video + event log) and compare to
  committed PNGs with a perceptual tolerance (e.g. ΔE / SSIM threshold); update with a `--update-goldens` switch.
- Determinism: rendering the same t twice → identical bytes (seeded effects).
- Output: ffprobe checks on produced files (codec, size, fps, duration, chapters).

## 15. Implementation order (suggested)

1. Decoder/encoder wrappers + compositor skeleton + framing/background (static camera) + plain cursor → parity with
   phase 1 `render --plain`.
2. CursorTrack + SVG cursor library + **tilt** + ripples + auto-cursor.
3. EDL (cuts, speed ramps, scene marks, chapters) + transitions.
4. Camera: zoom directives, springs, follow, clamping, dramatic options, auto-zoom.
5. Keycast + mouse cast; captions/callouts/title cards + text stack.
6. Effects: highlight, spotlight, blur/redact (tracked), magnify, annotate, confetti, global effects.
7. Themes + presets; outputs (mp4/webm/gif/png-seq), chapters, poster, report.
8. Performance pass (GPU, parallel chunks, caches).
