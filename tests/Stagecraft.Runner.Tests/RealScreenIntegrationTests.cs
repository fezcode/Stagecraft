using Stagecraft.Runner.Resolution;
using Stagecraft.Runner.Win32;
using Xunit;

public class RealScreenIntegrationTests
{
    /// <summary>
    /// Opt-in real-screen test (<c>Category=RealScreen</c>) that verifies Win32 virtual screen bounds and UIA desktop access.
    /// Excluded from default <c>dotnet test</c> and <c>./build.ps1</c> runs (AGENTS.md, spec 02 §8).
    /// </summary>
    [Fact]
    [Trait("Category", "RealScreen")]
    public void RealScreen_virtual_desktop_and_uia_probe_are_accessible()
    {
        var interop = new Win32SendInputInterop();
        var bounds = interop.GetVirtualScreenBounds();
        Assert.True(bounds.Width > 0 && bounds.Height > 0);

        using var uia = new FlaUiaBackend();
        var cursor = interop.GetCursorPos();
        _ = uia.GetElementAtPoint(cursor);
    }
}
