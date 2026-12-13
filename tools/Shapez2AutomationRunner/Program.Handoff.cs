using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Shapez2AutomationRunner;

internal partial class Program
{
    private static void WriteFailureHandoff(Process? game, string bridgeRoot)
    {
        if (game == null || game.HasExited) throw new InvalidOperationException("cannot hand off an exited or unidentified game");
        if (string.IsNullOrWhiteSpace(s_artifactsDir)) throw new InvalidOperationException("failure handoff requires an artifacts directory");
        Directory.CreateDirectory(s_artifactsDir);
        var lease = new JsonObject { ["state"] = "handed-off", ["owner_pid"] = game.Id, ["owner_started_utc"] = game.StartTime.ToUniversalTime().ToString("O"),
            ["wrapper_pid"] = Environment.ProcessId, ["termination_source"] = "explicit HandoffOnFailure policy; game retained", ["bridgeRoot"] = bridgeRoot,
            ["saveRequested"] = false, ["nextAction"] = "inspect the original failure and explicitly adopt or close this exact game process" };
        File.WriteAllText(Path.Combine(s_artifactsDir, "handoff.json"), lease.ToJsonString(new() { WriteIndented = true }));
    }
}
