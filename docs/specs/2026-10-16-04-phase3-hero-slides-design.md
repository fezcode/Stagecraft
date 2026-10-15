# Phase 3 — hero slides

Status: **draft for review** (2026-10-16) · Parent: [00 overview](2026-10-16-00-overview-design.md) ·
Language hooks: [01 §8.6](2026-10-16-01-stage-language-design.md) · Rendered by: [03](2026-10-16-03-phase2-renderer-design.md)

**Owner's words:** "we will add powerpoint like powerful hero slides that describe the feature with effects and
animations too, this tool must be the most comprehensive tool there is."

**Goal.** Slides authored in the same `.stage` file (or an imported `.deck.stage`) that look like a designed product
launch — big type, animated entrances, motion backgrounds, feature cards, code and screenshot callouts, stats — and
flow into and out of the live footage with transitions. Rendered by the same SkiaSharp engine, so they are
pixel-consistent with captions and keycast, and scrubbable in the Studio.

**Exit demo.** The clockt feature video opens with an animated title slide ("clockt 0.5.27 — Merge tabs, move
panes"), has a feature card before each scene (icon, headline, two bullets, a key-chord chip), uses a split slide
with a frozen frame from the take ("Before / After"), a stats slide ("0 shells restarted"), and an end card with the
repo URL — all within one script, in two themes.

---

## 1. Concepts

- **Slide** = a timed composition of **elements** on a canvas, with a **layout** (named template that places
  elements in slots), a **background**, element **animations** (entrance / emphasis / exit), and a **transition**
  in and out.
- **Insertion vs overlay**: `slide …` inserts (live footage paused, cursor hidden). `slide … over` overlays on
  live footage (e.g. a lower-half feature card while the demo continues).
- **Theme** tokens are shared with the renderer (spec 03 §9).
- Everything is **deterministic and a pure function of time**, like the renderer.

## 2. Syntax

```stage
slide hero 3.5s transition zoom-blur {
  kicker   "clockt 0.5.27"
  title    "Merge tabs. Move panes."
  subtitle "Two tabs become one — and nothing restarts."
  background mesh accent ink animate drift
  animate title    rise 600ms stagger words 60ms
  animate subtitle fade 400ms delay 500ms
}

slide feature 4s {
  icon     lucide:"git-merge"
  title    "Merge tabs"
  bullets  [ "Drop a tab on the middle of another", "Or: Merge Into ▸ on the tab menu" ]
  chip     keys:"ctrl+shift+p" label "Merge This Tab Into…"
  media    frame at take 6.2s crop rect(ui:"api") rounded 12 shadow soft
  animate  bullets rise stagger 120ms
}

slide split 4s {
  left  { label "Before"  media frame at take 1.0s }
  right { label "After"   media frame at take 9.5s }
  divider animate wipe
}

slide stats 3s { stat "0" label "shells restarted" ; stat "3" label "ways to merge" ; animate stats count-up }

slide end 3s {
  title "github.com/fezcode/clockt"
  qr    "https://github.com/fezcode/clockt"
  logo  "assets/clockt.svg"
}

slide feature 3s over position bottom height 34% {   # overlay card while footage continues
  title "Drag panes by their header" ; bullets [ "Drop on any edge" ]
}
```

Element statements: `kicker title subtitle body bullets quote author code (lang, highlight lines) image video
(muted, loop, trim) media (frame at … | image | video | screenshot of <target> at …) icon (lucide/phosphor/svg)
chip (keys/label) stat qr logo shape (rect/circle/line, fill/stroke) text (free, with position) group { … }`.

Free placement (outside layouts): `at (x%, y%) size (w%, h%) align center rotate 4deg z 2`.

## 3. Layouts (registry, extensible)

| Layout | Slots |
|---|---|
| `hero` | kicker, title, subtitle, background, optional logo |
| `feature` | icon, title, bullets/body, chip(s), media (right or below) |
| `split` | left, right (each: label + media/text), divider |
| `steps` | 2–5 numbered steps with icons, connector line |
| `grid` | 2×2 / 3×2 feature tiles |
| `code` | title, code block with line highlights and animated diff (lines in/out) |
| `quote` | quote, author, avatar |
| `stats` | 1–4 big numbers with labels |
| `timeline` | horizontal milestones |
| `end` | title, URL, QR, logo, social handles |
| `blank` | free placement only |

Layouts are responsive to canvas aspect (16:9, 1:1, 9:16) with per-aspect slot rules.

## 4. Animation system

- **Entrance**: `fade`, `rise`, `drop`, `slide-left|right`, `scale-in`, `pop` (overshoot), `blur-in`, `wipe`,
  `mask-reveal` (text revealed by a moving mask), `typewriter`, `scramble` (characters resolve), `draw` (for
  shapes/lines/arrows: stroke draw-on), `count-up` (numbers), `flip`.
- **Emphasis**: `pulse`, `shine` (sheen sweep), `wiggle`, `glow`, `highlight` (marker sweep under text).
- **Exit**: mirrors of entrances; default automatic exit = fade 250 ms at slide end.
- **Staggering**: `stagger words|lines|chars|items <d>`; per-element `delay`, `duration`, `ease` (same easing
  registry as spec 01 §7.1, incl. `spring(…)`).
- **Continuity**: `morph` between consecutive slides — elements with the same `id` animate position/size/color
  between slides (Keynote "Magic Move" style). Matching by explicit `id "title"` or by same slot + same text.
- Timeline model: each element has a list of keyframed properties (opacity, translate, scale, rotate, blur, mask
  progress, text reveal progress, color); animations are presets generating those keyframes.

## 5. Backgrounds

`solid <c>`, `gradient linear|radial <c1> <c2> [angle]`, `mesh <c…> [animate drift|breathe]` (4–6 control points
animated with smooth noise), `particles [count, speed]`, `noise grain`, `grid lines animate scroll`,
`image "…" [blur r] [ken-burns]`, `video "…" [loop]`, `footage blurred` (the live take behind glass — great for
overlay cards), `lottie "file.json"` (Skottie).

## 6. Themes

Same token set as the renderer (spec 03 §9) plus slide typography scale (display/title/subtitle/body sizes per
canvas height), spacing scale, and default animation choices. Themes ship as JSON; a project can define a brand
theme (`theme "brand.json"`): logo, fonts (bundled or system), colors.

## 7. Media from the take

- `frame at take <time>` freezes a frame of the raw footage (already redacted per active `redact` directives).
- `crop rect(<target>)` uses the target rect as resolved at that time (from `resolved.json`/`track.rect` events).
- `clip from take <t1> to <t2> [speed 2x]` embeds a live clip inside a slide (e.g. a picture-in-picture demo on a
  feature card).
- `screenshot of <target> at take <t>` = frame + crop + rounded + shadow convenience.

## 8. Lottie and vector assets

- Lottie via **SkiaSharp.Skottie** (`lottie "anim.json" [loop] [speed]`).
- Icons: bundled Lucide and Phosphor SVG sets referenced by name (`lucide:"git-merge"`), recoloured with tokens.
- SVG images via Svg.Skia.

## 9. Export

- Slides render inside the video through the renderer's EDL (spec 03 §2).
- `stagecraft slides <script> --png` exports each slide's final state (and optionally every animation step) as
  PNG; `--pdf` exports a handout PDF (one page per slide, final state).

## 10. Testing

Golden frames for each layout × theme at t = 0, mid-entrance, settled; animation curve unit tests; morph matching
tests; text layout tests (wrapping, overflow → auto-shrink with a warning, RTL basic support via HarfBuzz).

## 11. Implementation order (suggested)

1. Slide model + timing in the EDL + `blank` layout with free elements (text, shape, image).
2. Animation engine (keyframes, presets, stagger, easing).
3. Layouts `hero`, `feature`, `end` + themes.
4. Backgrounds (gradient, mesh animated, image, footage blurred) + transitions into/out of footage.
5. Media from the take (frame, crop, clip) + icons + chips.
6. Remaining layouts (`split`, `steps`, `grid`, `code`, `quote`, `stats`, `timeline`), `count-up`, `typewriter`,
   `mask-reveal`.
7. `morph`; Lottie; overlay slides; PNG/PDF export.
