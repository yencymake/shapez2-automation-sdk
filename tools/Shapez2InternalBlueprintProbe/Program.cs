using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

// Test observer only: reads the OS sequence number without opening the clipboard.
// Production copy/paste has no dependency on this observer.
internal static class Program
{
    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    private static int Main(string[] args)
    {
        string? artifacts = null;
        string? bridge = null;
        string? cli = null;
        uint baseline = 0;
        bool needsCancel = false;
        string outcome = "E2E_BLOCKED";
        string failure = "";
        uint[] sourceIds = [];
        int expectedBuildings = 0;
        int commandIndex = 0;
        bool tokenOnly = false;
        try
        {
            Require(OperatingSystem.IsWindows(), "Clipboard observer requires Windows.");
            string Value(string key)
            {
                int index = Array.IndexOf(args, key);
                if (index < 0 || index + 1 >= args.Length) throw new ArgumentException("Missing probe option: " + key);
                return args[index + 1];
            }
            artifacts = Path.GetFullPath(Value("--artifacts-dir"));
            bridge = Path.GetFullPath(Value("--bridge-root"));
            int owner = int.Parse(Value("--game-pid"));
            Require(!Process.GetProcessById(owner).HasExited, "Game owner must be running.");
            DirectoryInfo? repo = new(AppContext.BaseDirectory);
            while (repo != null && !Directory.Exists(Path.Combine(repo.FullName, "src", "Shapez2Automation.Cli"))) repo = repo.Parent;
            Require(repo != null, "Repository was not found.");
            cli = Shapez2Automation.Shapez2AutomationPaths.ResolveBuiltAssembly(Path.Combine(repo!.FullName, "src", "Shapez2Automation.Cli"), "shapez2-automation.dll");
            Require(File.Exists(cli), "CLI must be built before the pilot.");
            Directory.CreateDirectory(artifacts);
            string casePath = Path.Combine(artifacts, "pilot-case.json");
            if (File.Exists(casePath))
            {
                using var requestedCase = JsonDocument.Parse(File.ReadAllText(casePath));
                string name = requestedCase.RootElement.GetProperty("case").GetString()!;
                Require(name == "token-rejection", "Unknown explicitly requested pilot case.");
                tokenOnly = true;
            }
            File.WriteAllText(Path.Combine(artifacts, "pilot-manifest.json"), JsonSerializer.Serialize(new
            { purpose = "native internal blueprint preview pilot", game_owner_pid = owner, observer_pid = Environment.ProcessId,
                map_writes = false, save_requested = false, resources = new[] { "native selection", "native blueprint preview", "command logs" } }));

            Run("next-step").Dispose();
            using (var status = Run("status"))
            {
                var data = status.RootElement.GetProperty("data");
                Require(data.GetProperty("bridgeProcessId").GetInt32() == owner, "Bridge process differs from the tracked game owner.");
                Require(data.GetProperty("targetTestSaveLoaded").GetBoolean() && data.GetProperty("writeCommandsAllowed").GetBoolean(), "Fresh fixed-save write gates are required.");
                Require(!data.GetProperty("placement").GetProperty("hasActivePlacer").GetBoolean(), "Pilot requires an idle placer.");
            }
            using (var capabilities = Run("capabilities"))
            {
                string raw = capabilities.RootElement.GetRawText();
                Require(raw.Contains("copy_selection", StringComparison.Ordinal) && raw.Contains("paste_selection", StringComparison.Ordinal), "Fresh bridge does not expose the canonical commands.");
                foreach (string removed in new[] { "copy_selection_internal", "paste_selection_internal", "copy_selection_clipboard", "paste_clipboard" })
                    Require(!raw.Contains(removed, StringComparison.Ordinal), "Fresh bridge still exposes a duplicate copy/paste command: " + removed);
            }
            using (var islands = Run("list-islands", "--limit", "500"))
            {
                var candidates = islands.RootElement.GetProperty("data").GetProperty("items").EnumerateArray()
                    .Where(item => item.GetProperty("definition").GetString()!.StartsWith("Foundation_", StringComparison.Ordinal) &&
                        item.GetProperty("buildings").GetInt32() > 0).Take(2).ToArray();
                Require(candidates.Length == 2, "Pilot needs two existing populated Foundation platforms; fixture/observer precondition absent.");
                sourceIds = candidates.Select(item => item.GetProperty("id").GetUInt32()).ToArray();
                expectedBuildings = candidates.Sum(item => item.GetProperty("buildings").GetInt32());
            }
            baseline = GetClipboardSequenceNumber();
            Require(baseline != 0, "Clipboard sequence observer is unavailable.");
            string ids = string.Join(",", sourceIds);
            Run("select-islands", "--island-ids", ids, "--allow-write").Dispose();
            string firstToken;
            needsCancel = true;
            using (var copied = Run("copy-selection", "--allow-write"))
                firstToken = CheckPreview(copied);
            CheckSequence();
            Cancel();
            foreach (int iteration in tokenOnly ? Array.Empty<int>() : new[] { 1, 2 })
            {
                needsCancel = true;
                using (var pasted = Run("paste-selection", "--token", firstToken, "--allow-write"))
                    Require(CheckPreview(pasted) == firstToken, "Paste changed the token.");
                CheckSequence();
                Cancel();
            }
            Run("select-islands", "--island-ids", ids, "--allow-write").Dispose();
            needsCancel = true;
            using (var replacement = Run("copy-selection", "--allow-write"))
                Require(CheckPreview(replacement) != firstToken, "New copy did not replace the token.");
            Cancel();
            using (var stale = RunExpectedFailure("paste-selection", "--token", firstToken, "--allow-write"))
                Require(stale.RootElement.GetProperty("message").GetString()!.Contains("token", StringComparison.OrdinalIgnoreCase), "Stale token was rejected for an unrelated reason.");
            CheckSequence();
            using (var finalStatus = Run("status"))
                Require(!finalStatus.RootElement.GetProperty("data").GetProperty("placement").GetProperty("hasActivePlacer").GetBoolean(), "Final placer was not released.");
            outcome = tokenOnly ? "LIVE_TOKEN_REJECTION_PASSED" : "LIVE_PREVIEW_PASSED";

            string CheckPreview(JsonDocument response)
            {
                JsonElement data = response.RootElement.GetProperty("data");
                Require(data.GetProperty("islandCount").GetInt32() == 2 && data.GetProperty("buildingCount").GetInt32() == expectedBuildings, "Copied group counts changed.");
                Require(data.GetProperty("placementControllerActive").GetBoolean() && data.GetProperty("autoCopySettingRestored").GetBoolean() &&
                    !data.GetProperty("systemClipboardAccessed").GetBoolean(), "Native preview/scope diagnostics did not pass.");
                return data.GetProperty("blueprintToken").GetString()!;
            }
        }
        catch (Exception error)
        {
            failure = error.ToString();
        }
        finally
        {
            if (needsCancel && artifacts != null && bridge != null && cli != null)
            {
                try { Cancel(); }
                catch (Exception cleanup) { failure += "\nCLEANUP_FAILED: " + cleanup; outcome = "E2E_BLOCKED"; }
            }
            if (artifacts != null)
            {
                uint finalSequence = OperatingSystem.IsWindows() ? GetClipboardSequenceNumber() : 0;
                if (outcome.StartsWith("LIVE_", StringComparison.Ordinal) && finalSequence != baseline)
                { outcome = "E2E_BLOCKED"; failure = "Clipboard changed at the observation boundary."; }
                File.WriteAllText(Path.Combine(artifacts, "pilot-summary.json"), JsonSerializer.Serialize(new
                { outcome, failure, pilotCase = tokenOnly ? "token-rejection" : "full-preview", sourceIds, expectedBuildings, clipboardSequenceBefore = baseline, clipboardSequenceAfter = finalSequence,
                    placementVerified = false, cleanupRequired = needsCancel, commandCount = commandIndex }, new JsonSerializerOptions { WriteIndented = true }));
            }
        }
        Console.WriteLine(outcome);
        if (failure.Length > 0) Console.Error.WriteLine(failure);
        return outcome.StartsWith("LIVE_", StringComparison.Ordinal) ? 0 : 1;

        void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        void CheckSequence() { Require(GetClipboardSequenceNumber() == baseline, "Clipboard sequence changed during the pilot; invariance is inconclusive."); }
        void Cancel()
        {
            Run("stop-blueprint", "--allow-write").Dispose();
            using var status = Run("status");
            Require(!status.RootElement.GetProperty("data").GetProperty("placement").GetProperty("hasActivePlacer").GetBoolean(), "Cancel left an active placer.");
            needsCancel = false;
        }
        JsonDocument Run(params string[] command) => Invoke(command, false);
        JsonDocument RunExpectedFailure(params string[] command) => Invoke(command, true);
        JsonDocument Invoke(string[] command, bool expectedFailure)
        {
            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(cli!)!, CreateNoWindow = true };
            foreach (string value in new[] { cli!, "--root", bridge!, "--timeout", "10" }.Concat(command)) start.ArgumentList.Add(value);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("CLI did not start.");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(15000))
            {
                process.Kill(entireProcessTree: true);
                Require(process.WaitForExit(5000), "CLI owner did not exit after timeout.");
                throw new TimeoutException("CLI command exceeded its deadline.");
            }
            string raw = stdout.GetAwaiter().GetResult();
            string errors = stderr.GetAwaiter().GetResult();
            string label = (++commandIndex).ToString("D2") + "-" + command[0];
            File.WriteAllText(Path.Combine(artifacts!, label + ".json"), raw);
            File.WriteAllText(Path.Combine(artifacts!, label + ".stderr.log"), errors);
            File.WriteAllText(Path.Combine(artifacts!, label + ".process.json"), JsonSerializer.Serialize(new
            { owner_pid = process.Id, wrapper_pid = Environment.ProcessId, termination_source = "child-exit", exit_code = process.ExitCode }));
            var document = JsonDocument.Parse(raw);
            bool ok = document.RootElement.GetProperty("ok").GetBoolean();
            if (!ProbeResponseExpectation.Matches(process.ExitCode, ok, expectedFailure))
            {
                document.Dispose();
                throw new InvalidOperationException("Unexpected CLI result for " + command[0] + ": " + raw + errors);
            }
            return document;
        }
    }
}
