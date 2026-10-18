using System.Globalization;

namespace Stagecraft.TargetApp;

/// <summary>
/// Opt-in log of what TargetApp actually received (pointer presses, moves, releases, capture loss, drops), written
/// when <c>STAGECRAFT_TARGETAPP_LOG</c> names a file. Real-screen tests print it, so a failure shows whether the input
/// never arrived or arrived somewhere unexpected.
/// </summary>
static class InteractionLog
{
    static readonly string? LogPath = Environment.GetEnvironmentVariable("STAGECRAFT_TARGETAPP_LOG");
    static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    static readonly Lock Gate = new();

    public static bool Enabled => !string.IsNullOrEmpty(LogPath);

    public static void Write(string message)
    {
        if (!Enabled) return;
        // qpc is the system-wide performance counter, the same clock the take uses, so tests can line events up.
        var line = string.Create(CultureInfo.InvariantCulture, $"{Clock.Elapsed.TotalSeconds,8:0.000}  qpc={System.Diagnostics.Stopwatch.GetTimestamp()}  {message}{Environment.NewLine}");
        lock (Gate)
        {
            try
            {
                File.AppendAllText(LogPath!, line);
            }
            catch (IOException)
            {
                // Diagnostics never break the app.
            }
        }
    }
}
