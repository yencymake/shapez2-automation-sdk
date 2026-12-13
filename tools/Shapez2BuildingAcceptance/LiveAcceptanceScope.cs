using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;

internal static class LiveAcceptanceScope
{
    internal static int Run(string output, string candidate, string offline, bool diagnosisOnly = false, bool batchOnly = false, bool usabilityOnly = false, string uiReference = null, bool followupsOnly = false, string externalProbeProject = null)
    {
        output = Path.GetFullPath(output); candidate = Path.GetFullPath(candidate); offline = batchOnly || usabilityOnly || followupsOnly ? null : Path.GetFullPath(offline);
        if (Directory.Exists(output)) throw new ArgumentException("fresh run directory required");
        string repo = Directory.GetCurrentDirectory();
        string persistent = Environment.GetEnvironmentVariable("SPZ2_PERSISTENT") ?? throw new ArgumentException("SPZ2_PERSISTENT required");
        string profile = Path.Combine(persistent, "Shapez2AutomationBridge", "test-save.txt");
        if (!File.Exists(profile) || string.IsNullOrWhiteSpace(File.ReadAllText(profile))) throw new InvalidOperationException("existing exact fixed-save profile required");
        if (Process.GetProcessesByName("shapez 2").Any()) throw new InvalidOperationException("existing game owner must be handed off before this isolated launch");
        Directory.CreateDirectory(output);
        string installed = Path.Combine(persistent, "mods", "Shapez2AutomationBridge", "Shapez2AutomationBridge.dll");
        string saveRoot = Path.Combine(persistent, "savegames");
        string acceptanceRoot = Path.Combine(persistent, "Shapez2AutomationBridge", "acceptance");
        bool acceptanceRootExisted = Directory.Exists(acceptanceRoot);
        var acceptanceFilesBefore = acceptanceRootExisted ? HashFiles(acceptanceRoot) : new Dictionary<string, string>();
        var acceptanceDirectoriesBefore = acceptanceRootExisted ? Directory.GetDirectories(acceptanceRoot, "*", SearchOption.AllDirectories).ToHashSet(StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var baselineSaves = HashFiles(saveRoot);
        if (uiReference != null) {
            uiReference = Path.GetFullPath(uiReference);
            JObject referenceManifest = JObject.Parse(File.ReadAllText(Path.Combine(uiReference, "run-manifest.json")));
            JObject referenceUi = JObject.Parse(File.ReadAllText(Path.Combine(uiReference, "manual-reference.json")));
            if ((string)referenceManifest["candidateSha256"] != Hash(candidate) || (bool?)referenceUi["nativeUiObserved"] != true || (bool?)referenceUi["undoRestoredTarget"] != true)
                throw new InvalidOperationException("native candidate or accepted manual UI reference mismatch");
            if (!JToken.DeepEquals(JObject.FromObject(baselineSaves), JObject.Parse(File.ReadAllText(Path.Combine(uiReference, "save-files-before.json")))))
                throw new InvalidOperationException("UI reference save baseline mismatch before launch");
        }
        byte[] oldDll = File.ReadAllBytes(installed), oldProfile = File.ReadAllBytes(profile);
        File.WriteAllBytes(Path.Combine(output, "original-bridge.dll"), oldDll);
        File.WriteAllBytes(Path.Combine(output, "original-test-save.txt"), oldProfile);
        File.WriteAllText(Path.Combine(output, "save-files-before.json"), JObject.FromObject(baselineSaves).ToString());
        var manifest = new JObject { ["controllerPid"] = Environment.ProcessId, ["candidate"] = candidate, ["candidateSha256"] = Hash(candidate), ["installedTarget"] = installed, ["saveFiles"] = baselineSaves.Count, ["offline"] = offline, ["runnerEntry"] = "session-ready -SessionProbeProject -RequireTargetPrepareCompletion", ["saveRequested"] = false };
        string manifestPath = Path.Combine(output, "run-manifest.json"); File.WriteAllText(manifestPath, manifest.ToString());
        manifest["diagnosisOnly"] = diagnosisOnly;
        string previousDiagnosis = Environment.GetEnvironmentVariable("SPZ2_BUILDING_ACCEPTANCE_DIAGNOSE");
        string previousBatch = Environment.GetEnvironmentVariable("SPZ2_BUILDING_ACCEPTANCE_BATCH");
        string previousUsability = Environment.GetEnvironmentVariable("SPZ2_BUILDING_ACCEPTANCE_USABILITY");
        string previousReference = Environment.GetEnvironmentVariable("SPZ2_AUTOMATION_UI_REFERENCE");
        int result = 1;
        try {
            Environment.SetEnvironmentVariable("SPZ2_BUILDING_ACCEPTANCE_DIAGNOSE", diagnosisOnly ? "1" : null);
            Environment.SetEnvironmentVariable("SPZ2_BUILDING_ACCEPTANCE_BATCH", batchOnly ? "1" : null);
            Environment.SetEnvironmentVariable("SPZ2_BUILDING_ACCEPTANCE_USABILITY", usabilityOnly ? "1" : null);
            Environment.SetEnvironmentVariable("SPZ2_AUTOMATION_UI_REFERENCE", uiReference == null ? null : Path.GetFullPath(uiReference));
            manifest["uiReference"] = uiReference;
            manifest["usabilityOnly"] = usabilityOnly;
            manifest["batchOnly"] = batchOnly;
            if (batchOnly) SuggestionLiveChecks.Preflight(output);
            File.Copy(candidate, installed, true);
            string project = Path.Combine(repo, "tools", "Shapez2BuildingAcceptance", "Shapez2BuildingAcceptance.csproj");
            // Batch acceptance includes CLI matrix cleanup and the 48-building regression.
            // This local composition budget remains inside Runner's unchanged live deadline.
            var runnerArgs = new List<string> { "run", "--no-build", "--project", Path.Combine(repo, "tools", "Shapez2AutomationRunner"), "--", "session-ready", "-RequireTargetPrepareCompletion", "-SessionProbeProject", project, "-SessionProbeTimeoutSeconds", usabilityOnly || batchOnly ? "180" : "120", "-ArtifactsDir", output, "-StatusPath", Path.Combine(output, "runner-status.json") };
            string requestedLaunchMode = Environment.GetEnvironmentVariable("SPZ2_LAUNCH_MODE");
            if (!string.IsNullOrWhiteSpace(requestedLaunchMode)) { runnerArgs.Add("-LaunchMode"); runnerArgs.Add(requestedLaunchMode.Trim()); }
            result = followupsOnly ? FollowupSessionAcceptance.Run(repo, output, externalProbeProject) :
                LoggedProcess.Run(repo, Path.Combine(output, "runner.log"), 420, "dotnet", runnerArgs, preserveOnTimeout: true);
            manifest["runnerExit"] = result;
            if (result == 0 && followupsOnly) {
                var proof = JObject.Parse(File.ReadAllText(Path.Combine(output, "followup-live-proof.json")));
                var launch = JObject.Parse(File.ReadAllText(Path.Combine(output, "session-launch-proof.json")));
                if ((bool?)proof["passed"] != true || (bool?)proof["cleanupCompleted"] != true || (bool?)launch["passed"] != true)
                    throw new InvalidOperationException("followup public-session live proof incomplete");
                manifest["followupLiveAccepted"] = true;
                manifest["generic65LiveAccepted"] = true;
                manifest["sessionClientLiveAccepted"] = true;
                manifest["sessionEntry"] = "session-prepare --launch; session-close";
            }
            if (result == 0 && batchOnly) {
                var proof = JObject.Parse(File.ReadAllText(Path.Combine(output, "batch-proof.json")));
                if (!(bool)proof["passed"] || !(bool)proof["cleanupCompleted"]) throw new InvalidOperationException("batch live proof incomplete");
                manifest["batchLiveAccepted"] = true;
            }
            if (result == 0 && usabilityOnly) {
                var proof = JObject.Parse(File.ReadAllText(Path.Combine(output, "usability-live-proof.json")));
                if (!(bool)proof["passed"] || !(bool)proof["cleanupCompleted"]) throw new InvalidOperationException("usability live proof incomplete");
                manifest["usabilityLiveAccepted"] = true;
            }
            if (result == 0 && !diagnosisOnly && !batchOnly && !usabilityOnly && !followupsOnly) {
                foreach (string name in new[] { "map-proof.json", "quota-proof.json" }) {
                    var a = JObject.Parse(File.ReadAllText(Path.Combine(offline, name))); var b = JObject.Parse(File.ReadAllText(Path.Combine(output, name)));
                    if (!JToken.DeepEquals(a["checks"], b["checks"]) || (string)a["scenario"] != (string)b["scenario"]) throw new InvalidOperationException("offline/game scenario mismatch: " + name);
                    if (name == "map-proof.json" && (!JToken.DeepEquals(a["initialWipShape"], b["initialWipShape"]) || !JToken.DeepEquals(a["initialWipProgressRaw"], b["initialWipProgressRaw"]))) throw new InvalidOperationException("offline/game WIP mismatch");
                }
                manifest["pairedComparisonAccepted"] = true;
            }
            return result;
        }
        finally {
            Environment.SetEnvironmentVariable("SPZ2_BUILDING_ACCEPTANCE_DIAGNOSE", previousDiagnosis);
            Environment.SetEnvironmentVariable("SPZ2_BUILDING_ACCEPTANCE_BATCH", previousBatch);
            Environment.SetEnvironmentVariable("SPZ2_BUILDING_ACCEPTANCE_USABILITY", previousUsability);
            Environment.SetEnvironmentVariable("SPZ2_AUTOMATION_UI_REFERENCE", previousReference);
            for (int wait = 0; wait < 30 && Process.GetProcessesByName("shapez 2").Any(); wait++) Thread.Sleep(100);
            if (Process.GetProcessesByName("shapez 2").Any()) {
                manifest["restorationBlocked"] = "game still running; candidate retained until owner exits"; File.WriteAllText(manifestPath, manifest.ToString());
                throw new InvalidOperationException("canonical game owner not released; cannot restore loaded bridge DLL");
            }
            File.WriteAllBytes(installed, oldDll);
            bool profileUnchanged = File.ReadAllBytes(profile).SequenceEqual(oldProfile);
            var after = HashFiles(saveRoot);
            bool savesUnchanged = baselineSaves.Count == after.Count && baselineSaves.All(p => after.TryGetValue(p.Key, out string hash) && hash == p.Value);
            manifest["bridgeRestored"] = File.ReadAllBytes(installed).SequenceEqual(oldDll); manifest["profileUnchanged"] = profileUnchanged; manifest["saveFilesUnchanged"] = savesUnchanged;
            PreserveAndRemoveAcceptanceFiles(acceptanceRoot, output, acceptanceFilesBefore, acceptanceDirectoriesBefore, acceptanceRootExisted, manifest);
            File.WriteAllText(Path.Combine(output, "save-files-after.json"), JObject.FromObject(after).ToString());
            File.WriteAllText(manifestPath, manifest.ToString());
            if (!profileUnchanged || !savesUnchanged) throw new InvalidOperationException("test profile/save-file preservation failed");
        }
    }
    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
    private static Dictionary<string, string> HashFiles(string root) => Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal).ToDictionary(p => Path.GetRelativePath(root, p), Hash);

    private static void PreserveAndRemoveAcceptanceFiles(string root, string output, Dictionary<string, string> before, HashSet<string> directoriesBefore, bool rootExisted, JObject manifest)
    {
        var captured = new JArray();
        if (Directory.Exists(root)) {
            string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string CheckedPath(string path) {
                string resolved = Path.GetFullPath(path);
                if (!resolved.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("acceptance artifact escaped owned directory");
                return resolved;
            }
            var after = HashFiles(root);
            foreach (var entry in before) if (!after.TryGetValue(entry.Key, out string hash) || hash != entry.Value) throw new InvalidOperationException("pre-existing acceptance artifact changed: " + entry.Key);
            foreach (var entry in after.Where(p => !before.ContainsKey(p.Key))) {
                string source = CheckedPath(Path.Combine(root, entry.Key));
                string target = Path.Combine(output, "bridge-acceptance-artifacts", entry.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(target)); File.Copy(source, target, false);
                if (Hash(target) != entry.Value) throw new InvalidOperationException("acceptance artifact capture hash mismatch");
                File.Delete(source); captured.Add(new JObject { ["path"] = entry.Key, ["sha256"] = entry.Value, ["removedFromTransport"] = !File.Exists(source) });
            }
            foreach (string directory in Directory.GetDirectories(root, "*", SearchOption.AllDirectories).OrderByDescending(p => p.Length)) {
                if (!directoriesBefore.Contains(directory) && !Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(CheckedPath(directory), false);
            }
            if (!rootExisted && !Directory.EnumerateFileSystemEntries(root).Any()) Directory.Delete(root, false);
        }
        manifest["acceptanceArtifacts"] = captured;
        manifest["acceptanceArtifactsRestored"] = true;
    }
}
