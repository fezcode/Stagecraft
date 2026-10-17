# Phase 1d — WGC/Window Capture, FrameStamper, FFmpeg Encoder, `run` and `takes` — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or
> superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build `Stagecraft.Capture` (CFR `FrameStamper`, `frames.bin` writer, FFmpeg discovery/capability probe,
`FfmpegVideoEncoder`, window-only and monitor/region frame capture with OS cursor excluded, privacy `preflight.png`
snapshot, and `CaptureSession`) and wire the CLI commands `stagecraft run` and `stagecraft takes`.

**Architecture:** `Stagecraft.Capture` (`net10.0-windows10.0.19041.0`) implements `ICaptureSource` from
`Stagecraft.Runner` and bridges variable-rate captured BGRA8 frames to a constant-frame-rate (CFR) FFmpeg stdin pipe
on the QPC take clock. Frame acquisition (`IFrameCaptureBackend`) and encoding (`IVideoEncoder` / `IFfmpegProcessRunner`)
sit behind narrow seams so all CFR duplication/drop math, resize letterboxing (`STG0702`), encoder argument selection,
privacy preflight, `stagecraft run`, and `stagecraft takes` are deterministically tested without touching the real screen.

**Tech Stack:** .NET 10 (`net10.0-windows10.0.19041.0`), Win32 `PrintWindow(PW_RENDERFULLCONTENT)` / DWM window-only
surface capture & monitor crop, external `ffmpeg.exe` >= 6.0, xunit 2.9.3.

**Spec:**
- `docs/specs/2026-10-16-00-overview-design.md` §4 (solution layout), §5 (take folder), §6.1 (privacy)
- `docs/specs/2026-10-16-02-phase1-runner-recording-design.md` §2 (CLI), §4 (clock & sync), §5.6 (capture, encoder,
  FFmpeg discovery, privacy preflight), §8 (testing), §11 slice 7

## Global Constraints

- Warnings as errors (`TreatWarningsAsErrors=true`), nullable enabled, .NET analyzers enabled.
- Tests use plain xunit `Assert` (no FluentAssertions).
- **Never move the real mouse or capture the real screen in default unit tests.**
- **Privacy is non-negotiable** (spec 00 §6.1): window capture captures only the declared window's pixels (even if
  other windows overlap it) with the OS cursor hidden; `capture monitor|region` requires saving `preflight.png` and
  user confirmation unless `--yes` is passed.
- Keep files under ~400 lines; split into focused files.
- Commit after each task using `git commit -F <file>` with title and body only — **no `Co-Authored-By` or AI attribution**.

## Review Focus

1. **CFR `FrameStamper` accuracy (spec 02 §4):** For output tick `k` (`time = k / fps`), `FrameStamper` emits the
   latest captured frame with timestamp `<= tick` (duplicating when nothing changed, dropping superseded intermediate
   frames when multiple frames arrive within one tick), tracks bounded back-pressure (`maxQueueDepth = 30`) with
   `capture.drop` counts, and writes optional `frames.bin` (`--frame-index`).
2. **Window resize handling (`STG0702`, spec 02 §5.6):** If the target window resizes mid-take, `RawBgraFrame.LetterboxTo`
   scales/centers the new frame into the initial canvas dimensions and logs warning `STG0702` so the FFmpeg rawvideo
   stream never corrupts.
3. **FFmpeg discovery & encoder selection (spec 02 §5.6):** Searches `--ffmpeg`, `STAGECRAFT_FFMPEG`, config file, and
   `PATH` (plus standard MSYS2/Mingw64 path fallback), verifies version >= 6.0 (`STG2401`, exit code 4), and selects
   the first available hardware or software encoder (`h264_nvenc`, `h264_amf`, `h264_qsv`, `libx264`) with `yuv444p`
   where supported.
4. **End-to-end `run` and `takes` CLI commands (spec 02 §2, §6):** `stagecraft run` produces a complete take folder
   (`take.json` with `video` metadata, `raw.mkv`, `events.jsonl`, `resolved.json`, `script.stage`, `run.log`, and
   optional `preflight.png` / `frames.bin`), and `stagecraft takes` lists takes in human-readable or `--json` format.

---

### Task 1: Create `Stagecraft.Capture` & `Stagecraft.Capture.Tests`, Implement `RawBgraFrame` and `FrameStamper`

**Files:**
- Modify: `Stagecraft.sln`, `src/Stagecraft.Runner/Abstractions/ICaptureSource.cs`,
  `src/Stagecraft.Runner/Execution/RunOrchestrator.cs`
- Create: `src/Stagecraft.Capture/Stagecraft.Capture.csproj`,
  `tests/Stagecraft.Capture.Tests/Stagecraft.Capture.Tests.csproj`,
  `src/Stagecraft.Capture/RawBgraFrame.cs`,
  `src/Stagecraft.Capture/FrameStamper.cs`,
  `src/Stagecraft.Capture/FrameIndexFile.cs`,
  `tests/Stagecraft.Capture.Tests/FrameStamperTests.cs`

**Interfaces & Behaviour:**
- `RawBgraFrame(long QpcTimestamp, int Width, int Height, byte[] Pixels)`:
  - Tightly-packed BGRA8 buffer (`Width * Height * 4` bytes).
  - `RawBgraFrame LetterboxTo(int targetWidth, int targetHeight)`: returns `this` if dimensions match; otherwise
    nearest-neighbor scales while preserving aspect ratio and centers on a black BGRA canvas of `targetWidth x targetHeight`.
  - `RawBgraFrame Crop(PixelRect cropRect)`: extracts a sub-rectangle for `capture region`.
- `FrameStamper`:
  - Constructed with `(long t0Qpc, long qpcFrequency, double fps, int maxQueueDepth = 30)`.
  - `bool TrySubmitFrame(RawBgraFrame frame, out int droppedCount)`: accepts a newly captured frame; if pending queue
    exceeds `maxQueueDepth`, drops the oldest pending frame and reports `droppedCount = 1`.
  - `IReadOnlyList<StampedOutputFrame> EmitFramesUpTo(long currentQpc)`: for every output tick `k = NextTickIndex`
    where `k / fps <= (currentQpc - t0Qpc) / (double)qpcFrequency + 1e-9`, selects the latest submitted frame with
    `QpcTimestamp <= tickQpc` (or the first frame if `frame.QpcTimestamp > tickQpc`), advances `NextTickIndex`, and
    records `FrameIndexEntry(int FrameNumber, long SourceQpc, double TargetTimeSeconds)`.
- `FrameIndexFile`:
  - Binary writer/reader for `frames.bin` (`STGFRM01` 8-byte magic + `int32 count` + records of
    `(int32 frameNumber, int64 sourceQpc, double targetSeconds)`).
- `ICaptureSource` extended with optional properties:
  - `VideoInfo? CompletedVideo => null;`
  - `int DroppedFrames => 0;`
  - `IReadOnlyList<(string Code, string Message)> CaptureWarnings => [];`

- [x] **Step 1: Create projects, add to `Stagecraft.sln`, and write failing tests in `FrameStamperTests.cs`**
- [x] **Step 2: Run `dotnet test tests/Stagecraft.Capture.Tests` to verify failure**
- [x] **Step 3: Implement `RawBgraFrame`, `FrameStamper`, `FrameIndexFile`, and `ICaptureSource` updates**
- [x] **Step 4: Run tests to verify they pass**
- [x] **Step 5: Commit** — `Add Stagecraft.Capture project and CFR FrameStamper`

---

### Task 2: FFmpeg Discovery (`FfmpegLocator`), Encoder Selection, and `FfmpegVideoEncoder`

**Files:**
- Create: `src/Stagecraft.Capture/Ffmpeg/FfmpegLocator.cs`,
  `src/Stagecraft.Capture/Ffmpeg/FfmpegEncoderSelector.cs`,
  `src/Stagecraft.Capture/Ffmpeg/IVideoEncoder.cs`,
  `src/Stagecraft.Capture/Ffmpeg/FfmpegVideoEncoder.cs`,
  `tests/Stagecraft.Capture.Tests/FfmpegEncoderTests.cs`

**Interfaces & Behaviour:**
- `IFfmpegProbeBackend`:
  - `bool FileExists(string path)`
  - `string? GetEnvironmentVariable(string name)`
  - `string? ReadConfigFfmpegPath()`
  - `(int ExitCode, string Stdout, string Stderr) RunProcess(string exePath, string arguments, int timeoutMs = 5000)`
- `FfmpegLocator`:
  - `FfmpegInfo Locate(string? explicitPath = null)`: checks `explicitPath`, `STAGECRAFT_FFMPEG`, config file, `PATH`
    entries, and common Windows locations (`D:\Apps\msys64\mingw64\bin\ffmpeg.exe`).
  - Runs `ffmpeg -version`, parses major.minor version (handles `ffmpeg version 6.1.1`, `ffmpeg version 7.0-...`,
    `ffmpeg version N-...` git builds), fails with `RunnerException("STG2401", ...)` if not found or `< 6.0`.
  - Runs `ffmpeg -hide_banner -encoders` to discover available encoders (`h264_nvenc`, `h264_amf`, `h264_qsv`, `libx264`).
- `FfmpegEncoderSelector`:
  - `EncoderChoice Select(string requestedMode, IReadOnlySet<string> availableEncoders, int width, int height, double fps, string outputPath)`
  - Supports `auto`, `nvenc`, `amf`, `qsv`, `x264`.
  - Chooses `yuv444p` when supported (`h264_nvenc`, `libx264`) and `yuv420p` otherwise (or if dimensions are odd,
    forces `yuv444p` or pads to even dimensions).
  - Builds exact argument list for `ffmpeg`.
- `IVideoEncoder : IAsyncDisposable`:
  - `string EncoderName { get; }`
  - `string PixelFormat { get; }`
  - `int FramesWritten { get; }`
  - `Task StartAsync(int width, int height, double fps, string outputPath, CancellationToken ct = default)`
  - `Task WriteFrameAsync(ReadOnlyMemory<byte> bgraBytes, CancellationToken ct = default)`
  - `Task CompleteAsync(CancellationToken ct = default)`

- [x] **Step 1: Write failing tests in `FfmpegEncoderTests.cs`**
- [x] **Step 2: Run tests to verify they fail**
- [x] **Step 3: Implement `FfmpegLocator`, `FfmpegEncoderSelector`, `IVideoEncoder`, and `FfmpegVideoEncoder`**
- [x] **Step 4: Run tests to verify they pass**
- [x] **Step 5: Commit** — `Add FFmpeg discovery, capability probe and rawvideo pipe encoder`

---

### Task 3: Window/Monitor Capture Backend, Privacy `PreflightSnapshot`, and `CaptureSession`

**Files:**
- Create: `src/Stagecraft.Capture/IFrameCaptureBackend.cs`,
  `src/Stagecraft.Capture/Win32WindowCaptureBackend.cs`,
  `src/Stagecraft.Capture/PreflightSnapshot.cs`,
  `src/Stagecraft.Capture/CaptureSession.cs`,
  `tests/Stagecraft.Capture.Tests/CaptureSessionTests.cs`

**Interfaces & Behaviour:**
- `IFrameCaptureBackend : IDisposable`:
  - `PixelRect CaptureBounds { get; }`
  - `RawBgraFrame? TryCaptureFrame()`
- `Win32WindowCaptureBackend : IFrameCaptureBackend`:
  - Window mode: captures only the declared `HWND` using `PrintWindow(hwnd, hdc, PW_RENDERFULLCONTENT)` with `BitBlt`
    fallback, queries `DwmGetWindowAttribute(DWMWA_EXTENDED_FRAME_BOUNDS)` for physical bounds, never captures the OS
    cursor (`CURSORINFO` / `DrawIconEx` is never called), and stamps `Stopwatch.GetTimestamp()`.
  - Monitor / Region mode: captures the declared monitor work/screen rect (and crops to `Region` if specified) via GDI
    `BitBlt` (`SRCCOPY` only, no `CAPTUREBLT`, cursor excluded).
- `PreflightSnapshot`:
  - `static void SavePng(RawBgraFrame frame, string filePath)`: writes a valid standard 32-bit RGBA PNG file
    (PNG signature, `IHDR`, zlib-compressed `IDAT` via `ZLibStream`, `IEND`) without requiring external image libraries.
- `CaptureSession : ICaptureSource`:
  - Connects `IFrameCaptureBackend`, `FrameStamper`, `IVideoEncoder`, and `ITakeClock`.
  - `StartAndWaitFirstFrameAsync`: polls `IFrameCaptureBackend.TryCaptureFrame()` until the first non-null frame arrives,
    initializes `FrameStamper` with `firstFrame.QpcTimestamp`, starts `IVideoEncoder`, starts a background CFR pump
    task, and returns `CapturedFrame(firstFrame.QpcTimestamp, width, height)`.
  - Detects window resize mid-take: if a subsequent frame's dimensions differ from the first frame, logs warning
    `STG0702` (`Window resized during capture; letterboxing to initial canvas`) once and calls `frame.LetterboxTo(initialW, initialH)`.
  - On `StopAsync`: stops background loop, flushes remaining CFR ticks up to `clock.Now`, completes `IVideoEncoder`,
    optionally writes `frames.bin`, and populates `CompletedVideo` (`VideoInfo`).

- [x] **Step 1: Write failing tests in `CaptureSessionTests.cs`**
- [x] **Step 2: Run tests to verify they fail**
- [x] **Step 3: Implement `IFrameCaptureBackend`, `Win32WindowCaptureBackend`, `PreflightSnapshot`, and `CaptureSession`**
- [x] **Step 4: Run tests to verify they pass**
- [x] **Step 5: Commit** — `Add window/monitor capture backend, PNG preflight snapshot and CaptureSession`

---

### Task 4: CLI `stagecraft run` and `stagecraft takes` Commands

**Files:**
- Modify: `src/Stagecraft.Cli/Stagecraft.Cli.csproj`,
  `src/Stagecraft.Cli/RunnerCliServices.cs`,
  `src/Stagecraft.Cli/CliApp.cs`,
  `src/Stagecraft.Cli/HelpText.cs`
- Create: `src/Stagecraft.Cli/Commands/RunCommand.cs`,
  `src/Stagecraft.Cli/Commands/TakesCommand.cs`,
  `tests/Stagecraft.Cli.Tests/RunAndTakesCliTests.cs`

**Interfaces & Behaviour:**
- `IRunnerCliServices`:
  - Extended with `ICaptureSource CreateCaptureSession(CaptureSessionOptions options)` and
    `FfmpegInfo LocateFfmpeg(string? explicitPath)`.
- `RunCommand`:
  - `stagecraft run <script> [--out <dir>] [--yes] [--from <checkpoint>] [--seed <n>] [--fps <n>] [--encoder auto|nvenc|amf|qsv|x264] [--ffmpeg <path>] [--preflight] [--frame-index] [--label <text>]`
  - Checks script (`ExitCodes.ScriptError = 1` on diagnostics errors).
  - Verifies FFmpeg via `services.LocateFfmpeg` (`ExitCodes.Environment = 4` on `STG2401`).
  - Prints `PreRunPrompt` summary; if `capture monitor|region` or `--preflight`, saves `preflight.png` and prompts user
    to inspect it before continuing (unless `--yes`).
  - Runs `RunOrchestrator` with the created `ICaptureSource`, prints take folder and summary, and returns exit code
    `0` (`Complete`), `2` (`Failed`), `3` (`Aborted`), or `4` (`Environment`).
- `TakesCommand`:
  - `stagecraft takes [<dir>] [--json]`
  - Note: `<dir>` is optional (defaults to `takes`), so `CliApp` allows `takes` to be invoked with or without a
    positional argument.
  - Lists discovered takes with folder name, status, duration, fps, frames, and script path, or outputs JSON with `--json`.

- [x] **Step 1: Write failing tests in `RunAndTakesCliTests.cs`**
- [x] **Step 2: Run tests to verify they fail**
- [x] **Step 3: Implement `RunCommand`, `TakesCommand`, and update `CliApp`, `HelpText`, and `RunnerCliServices`**
- [x] **Step 4: Run tests to verify they pass; run `./build.ps1` to verify full build and publish**
- [x] **Step 5: Commit** — `Add run and takes CLI commands`
