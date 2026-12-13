using System.Diagnostics;
using System.Text.Json;

namespace Shapez2AutomationRunner;

internal partial class Program
{
    // Caller owns feature semantics. Runner owns the bounded child and always
    // reaches its existing game cleanup after either success or failure.
    // Projects must be built before launch; no build/install during a live run.
    private static void RunSessionProbe(string project, Process? game, string bridgeRoot, int maximumSeconds)
    {
        if (game == null || game.HasExited)
            throw new InvalidOperationException("Session probe requires a tracked running game owner.");
        string artifacts = Path.GetFullPath(s_artifactsDir ??
            throw new InvalidOperationException("Session probe requires an artifacts directory."));
        Directory.CreateDirectory(artifacts);
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(project)!, CreateNoWindow = true
        };
        foreach (string argument in new[] { "run", "--no-build", "--project", project, "--",
                     "--game-pid", game.Id.ToString(), "--bridge-root", bridgeRoot, "--artifacts-dir", artifacts })
            start.ArgumentList.Add(argument);
        using var child = Process.Start(start) ?? throw new InvalidOperationException("Session probe failed to start.");
        var stdout = child.StandardOutput.ReadToEndAsync();
        var stderr = child.StandardError.ReadToEndAsync();
        string termination = "child-exit";
        bool completed = false;
        try
        {
            // Bound by both the probe contract and the enclosing live budget.
            TimeSpan remaining = (s_liveDeadlineUtc ?? throw new InvalidOperationException("Live deadline unavailable.")) - DateTime.UtcNow;
            int milliseconds = (int)Math.Min(ScaleTimeout(maximumSeconds) * 1000, Math.Max(0, remaining.TotalMilliseconds));
            completed = child.WaitForExit(milliseconds);
            if (!completed)
            {
                termination = "runner-probe-deadline";
                child.Kill(entireProcessTree: true);
                if (!child.WaitForExit(5000)) throw new InvalidOperationException("Session probe owner did not exit after termination.");
            }
        }
        finally
        {
            File.WriteAllText(Path.Combine(artifacts, "session-probe.stdout.log"), stdout.GetAwaiter().GetResult());
            File.WriteAllText(Path.Combine(artifacts, "session-probe.stderr.log"), stderr.GetAwaiter().GetResult());
            File.WriteAllText(Path.Combine(artifacts, "session-probe-process.json"), JsonSerializer.Serialize(new
            {
                project, owner_pid = child.Id, game_owner_pid = game.Id, completed,
                termination_source = termination, exit_code = child.HasExited ? child.ExitCode : (int?)null
            }));
        }
        if (!completed || child.ExitCode != 0)
            throw new InvalidOperationException($"Session probe failed: completed={completed}, exit={child.ExitCode}; see {artifacts}.");
    }
}
