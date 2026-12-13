using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Shapez2Automation.Sdk.Tests;

internal static class BridgeInstallationFixtures
{
    private sealed record Pair(string Persistent, string Run, string Target, string Manifest, string Candidate, string CandidateManifest, string PreviousHash, string PreviousManifestHash, string CandidateHash, string CandidateManifestHash);
    private static string Hash(string path) { using var stream = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant(); }
    private static bool HasQuotaHook(string path)
    {
        using var stream = File.OpenRead(path); using var pe = new PEReader(stream); var reader = pe.GetMetadataReader();
        return reader.TypeDefinitions.Any(handle => reader.GetString(reader.GetTypeDefinition(handle).Name) == "NativeGeneratorQuotaHooks");
    }
    private static Pair Setup(string root, string scope, string production, string fixture)
    {
        string persistent = Path.Combine(scope, "persistent"), mods = Path.Combine(persistent, "mods", "Shapez2AutomationBridge");
        Directory.CreateDirectory(mods);
        string target = Path.Combine(mods, "Shapez2AutomationBridge.dll"), manifest = Path.Combine(mods, "manifest.json");
        File.Copy(fixture, target); File.Copy(Path.Combine(root, "src", "Shapez2AutomationBridge", "manifest.json"), manifest);
        string run = Path.Combine(scope, "installation-run");
        BridgeInstallation.InstallCore(root, production, run, persistent, () => false, null);
        return new Pair(persistent, run, target, manifest, production, Path.Combine(root, "src", "Shapez2AutomationBridge", "manifest.json"), Hash(fixture), Hash(Path.Combine(root, "src", "Shapez2AutomationBridge", "manifest.json")), Hash(production), Hash(Path.Combine(root, "src", "Shapez2AutomationBridge", "manifest.json")));
    }
    private static void Need(bool condition, string message, ref int assertions) { assertions++; if (!condition) throw new InvalidOperationException(message); }
    private static void Reject(Action action, string message, ref int assertions)
    {
        assertions++;
        try { action(); } catch { return; }
        throw new InvalidOperationException("expected rejection: " + message);
    }
    private static JsonObject Proof(string run) => JsonNode.Parse(File.ReadAllText(Path.Combine(run, "installation.json")))!.AsObject();
    private static void NoStageFiles(string target, ref int assertions)
    {
        assertions++;
        string directory = Path.GetDirectoryName(target)!;
        if (Directory.EnumerateFiles(directory).Any(path => Path.GetFileName(path).Contains(".install-") || Path.GetFileName(path).Contains(".restore-")))
            throw new InvalidOperationException("staged installation files remain");
    }

    internal static int Verify(string root)
    {
        string production = BridgeBuildPaths.CandidateDll(root);
        string fixture = Path.Combine(root, "artifacts", "build-fixture", "Shapez2AutomationBridge", "Shapez2AutomationBridge.dll");
        if (!File.Exists(production) || !File.Exists(fixture)) throw new FileNotFoundException("production and fixture bridge assemblies must be built before installation fixtures");
        if (HasQuotaHook(production) || !HasQuotaHook(fixture)) throw new InvalidOperationException("fixture baseline must include NativeGeneratorQuotaHooks and candidate must be production-only");
        string scope = Path.Combine(root, "artifacts", "bridge-installation-fixtures", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(scope);
        bool passed = false;
        try
        {
        int assertions = 0;
        VerifyCapturedSources(root, Path.Combine(scope, "captured-source-race"), production, fixture, ref assertions);
        if (OperatingSystem.IsWindows()) {
            Pair caseVariant = Setup(root, Path.Combine(scope, "path-case"), production, fixture);
            BridgeInstallation.RestoreCore(caseVariant.Run.ToUpperInvariant(), caseVariant.Persistent.ToUpperInvariant(), () => false, null);
            Need(Hash(caseVariant.Target) == caseVariant.PreviousHash, "Windows path case changed captured restore identity", ref assertions);
        }

        Pair good = Setup(root, Path.Combine(scope, "restore"), production, fixture);
        Need(Hash(good.Target) == good.CandidateHash && Hash(good.Manifest) == good.CandidateManifestHash, "production candidate pair was not installed", ref assertions);
        Need(Proof(good.Run)["schemaVersion"]?.GetValue<int>() == 2 && Proof(good.Run)["previousManifestSha256"]?.GetValue<string>() == good.PreviousManifestHash, "captured install proof lacks v2 pair hashes", ref assertions);
        BridgeInstallation.RestoreCore(good.Run, good.Persistent, () => false, null);
        Need(Hash(good.Target) == good.PreviousHash && Hash(good.Manifest) == good.PreviousManifestHash && HasQuotaHook(good.Target), "restore did not reproduce quota-hook baseline bytes and manifest", ref assertions);
        BridgeInstallation.RestoreCore(good.Run, good.Persistent, () => false, null);
        Need(Proof(good.Run)["state"]?.GetValue<string>() == "restored", "repeat restore was not idempotent", ref assertions);
        NoStageFiles(good.Target, ref assertions);

        Pair tampered = Setup(root, Path.Combine(scope, "tampered-backup"), production, fixture);
        File.AppendAllText(Path.Combine(tampered.Run, "original-manifest.json"), " "); string tamperedCurrent = Hash(tampered.Target);
        Reject(() => BridgeInstallation.RestoreCore(tampered.Run, tampered.Persistent, () => false, null), "tampered backup", ref assertions);
        Need(Hash(tampered.Target) == tamperedCurrent, "tampered backup rejection mutated current bridge", ref assertions);

        Pair unknown = Setup(root, Path.Combine(scope, "unknown-backup"), production, fixture);
        JsonObject unknownProof = Proof(unknown.Run); unknownProof["backupDll"] = Path.Combine(scope, "somewhere-else.dll"); File.WriteAllText(Path.Combine(unknown.Run, "installation.json"), unknownProof.ToJsonString());
        string unknownCurrent = Hash(unknown.Target);
        Reject(() => BridgeInstallation.RestoreCore(unknown.Run, unknown.Persistent, () => false, null), "unknown backup path", ref assertions);
        Need(Hash(unknown.Target) == unknownCurrent, "unknown backup rejection mutated current bridge", ref assertions);

        Pair changed = Setup(root, Path.Combine(scope, "changed-current"), production, fixture);
        File.WriteAllText(changed.Target, "foreign current replacement"); string changedHash = Hash(changed.Target);
        Reject(() => BridgeInstallation.RestoreCore(changed.Run, changed.Persistent, () => false, null), "foreign current replacement", ref assertions);
        Need(Hash(changed.Target) == changedHash, "foreign replacement was overwritten", ref assertions);

        Pair game = Setup(root, Path.Combine(scope, "active-owner"), production, fixture);
        string gameHash = Hash(game.Target);
        Reject(() => BridgeInstallation.RestoreCore(game.Run, game.Persistent, () => true, null), "active game owner", ref assertions);
        Need(Hash(game.Target) == gameHash, "active-owner refusal mutated target", ref assertions);

        Pair locked = Setup(root, Path.Combine(scope, "concurrent"), production, fixture);
        string lockPath = Path.Combine(Path.GetDirectoryName(locked.Target)!, ".bridge-install.lock");
        using (var heldLock = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)) {
            string lockedHash = Hash(locked.Target);
            Reject(() => BridgeInstallation.RestoreCore(locked.Run, locked.Persistent, () => false, null), "concurrent installation lock", ref assertions);
            Need(Hash(locked.Target) == lockedHash, "concurrency refusal mutated target", ref assertions);
        }

        Pair rollback = Setup(root, Path.Combine(scope, "rollback"), production, fixture);
        Reject(() => BridgeInstallation.RestoreCore(rollback.Run, rollback.Persistent, () => false, phase => { if (phase == "manifest") throw new IOException("injected second publication failure"); }), "injected pair publication failure", ref assertions);
        Need(Hash(rollback.Target) == rollback.CandidateHash && Hash(rollback.Manifest) == rollback.CandidateManifestHash && Proof(rollback.Run)["state"]?.GetValue<string>() == "installed", "failed pair publish did not roll back owned changes", ref assertions);
        NoStageFiles(rollback.Target, ref assertions);
        BridgeInstallation.RestoreCore(rollback.Run, rollback.Persistent, () => false, null);
        Need(Hash(rollback.Target) == rollback.PreviousHash && Hash(rollback.Manifest) == rollback.PreviousManifestHash, "restoration could not retry after pair rollback", ref assertions);

        Pair interrupted = Setup(root, Path.Combine(scope, "interrupted-publish"), production, fixture);
        JsonObject interruptedProof = Proof(interrupted.Run); interruptedProof["state"] = "restoring-dll-published"; File.WriteAllText(Path.Combine(interrupted.Run, "installation.json"), interruptedProof.ToJsonString());
        File.Copy(Path.Combine(interrupted.Run, "original-bridge.dll"), interrupted.Target, true);
        BridgeInstallation.RestoreCore(interrupted.Run, interrupted.Persistent, () => false, null);
        Need(Hash(interrupted.Target) == interrupted.PreviousHash && Hash(interrupted.Manifest) == interrupted.PreviousManifestHash && Proof(interrupted.Run)["state"]?.GetValue<string>() == "restored", "interrupted owned pair publication did not recover and finish", ref assertions);

        Pair legacy = Setup(root, Path.Combine(scope, "legacy"), production, fixture);
        JsonObject legacyProof = Proof(legacy.Run); legacyProof["schemaVersion"] = 1; legacyProof.Remove("previousManifestSha256"); File.WriteAllText(Path.Combine(legacy.Run, "installation.json"), legacyProof.ToJsonString());
        Reject(() => BridgeInstallation.RestoreCore(legacy.Run, legacy.Persistent, () => false, null), "legacy missing manifest hash", ref assertions);

        Console.WriteLine($"PASS isolated bridge installation/restoration fixtures: {assertions} assertions");
        passed = true;
        return 0;
        }
        finally
        {
            if (passed && Directory.Exists(scope)) Directory.Delete(scope, recursive: true);
        }
    }

    private static void VerifyCapturedSources(string root, string scope, string production, string fixture, ref int assertions)
    {
        string repository = Path.Combine(scope, "repository"), persistent = Path.Combine(scope, "persistent");
        string sourceManifest = Path.Combine(repository, "src", "Shapez2AutomationBridge", "manifest.json");
        string target = Path.Combine(persistent, "mods", "Shapez2AutomationBridge", "Shapez2AutomationBridge.dll");
        string targetManifest = Path.Combine(Path.GetDirectoryName(target)!, "manifest.json");
        Directory.CreateDirectory(Path.GetDirectoryName(sourceManifest)!); Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(Path.Combine(root, "src", "Shapez2AutomationBridge", "manifest.json"), sourceManifest);
        File.Copy(fixture, target); File.Copy(sourceManifest, targetManifest);
        string candidate = Path.Combine(scope, "candidate.dll"), run = Path.Combine(scope, "installation-run");
        File.Copy(production, candidate);
        string originalHash = Hash(target), expectedCandidate = Hash(candidate), expectedManifest = Hash(sourceManifest);
        BridgeInstallation.InstallCore(repository, candidate, run, persistent, () => false, phase => {
            if (phase != "captured") return;
            File.Copy(fixture, candidate, true); // A concurrent build replaces the source after immutable capture.
            File.WriteAllText(sourceManifest, "source manifest changed after capture");
        });
        Need(Hash(target) == expectedCandidate && Hash(targetManifest) == expectedManifest, "installation reread mutable sources after capture", ref assertions);
        Need(Hash(Path.Combine(run, "installed-bridge.dll")) == expectedCandidate && Hash(Path.Combine(run, "candidate-manifest.json")) == expectedManifest,
            "captured candidate proof did not bind the exact published pair", ref assertions);
        BridgeInstallation.RestoreCore(run, persistent, () => false, null);
        Need(Hash(target) == originalHash && Hash(targetManifest) == expectedManifest, "restore depended on modified source candidate/manifest", ref assertions);
        NoStageFiles(target, ref assertions);
    }
}
