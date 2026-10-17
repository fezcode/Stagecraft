using Stagecraft.Lang.Planning;
using Stagecraft.Runner.Execution;

namespace Stagecraft.Cli.Commands;

/// <summary>Refuses <c>--from &lt;checkpoint&gt;</c> naming a checkpoint the script does not have (exit 1, STG2201).</summary>
static class CheckpointGuard
{
    public static string? Unknown(Plan plan, string? fromCheckpoint)
    {
        if (string.IsNullOrEmpty(fromCheckpoint)) return null;
        var names = Scheduler.CheckpointNames(plan);
        if (names.Contains(fromCheckpoint, StringComparer.Ordinal)) return null;
        return names.Count == 0
            ? $"error STG2201: --from \"{fromCheckpoint}\": the script has no checkpoints."
            : $"error STG2201: --from \"{fromCheckpoint}\": no such checkpoint; the script has {string.Join(", ", names.Select(n => $"\"{n}\""))}.";
    }
}
