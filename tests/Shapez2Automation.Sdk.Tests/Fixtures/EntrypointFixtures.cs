using System.Diagnostics;

namespace Shapez2Automation.Sdk.Tests;

internal static class EntrypointFixtures
{
    public static int Verify(string root)
    {
        string project = Path.Combine(root, "src", "Shapez2Automation.Cli", "Shapez2Automation.Cli.csproj");
        string scope = Path.Combine(root, "artifacts", "entrypoint-fixtures", Guid.NewGuid().ToString("N"));
        string isolatedRoot = Path.Combine(scope, "bridge");
        Directory.CreateDirectory(scope);
        int assertions = 0;
        bool passed = false;
        try
        {
        Check(["--help"], 0, "usage:");
        Check(["version", "--help"], 0, "usage:");
        Check(["session-prepare", "--help"], 0, "[--launch]");
        Check(["session-prepare", "--help"], 0, "--game-arg VALUE");
        Check(["session-prepare", "--help"], 0, "[--skip-main-menu]");
        string modData = Path.Combine(scope, "mods-data"), modWorkshop = Path.Combine(scope, "mods-workshop");
        Check(["mods-list", "--help"], 0, "[--data-dir VALUE]");
        Check(["mods-list", "--data-dir", modData, "--workshop-dir", modWorkshop], 0, "\"workshopStateNote\"");
        Check(["--strict-exit-code", "mods-disable", "--data-dir", modData, "--mod", "Anything"], 3, "write-not-allowed");
        Check(["mods-enable", "--data-dir", modData, "--allow-write"], 2, "--mod is required");
        Check(["mods-list", "--data-dir", modData, "--allow-write"], 2, "Unknown option for mods-list");
        Check(["--strict-exit-code", "mods-locate-state", "--action", "capture", "--data-dir", modData, "--file", Path.Combine(scope, "capture.json")], 3, "data-directory-missing");
        CheckRunner(["session-ready", "-KeepGameOpen", "-GameArg"], 1, "missing value for -GameArg");
        CheckRunner(["session-ready", "-KeepGameOpen", "-LaunchMode", "Foreground", "-GameArg", "-x"], 1, "requires a game-launching mode with Background launch");
        CheckRunner(["dry-run", "-GameArg", "-x"], 1, "requires a game-launching mode with Background launch");
        CheckRunner(["session-ready", "-KeepGameOpen", "-LaunchMode", "Foreground", "-SkipMainMenu"], 1, "requires a game-launching mode with Background launch");
        CheckRunner(["dry-run", "-SkipMainMenu"], 1, "requires a game-launching mode with Background launch");
        Check(["session-close", "--help"], 0, "[--handoff]");
        Check(["--root", isolatedRoot, "session-status", "--run-dir", Path.Combine(isolatedRoot, "missing-session"), "--acceptance-token", "x"], 2, "Unknown option for session-status");
        Check(["version", "--definitely-unknown"], 2, "Unknown option:");
        Check(["capabilities", "--limit"], 2, "requires a value");
        Check(["version", "--strict-exit-code"], 0, "\"ok\": true");
        Check(["--root", isolatedRoot, "session-status", "--run-dir", Path.Combine(isolatedRoot, "missing-session")], 0, "\"ok\": false");
        Check(["--root", isolatedRoot, "--strict-exit-code", "session-status", "--run-dir", Path.Combine(isolatedRoot, "missing-session")], 3, "\"ok\": false");
        Check(["--root", isolatedRoot, "--strict-exit-code", "operation-status", "--kind", "command", "--operation-id", "missing-command"], 5, "unknown");
        File.WriteAllText(Path.Combine(scope, "proof.json"), System.Text.Json.JsonSerializer.Serialize(new { passed = true, assertions, bridgeRoot = isolatedRoot }));
        Console.WriteLine($"PASS local CLI help and result modes: {assertions} assertions");
        passed = true;
        return 0;
        }
        finally
        {
            if (passed && Directory.Exists(scope)) Directory.Delete(scope, recursive: true);
        }

        void CheckRunner(string[] arguments, int exitCode, string outputFragment)
        {
            string runner = Path.Combine(root, "tools", "Shapez2AutomationRunner", "Shapez2AutomationRunner.csproj");
            string log = Path.Combine(scope, (++assertions).ToString("D2") + ".runner.log");
            int actual = LoggedProcess.Run(root, log, 60, "dotnet", new[] { "run", "--no-build", "--project", runner, "--" }.Concat(arguments));
            if (actual != exitCode || !File.ReadAllText(log).Contains(outputFragment, StringComparison.Ordinal))
                throw new InvalidOperationException($"Runner fixture returned {actual}, expected {exitCode}; see {log}");
        }

        void Check(string[] arguments, int exitCode, string outputFragment)
        {
            string log = Path.Combine(scope, (++assertions).ToString("D2") + ".log");
            int actual = LoggedProcess.Run(root, log, 30, "dotnet", new[] { "run", "--no-build", "--project", project, "--" }.Concat(arguments));
            if (actual != exitCode || !File.ReadAllText(log).Contains(outputFragment, StringComparison.Ordinal))
                throw new InvalidOperationException($"CLI fixture returned {actual}, expected {exitCode}; see {log}");
        }
    }
}
