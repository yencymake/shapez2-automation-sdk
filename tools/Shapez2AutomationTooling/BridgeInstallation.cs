using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

internal static class BridgeInstallation
{
    private const string BridgeDirectory = "Shapez2AutomationBridge";
    private static string Hash(string path) { using var stream = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant(); }
    private static string Target(string persistent) => Path.Combine(Path.GetFullPath(persistent), "mods", BridgeDirectory, "Shapez2AutomationBridge.dll");
    private static string TargetManifest(string target) => Path.Combine(Path.GetDirectoryName(target)!, "manifest.json");
    private static bool SamePath(string? recorded, string expected) => !string.IsNullOrWhiteSpace(recorded) &&
        string.Equals(Path.GetFullPath(recorded), Path.GetFullPath(expected), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    private static bool GameOwnerRunning() => Process.GetProcessesByName("shapez 2").Any();
    private static IDisposable Lock(string target)
    {
        string path = Path.Combine(Path.GetDirectoryName(target)!, ".bridge-install.lock");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException error) { throw new InvalidOperationException("bridge installation or restoration is already active", error); }
    }
    private static void Save(JsonObject proof, string path) => AtomicFilePublication.WriteTextAtomic(path, proof.ToJsonString(new() { WriteIndented = true }));

    internal static int Install(string repository, string[] args)
    {
        string Value(string key) { int i = Array.IndexOf(args, key); return i >= 0 && i + 1 < args.Length ? Path.GetFullPath(args[i + 1]) : throw new ArgumentException("required: " + key); }
        if (!args.Contains("--confirm-install")) throw new ArgumentException("--confirm-install required");
        string candidate = Value("--candidate"), output = Value("--artifacts");
        string persistent = Environment.GetEnvironmentVariable("SPZ2_PERSISTENT") ?? throw new ArgumentException("SPZ2_PERSISTENT required");
        return InstallCore(repository, candidate, output, persistent, GameOwnerRunning, null);
    }

    internal static int Restore(string[] args)
    {
        int i = Array.IndexOf(args, "--installation-run");
        if (i < 0 || i + 1 >= args.Length) throw new ArgumentException("required: --installation-run ABS_RUN_DIR");
        if (!args.Contains("--confirm-restore")) throw new ArgumentException("--confirm-restore required");
        string persistent = Environment.GetEnvironmentVariable("SPZ2_PERSISTENT") ?? throw new ArgumentException("SPZ2_PERSISTENT required");
        return RestoreCore(Path.GetFullPath(args[i + 1]), persistent, GameOwnerRunning, null);
    }

    internal static int InstallCore(string repository, string candidate, string output, string persistent, Func<bool> ownerRunning, Action<string>? afterPublish)
    {
        candidate = Path.GetFullPath(candidate); output = Path.GetFullPath(output);
        string sourceManifest = Path.Combine(repository, "src", "Shapez2AutomationBridge", "manifest.json");
        if (!File.Exists(candidate) || Directory.Exists(output)) throw new ArgumentException("existing candidate and fresh artifacts directory required");
        BridgeArtifactProfile.RequireProduction(candidate);
        string target = Target(persistent), manifestTarget = TargetManifest(target);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using IDisposable operationLock = Lock(target);
        if (ownerRunning()) throw new InvalidOperationException("close or hand off the game owner before replacing its installed bridge");
        if (!File.Exists(target) || !File.Exists(manifestTarget)) throw new FileNotFoundException("existing bridge installation required");
        ValidateManifest(File.ReadAllText(manifestTarget)); ValidateManifest(File.ReadAllText(sourceManifest));
        Directory.CreateDirectory(output);
        string backupDll = Path.Combine(output, "original-bridge.dll"), backupManifest = Path.Combine(output, "original-manifest.json"), candidateBackup = Path.Combine(output, "installed-bridge.dll"), candidateManifestBackup = Path.Combine(output, "candidate-manifest.json");
        File.Copy(target, backupDll); File.Copy(manifestTarget, backupManifest); File.Copy(candidate, candidateBackup); File.Copy(sourceManifest, candidateManifestBackup);
        // Bind the proof and publication to the captured bytes, even if a build
        // replaces the source candidate after capture.
        BridgeArtifactProfile.RequireProduction(candidateBackup);
        ValidateManifest(File.ReadAllText(candidateManifestBackup)); ValidateManifest(File.ReadAllText(backupManifest));
        string candidateHash = Hash(candidateBackup), candidateManifestHash = Hash(candidateManifestBackup);
        var proof = new JsonObject { ["schemaVersion"] = 2, ["runId"] = Guid.NewGuid().ToString("N"), ["kind"] = "bridge-install",
            ["state"] = "prepared", ["owner_pid"] = Environment.ProcessId, ["candidate"] = candidate, ["candidateManifest"] = Path.GetFullPath(sourceManifest),
            ["candidateSha256"] = candidateHash, ["candidateManifestSha256"] = candidateManifestHash,
            ["candidateBackup"] = Path.GetFullPath(candidateBackup), ["candidateManifestBackup"] = Path.GetFullPath(candidateManifestBackup),
            ["previousSha256"] = Hash(backupDll), ["previousManifestSha256"] = Hash(backupManifest),
            ["installedTarget"] = Path.GetFullPath(target), ["backupDll"] = Path.GetFullPath(backupDll), ["backupManifest"] = Path.GetFullPath(backupManifest),
            ["gameRunning"] = false, ["saveRequested"] = false };
        string proofPath = Path.Combine(output, "installation.json"); Save(proof, proofPath);
        afterPublish?.Invoke("captured");
        string stagedDll = target + ".install-" + Guid.NewGuid().ToString("N"), stagedManifest = manifestTarget + ".install-" + Guid.NewGuid().ToString("N");
        bool dllPublished = false;
        try {
            File.Copy(candidateBackup, stagedDll); File.Copy(candidateManifestBackup, stagedManifest);
            if (Hash(stagedDll) != candidateHash || Hash(stagedManifest) != candidateManifestHash) throw new IOException("staged candidate pair hash mismatch");
            if (ownerRunning()) throw new InvalidOperationException("game started during installation preflight");
            if (Hash(target) != (string)proof["previousSha256"]! || Hash(manifestTarget) != (string)proof["previousManifestSha256"]!)
                throw new InvalidOperationException("installed bridge pair changed during installation staging");
            File.Move(stagedDll, target, true); dllPublished = true; afterPublish?.Invoke("dll");
            if (Hash(target) != candidateHash || Hash(manifestTarget) != (string)proof["previousManifestSha256"]!)
                throw new InvalidOperationException("installed bridge pair changed before manifest publication");
            File.Move(stagedManifest, manifestTarget, true); afterPublish?.Invoke("manifest");
            if (Hash(target) != candidateHash || Hash(manifestTarget) != candidateManifestHash) throw new IOException("installed artifact verification failed");
            proof["state"] = "installed"; Save(proof, proofPath); Console.WriteLine(proof.ToJsonString()); return 0;
        }
        catch (Exception error) {
            proof["error"] = error.ToString();
            bool rollbackOk = !ownerRunning();
            if (dllPublished && rollbackOk) {
                if (Hash(target) == candidateHash) File.Copy(backupDll, target, true); else rollbackOk = false;
            }
            if (rollbackOk && Hash(manifestTarget) == candidateManifestHash) File.Copy(backupManifest, manifestTarget, true);
            else if (Hash(manifestTarget) != Hash(backupManifest)) rollbackOk = false;
            proof["state"] = rollbackOk ? "failed-restored" : "rollback-blocked-foreign-change"; Save(proof, proofPath);
            throw;
        }
        finally { DeleteIfExists(stagedDll); DeleteIfExists(stagedManifest); }
    }

    internal static int RestoreCore(string runDirectory, string persistent, Func<bool> ownerRunning, Action<string>? afterPublish)
    {
        runDirectory = Path.GetFullPath(runDirectory);
        string proofPath = Path.Combine(runDirectory, "installation.json");
        JsonObject proof = JsonNode.Parse(File.ReadAllText(proofPath))?.AsObject() ?? throw new InvalidDataException("installation proof must be an object");
        if (proof["schemaVersion"]?.GetValue<int>() != 2 || proof["kind"]?.GetValue<string>() != "bridge-install" || string.IsNullOrWhiteSpace(proof["runId"]?.GetValue<string>()))
            throw new InvalidDataException("restore requires a complete captured installation proof (schemaVersion 2)");
        string target = Target(persistent), manifestTarget = TargetManifest(target);
        string backupDll = Path.Combine(runDirectory, "original-bridge.dll"), backupManifest = Path.Combine(runDirectory, "original-manifest.json");
        if (!SamePath(proof["installedTarget"]?.GetValue<string>(), target) ||
            !SamePath(proof["backupDll"]?.GetValue<string>(), backupDll) || !SamePath(proof["backupManifest"]?.GetValue<string>(), backupManifest))
            throw new InvalidDataException("installation proof target or canonical run-owned backup paths do not match");
        foreach (string path in new[] { backupDll, backupManifest, target, manifestTarget }) if (!File.Exists(path)) throw new FileNotFoundException("captured/current bridge pair is incomplete", path);
        string previousHash = proof["previousSha256"]?.GetValue<string>() ?? throw new InvalidDataException("installation proof lacks captured DLL hash");
        string previousManifestHash = proof["previousManifestSha256"]?.GetValue<string>() ?? throw new InvalidDataException("legacy installation proof lacks captured manifest hash and cannot be restored");
        string candidateHash = proof["candidateSha256"]?.GetValue<string>() ?? throw new InvalidDataException("installation proof lacks candidate DLL hash");
        string candidateManifestHash = proof["candidateManifestSha256"]?.GetValue<string>() ?? throw new InvalidDataException("installation proof lacks candidate manifest hash");
        string candidateManifestBackup = Path.Combine(runDirectory, "candidate-manifest.json");
        if (!SamePath(proof["candidateManifestBackup"]?.GetValue<string>(), candidateManifestBackup) || !File.Exists(candidateManifestBackup) || Hash(candidateManifestBackup) != candidateManifestHash)
            throw new InvalidDataException("captured candidate manifest backup missing or has hash mismatch");
        string candidateBackup = Path.Combine(runDirectory, "installed-bridge.dll");
        if (!SamePath(proof["candidateBackup"]?.GetValue<string>(), candidateBackup) || !File.Exists(candidateBackup) || Hash(candidateBackup) != candidateHash)
            throw new InvalidDataException("captured candidate DLL backup missing or has hash mismatch");
        if (Hash(backupDll) != previousHash || Hash(backupManifest) != previousManifestHash) throw new InvalidDataException("captured backup hash mismatch");
        ValidateManifest(File.ReadAllText(backupManifest)); ValidateManifest(File.ReadAllText(manifestTarget));
        using IDisposable operationLock = Lock(target);
        string state = proof["state"]?.GetValue<string>() ?? "";
        if (state is "restoring-dll-published" or "restoring-pair-published") {
            string dllNow = Hash(target), manifestNow = Hash(manifestTarget);
            if (dllNow != previousHash && dllNow != candidateHash || manifestNow != previousManifestHash && manifestNow != candidateManifestHash)
                throw new InvalidOperationException("interrupted restore has an unknown current pair; recovery refused without mutation");
            if (ownerRunning()) throw new InvalidOperationException("game owner is active; interrupted restoration recovery refused");
            if (dllNow == previousHash) File.Copy(candidateBackup, target, true);
            if (manifestNow == previousManifestHash) File.Copy(candidateManifestBackup, manifestTarget, true);
            if (Hash(target) != candidateHash || Hash(manifestTarget) != candidateManifestHash) throw new IOException("interrupted restore rollback could not reestablish the candidate pair");
            proof["state"] = "installed"; proof["lastRestoreAttempt"] = "recovered-to-candidate"; Save(proof, proofPath); state = "installed";
        }
        if (state == "restored") {
            if (Hash(target) != previousHash || Hash(manifestTarget) != previousManifestHash) throw new InvalidOperationException("idempotent restore blocked: current pair differs from recorded restored baseline");
            Console.WriteLine(proof.ToJsonString()); return 0;
        }
        if (state != "installed") throw new InvalidOperationException("restore requires installation state=installed");
        if (Hash(target) != candidateHash || Hash(manifestTarget) != candidateManifestHash) throw new InvalidOperationException("current installed pair changed since this run; restore refused");
        if (ownerRunning()) throw new InvalidOperationException("game owner is active; bridge restoration refused");
        string stagedDll = target + ".restore-" + Guid.NewGuid().ToString("N"), stagedManifest = manifestTarget + ".restore-" + Guid.NewGuid().ToString("N");
        bool dllPublished = false;
        try {
            File.Copy(backupDll, stagedDll); File.Copy(backupManifest, stagedManifest);
            if (Hash(stagedDll) != previousHash || Hash(stagedManifest) != previousManifestHash) throw new IOException("staged captured pair hash mismatch");
            if (ownerRunning()) throw new InvalidOperationException("game owner started during restoration preflight");
            if (Hash(target) != candidateHash || Hash(manifestTarget) != candidateManifestHash)
                throw new InvalidOperationException("installed pair changed during restoration staging");
            File.Move(stagedDll, target, true); dllPublished = true; proof["state"] = "restoring-dll-published"; Save(proof, proofPath); afterPublish?.Invoke("dll");
            if (Hash(target) != previousHash || Hash(manifestTarget) != candidateManifestHash)
                throw new InvalidOperationException("current pair changed before manifest restoration");
            File.Move(stagedManifest, manifestTarget, true); proof["state"] = "restoring-pair-published"; Save(proof, proofPath); afterPublish?.Invoke("manifest");
            if (Hash(target) != previousHash || Hash(manifestTarget) != previousManifestHash) throw new IOException("restored pair verification failed");
            proof["state"] = "restored"; proof["restoredUtc"] = DateTimeOffset.UtcNow.ToString("O"); Save(proof, proofPath);
            Console.WriteLine(proof.ToJsonString()); return 0;
        }
        catch (Exception error) {
            proof["restoreError"] = error.ToString();
            bool rollbackOk = !ownerRunning();
            if (dllPublished && rollbackOk) {
                if (Hash(target) == previousHash) File.Copy(candidateBackup, target, true);
                else rollbackOk = false;
            }
            if (rollbackOk) {
                if (Hash(manifestTarget) == previousManifestHash) {
                    File.Copy(candidateManifestBackup, manifestTarget, true);
                } else if (Hash(manifestTarget) != candidateManifestHash) rollbackOk = false;
            }
            proof["state"] = rollbackOk ? "installed" : "restore-partial-blocked";
            if (rollbackOk) proof["lastRestoreAttempt"] = "rolled-back";
            Save(proof, proofPath); throw;
        }
        finally { DeleteIfExists(stagedDll); DeleteIfExists(stagedManifest); }
    }

    private static void ValidateManifest(string json)
    {
        JsonObject metadata = JsonNode.Parse(json)?.AsObject() ?? throw new InvalidDataException("bridge manifest must be a JSON object");
        if (metadata["Name"]?.GetValue<string>() != "local.Shapez2AutomationBridge" || metadata["AffectsSaveGames"]?.GetValue<bool>() != false)
            throw new InvalidDataException("unexpected bridge manifest identity or save semantics");
    }
    private static void DeleteIfExists(string path) { if (File.Exists(path)) File.Delete(path); }
}
