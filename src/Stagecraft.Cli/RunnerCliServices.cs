using System.Globalization;
using Stagecraft.Capture;
using Stagecraft.Capture.Ffmpeg;
using Stagecraft.Render.VideoIo;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Picker;
using Stagecraft.Runner.Resolution;
using Stagecraft.Runner.Win32;
using Stagecraft.Timeline;

namespace Stagecraft.Cli;

public sealed record CaptureSessionRequest(
    string TakeDirectory,
    Stagecraft.Lang.Checking.CaptureDecl? Capture,
    WindowStateInfo? TargetWindow,
    FfmpegInfo Ffmpeg,
    double Fps,
    string EncoderMode,
    bool WriteFrameIndex,
    bool SavePreflightPng);

/// <summary>Runner dependencies used by <c>dry-run</c>, <c>rehearse</c>, <c>run</c>, <c>pick</c>, and <c>render</c> CLI commands.</summary>
public interface IRunnerCliServices
{
    ITakeClock Clock { get; }
    IInputDriver InputDriver { get; }
    ITargetResolver TargetResolver { get; }
    IWindowController WindowController { get; }
    IConditionProbe ConditionProbe { get; }
    IShellRunner ShellRunner { get; }
    IHighlightOverlay HighlightOverlay { get; }
    TextReader Stdin { get; }

    IUiaBackend UiaBackend => new InMemoryUiaBackend();

    /// <summary>Arms the panic key, interference hooks, Ctrl+C and the pause prompt for one run (no-op by default).</summary>
    IDisposable AttachSafety(Stagecraft.Runner.Safety.SafetyMonitor monitor, TextWriter output) => NoSafety.Instance;
    IPickInputSource PickInputSource => new ConsolePickInputSource();

    FfmpegInfo LocateFfmpeg(string? explicitPath = null) =>
        new FfmpegLocator().Locate(explicitPath);

    IVideoFrameSource CreateRenderFrameSource(FfmpegInfo ffmpeg, string videoFilePath, int width, int height, double fps, int expectedFrames) =>
        new FfmpegVideoFrameSource(ffmpeg.ExePath, videoFilePath, width, height, fps, expectedFrames);

    IRenderVideoSink CreateRenderVideoSink(FfmpegInfo ffmpeg, string format, bool draft) =>
        new FfmpegRenderVideoSink(ffmpeg.ExePath, format, draft);

    ICaptureSource CreateCaptureSession(CaptureSessionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        // Exactly the declared window, monitor or region, via Windows.Graphics.Capture; never a guessed rectangle.
        var target = Stagecraft.Capture.Wgc.CaptureTargetSelection.Choose(request.Capture, request.TargetWindow, Stagecraft.Capture.Wgc.DisplayInfo.Monitors());
        IFrameCaptureBackend backend = new Stagecraft.Capture.Wgc.WgcCaptureBackend(target);

        var encoder = new FfmpegVideoEncoder(request.Ffmpeg, request.EncoderMode);
        return new CaptureSession(
            backend,
            encoder,
            Clock,
            new CaptureSessionOptions(
                OutputDirectory: request.TakeDirectory,
                Fps: request.Fps,
                WriteFrameIndex: request.WriteFrameIndex),
            savePreflightPng: request.SavePreflightPng);
    }
}

sealed class NoSafety : IDisposable
{
    public static readonly NoSafety Instance = new();

    public void Dispose() { }
}

/// <summary>Production Windows services backed by <see cref="SendInputDriver"/>, <see cref="Win32WindowController"/>, and <see cref="FlaUiaBackend"/>.</summary>
public sealed class WindowsRunnerCliServices : IRunnerCliServices, IDisposable
{
    readonly FlaUiaBackend uia = new();

    public WindowsRunnerCliServices(TextReader? stdin = null)
    {
        Clock = new QpcTakeClock();
        InputDriver = new SendInputDriver();
        WindowController = new Win32WindowController(clock: Clock);
        TargetResolver = new LiveTargetResolver(uia, Clock);
        ConditionProbe = new LiveConditionProbe(uia, WindowController, Clock);
        ShellRunner = new ProcessShellRunner();
        HighlightOverlay = new Win32HighlightOverlay(Clock);
        Stdin = stdin ?? Console.In;
    }

    public ITakeClock Clock { get; }
    public IInputDriver InputDriver { get; }
    public ITargetResolver TargetResolver { get; }
    public IWindowController WindowController { get; }
    public IConditionProbe ConditionProbe { get; }
    public IShellRunner ShellRunner { get; }
    public IHighlightOverlay HighlightOverlay { get; }
    public TextReader Stdin { get; }
    public IUiaBackend UiaBackend => uia;
    public IPickInputSource PickInputSource { get; } = new ConsolePickInputSource();

    public IDisposable AttachSafety(Stagecraft.Runner.Safety.SafetyMonitor monitor, TextWriter output) =>
        new ConsoleSafety(monitor, Stdin, output);

    public void Dispose()
    {
        (HighlightOverlay as IDisposable)?.Dispose();
        uia.Dispose();
    }
}
