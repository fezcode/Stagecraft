namespace Stagecraft.Runner.Safety;

/// <summary>
/// Serialises pointer operations and keyboard operations across concurrent tasks inside <c>together</c>,
/// while allowing a keyboard operation (e.g. <c>hold-key</c>) and a pointer operation (e.g. <c>drag</c>)
/// to run in parallel (spec 02 §5.4).
/// </summary>
public sealed class InputQueue : IDisposable
{
    readonly SemaphoreSlim pointerGate = new(1, 1);
    readonly SemaphoreSlim keyboardGate = new(1, 1);

    public async Task RunPointerAsync(Func<CancellationToken, Task> action, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        await pointerGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await action(ct).ConfigureAwait(false);
        }
        finally
        {
            pointerGate.Release();
        }
    }

    public async Task RunKeyboardAsync(Func<CancellationToken, Task> action, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        await keyboardGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await action(ct).ConfigureAwait(false);
        }
        finally
        {
            keyboardGate.Release();
        }
    }

    public void Dispose()
    {
        pointerGate.Dispose();
        keyboardGate.Dispose();
    }
}
