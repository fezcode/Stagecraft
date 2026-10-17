# Phase 3 (`Stagecraft.Slides`) Implementation Plan

## Goal
Implement PowerPoint-grade animated hero slides (`Stagecraft.Slides`, spec 04) rendered by the same deterministic SkiaSharp engine as `Stagecraft.Render`:
1. **Slide Model (`SlideDefinition`, `SlideElement`, `SlideParser`)**:
   - Parses both `BoundStatement` AST (`slide <layout> <duration> ... { ... }`) and `DirectiveEvent` (`name = "slide"`, `args["elements"]` / `args["title"]`, etc.).
   - Supports inserted slides (`slide ...`) and overlay slides (`slide ... over position bottom height 34%`).
2. **Layouts (`SlideLayoutEngine`)**:
   - All 11 built-in layouts: `hero`, `feature`, `split`, `steps`, `grid`, `code`, `quote`, `stats`, `timeline`, `end`, `blank`.
   - Responsive slot geometry for `16:9`, `1:1`, and `9:16` canvas aspect ratios, plus free placement (`at (x%, y%) size (w%, h%) rotate <deg>`).
   - Auto-shrink font size with overflow warning when text exceeds slot bounds.
3. **Animation & Continuity (`SlideAnimationEngine`, `SlideMorpher`)**:
   - Entrances (`fade`, `rise`, `drop`, `slide-left`, `slide-right`, `scale-in`, `pop`, `blur-in`, `wipe`, `mask-reveal`, `typewriter`, `scramble`, `draw`, `count-up`, `flip`), emphasis (`pulse`, `shine`, `wiggle`, `glow`, `highlight`), and automatic 250 ms exit fade.
   - Staggering (`stagger words|lines|chars|items <d>`) and custom `delay` / `duration` / `ease`.
   - `morph` ("Magic Move" continuity matching elements across consecutive slides by `id` or same slot + text, interpolating rect/scale/color).
4. **Backgrounds, Take Media & Vector Assets (`SlideBackgroundRenderer`, `SlideCompositor`)**:
   - Backgrounds: `solid`, `gradient linear|radial`, animated `mesh` (4-6 control points with smooth drift/breathe noise), `particles`, `grid lines animate scroll`, `footage blurred` (frosted glass over live take).
   - Take media: `frame at take <t>` (redacted), `crop rect(...)`, `screenshot of <target> at take <t>`.
   - Bundled vector icons (`lucide:*`, `phosphor:*`), key-chord chips (`chip keys:"..." label "..."`), deterministic QR matrix rendering (`qr "..."`), code blocks with line highlights & diff markers.
5. **Export & CLI Integration (`SlideExporter`, `SlidesCommand`, `RenderCommand`)**:
   - Hook `SlideCompositor.RenderSlideDirective` into `FrameCompositor` (`RenderSettings.SlideRenderer`).
   - Add `stagecraft slides <script> [--png] [--pdf] [--theme <name>] [--size <WxH>] [--out <dir>]` exporting PNG frames and multi-page handout PDF via `SKDocument.CreatePdf`.
