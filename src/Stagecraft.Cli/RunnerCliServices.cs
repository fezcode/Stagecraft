using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Resolution;
using Stagecraft.Runner.Win32;

namespace Stagecraft.Cli;

/// <summary>Runner dependencies used by <c>dry-run</c>, <c>rehearse</c>, and <c>run</c> CLI commands.</summary>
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
        ConditionProbe = new LiveConditionProbe(uia, WindowController);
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

    public void Dispose() => uia.Dispose();
}
