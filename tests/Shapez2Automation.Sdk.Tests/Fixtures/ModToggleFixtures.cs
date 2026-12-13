using System.Text;
using System.Text.Json.Nodes;
using Shapez2Automation;
using Shapez2AutomationModGate;

namespace Shapez2Automation.Sdk.Tests;

/// <summary>Offline fixtures for mod listing, local toggling, snapshot/restore, state probing and game launch argument handling.</summary>
internal static class ModToggleFixtures
{
    private static int assertions;

    public static int Verify(string root)
    {
        assertions = 0;
        string scope = Path.Combine(root, "artifacts", "mod-toggle-fixtures", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scope);
        VerifyCatalog(Path.Combine(scope, "catalog"));
        VerifySnapshotRestore(Path.Combine(scope, "restore"));
        VerifyStateProbe(Path.Combine(scope, "probe"));
        VerifyLaunchArguments();
        VerifyModGatePolicy(Path.Combine(scope, "mod-gate"));
        Directory.Delete(scope, true);
        Console.WriteLine($"PASS mod listing, toggle, snapshot/restore, state probe and launch argument fixtures: {assertions} assertions");
        return 0;
    }

    private static void Need(bool condition, string message)
    {
        assertions++;
        if (!condition) throw new InvalidOperationException("mod fixture failed: " + message);
    }

    private static string RejectedCode(Action action)
    {
        assertions++;
        try { action(); }
        catch (ModOperationException error) { return error.Code; }
        throw new InvalidOperationException("mod fixture failed: expected a refused mod operation");
    }

    private static void Reject<T>(Action action, string message) where T : Exception
    {
        assertions++;
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException("mod fixture failed: expected rejection: " + message);
    }

    private static string Manifest(string name, string version, string? title = null, params string[] dependencies) =>
        "{\n\t// game manifests tolerate comments and trailing commas\n\t\"Name\": \"" + name + "\",\n\t\"Version\": \"" + version + "\",\n" +
        (title == null ? "" : "\t\"Title\": \"" + title + "\",\n") +
        "\t\"Dependencies\": [" + string.Join(",", dependencies.Select(id => "{\"ModId\": \"" + id + "\", \"Version\": \"*\"},")) + "],\n}";

    private static void WriteMod(string directory, string manifest, bool bom = false)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "manifest.json"), manifest, new UTF8Encoding(bom));
        File.WriteAllText(Path.Combine(directory, "Mod.dll"), "binary " + Path.GetFileName(directory));
    }

    private static (string Persistent, string Workshop) Layout(string scope)
    {
        string persistent = Path.Combine(scope, "persistent"), workshop = Path.Combine(scope, "workshop", "2162800");
        WriteMod(Path.Combine(persistent, "mods", "Alpha"), Manifest("local.Alpha", "1.0.0", "Alpha Mod", "steam:111"));
        WriteMod(Path.Combine(persistent, "mods", "Beta"), Manifest("local.Beta", "2.0.0", "Beta Mod", "local.Alpha"), bom: true);
        WriteMod(Path.Combine(persistent, "disabled-mods", "Gamma"), Manifest("local.Gamma", "3.0.0", "Gamma Mod"));
        WriteMod(Path.Combine(workshop, "111"), Manifest("tobspr.Base", "1.2.0", "Base Workshop"));
        Directory.CreateDirectory(Path.Combine(workshop, "333"));
        Directory.CreateDirectory(Path.Combine(workshop, "444"));
        File.WriteAllText(Path.Combine(workshop, "444", "manifest.json"), "{ not json");
        return (persistent, workshop);
    }

    private static GameModCatalog Catalog(string persistent, string workshop, bool gameRunning = false) =>
        new(new GameModLocations(persistent, new[] { workshop }), () => gameRunning);

    private static void VerifyCatalog(string scope)
    {
        (string persistent, string workshop) = Layout(scope);
        GameModCatalog catalog = Catalog(persistent, workshop);
        ModListResult listing = catalog.List();
        ModEntry Find(string id) => listing.Mods.Single(mod => mod.Id == id);
        Need(listing.Mods.Count == 4, "expected 3 local + 1 workshop mod, found " + listing.Mods.Count);
        Need(Find("local:Alpha").State == ModEnabledState.Enabled && Find("local:Gamma").State == ModEnabledState.Disabled, "local states");
        Need(Find("local:Beta").Name == "local.Beta" && Find("local:Beta").Dependencies.Single().ModId == "local.Alpha", "BOM manifest with comments and trailing commas was not parsed");
        Need(Find("steam:111").State == ModEnabledState.Unknown && Find("steam:111").StateReason != null, "workshop state must be unknown with a reason");
        Need(listing.Warnings.Any(w => w.Contains("manifest.json is missing")), "missing manifest warning");
        Need(listing.Warnings.Any(w => w.Contains("manifest.json could not be read")), "invalid manifest warning");
        Need(listing.ToJson()["workshopStateNote"] != null, "list JSON must state that workshop state is unknown");

        Need(GameModCatalog.Resolve(listing.Mods, "local:alpha").Id == "local:Alpha", "resolve by id is case-insensitive");
        Need(GameModCatalog.Resolve(listing.Mods, "local.Beta").Id == "local:Beta", "resolve by manifest Name");
        Need(GameModCatalog.Resolve(listing.Mods, "Gamma Mod").Id == "local:Gamma", "resolve by Title");
        Need(RejectedCode(() => GameModCatalog.Resolve(listing.Mods, "missing")) == "mod-not-found", "unknown selector");

        Need(RejectedCode(() => catalog.Disable("Alpha", allowWrite: false)) == "write-not-allowed", "write requires explicit allow");
        Need(RejectedCode(() => Catalog(persistent, workshop, gameRunning: true).Disable("Alpha", allowWrite: true)) == "game-running", "running game blocks toggling");
        Need(Directory.Exists(Path.Combine(persistent, "mods", "Alpha")), "refused operations must not move folders");
        Need(RejectedCode(() => catalog.Disable("steam:111", allowWrite: true)) == "workshop-enable-state-location-unverified", "workshop toggle must be refused");

        string alphaHash = Find("local:Alpha").ManifestSha256;
        ModToggleResult disabled = catalog.Disable("Alpha", allowWrite: true);
        Need(disabled.Changed && disabled.CurrentState == ModEnabledState.Disabled && disabled.Mod.ManifestSha256 == alphaHash, "disable moves and keeps manifest bytes");
        Need(!Directory.Exists(Path.Combine(persistent, "mods", "Alpha")) && File.Exists(Path.Combine(persistent, "disabled-mods", "Alpha", "Mod.dll")), "disable moved the whole folder");
        Need(disabled.Warnings.Any(w => w.Contains("local:Beta") && w.Contains("depends on local:Alpha")), "disable warns about enabled dependents");
        Need(!catalog.Disable("Alpha", allowWrite: true).Changed, "disabling a disabled mod is a no-op");
        ModToggleResult enabled = catalog.Enable("Alpha", allowWrite: true);
        Need(enabled.Changed && enabled.Warnings.Count == 0, "enable moves back without warnings when dependencies exist");
        Need(Directory.Exists(Path.Combine(persistent, "mods", "Alpha")), "enable restored the folder");

        File.WriteAllText(Path.Combine(persistent, "mods", "Gamma"), "a file occupying the destination");
        Need(RejectedCode(() => catalog.Enable("Gamma", allowWrite: true)) == "destination-exists", "existing destination is never overwritten");
        Need(File.ReadAllText(Path.Combine(persistent, "mods", "Gamma")) == "a file occupying the destination" && Directory.Exists(Path.Combine(persistent, "disabled-mods", "Gamma")), "blocked enable left both sides untouched");
        File.Delete(Path.Combine(persistent, "mods", "Gamma"));

        string lockPath = Path.Combine(persistent, ".shapez2-automation-mods.lock");
        using (new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose))
            Need(RejectedCode(() => catalog.Disable("Alpha", allowWrite: true)) == "mods-operation-active", "concurrent toggle is refused");
        Need(!File.Exists(lockPath), "lock file must not remain after operations");

        ModEntry duplicate = Find("local:Beta");
        WriteMod(Path.Combine(persistent, "disabled-mods", "Beta"), Manifest("local.Beta", "9.9.9"));
        Need(RejectedCode(() => catalog.Disable(duplicate.Id, allowWrite: true)) == "mod-ambiguous", "same folder in both directories is ambiguous");
        Directory.Delete(Path.Combine(persistent, "disabled-mods", "Beta"), true);
    }

    private static void VerifySnapshotRestore(string scope)
    {
        (string persistent, string workshop) = Layout(scope);
        GameModCatalog catalog = Catalog(persistent, workshop);
        string snapshot = Path.Combine(scope, "run", "mods-snapshot.json");
        ModSnapshotResult captured = catalog.CreateSnapshot(snapshot);
        Need(captured.LocalModCount == 3 && captured.WorkshopModCount == 1, "snapshot counts");
        Need(RejectedCode(() => catalog.CreateSnapshot(snapshot)) == "snapshot-exists", "snapshot is never overwritten");
        Reject<ArgumentException>(() => catalog.CreateSnapshot("relative-snapshot.json"), "relative snapshot path");

        catalog.Disable("Alpha", allowWrite: true);
        catalog.Enable("Gamma", allowWrite: true);
        WriteMod(Path.Combine(persistent, "mods", "NewcomerAfterSnapshot"), Manifest("local.Newcomer", "1.0.0"));
        Need(RejectedCode(() => catalog.Restore(snapshot, allowWrite: false)) == "write-not-allowed", "restore requires explicit allow");
        Need(RejectedCode(() => Catalog(persistent, workshop, gameRunning: true).Restore(snapshot, allowWrite: true)) == "game-running", "restore refused while the game runs");
        Need(RejectedCode(() => new GameModCatalog(new GameModLocations(Path.Combine(scope, "other"), new[] { workshop }), () => false).Restore(snapshot, allowWrite: true)) == "snapshot-directory-mismatch", "snapshot bound to its data directory");

        ModRestoreResult restored = catalog.Restore(snapshot, allowWrite: true);
        Need(restored.FullyRestored && restored.Items.Count(item => item.Outcome == "restored") == 2 && restored.Items.Any(item => item.Id == "steam:111" && item.Outcome == "unmanaged-workshop"), "restore result");
        Need(Directory.Exists(Path.Combine(persistent, "mods", "Alpha")) && Directory.Exists(Path.Combine(persistent, "disabled-mods", "Gamma")), "restored folders");
        Need(restored.UntrackedLocalModIds.SequenceEqual(new[] { "local:NewcomerAfterSnapshot" }) && Directory.Exists(Path.Combine(persistent, "mods", "NewcomerAfterSnapshot")), "unknown mods are reported and left alone");
        Need(JsonNode.Parse(File.ReadAllText(snapshot))!["state"]!.GetValue<string>() == "restored", "snapshot records the restore");
        Need(catalog.Restore(snapshot, allowWrite: true).Items.Where(item => item.Outcome != "unmanaged-workshop").All(item => item.Outcome == "unchanged"), "restore is idempotent");

        // A modified mod is not the recorded identity: report it, restore everything else.
        catalog.Disable("Alpha", allowWrite: true);
        catalog.Enable("Gamma", allowWrite: true);
        File.WriteAllText(Path.Combine(persistent, "disabled-mods", "Alpha", "manifest.json"), Manifest("local.Alpha", "1.0.1"));
        ModRestoreResult partial = catalog.Restore(snapshot, allowWrite: true);
        Need(!partial.FullyRestored && partial.Items.Single(item => item.Id == "local:Alpha").Outcome == "manifest-changed" && Directory.Exists(Path.Combine(persistent, "disabled-mods", "Alpha")), "changed identity is skipped, not moved");
        Need(partial.Items.Single(item => item.Id == "local:Gamma").Outcome == "restored", "other mods are still restored");
        Need(JsonNode.Parse(File.ReadAllText(snapshot))!["state"]!.GetValue<string>() == "restore-incomplete", "snapshot records the incomplete restore");

        // Blocked destination: all-or-nothing preflight leaves every mod where it was.
        File.WriteAllText(Path.Combine(persistent, "disabled-mods", "Alpha", "manifest.json"), Manifest("local.Alpha", "1.0.0", "Alpha Mod", "steam:111"));
        catalog.Enable("Gamma", allowWrite: true);
        Directory.Move(Path.Combine(persistent, "mods", "Beta"), Path.Combine(persistent, "disabled-mods", "Beta"));
        File.WriteAllText(Path.Combine(persistent, "mods", "Beta"), "blocker");
        Need(RejectedCode(() => catalog.Restore(snapshot, allowWrite: true)) == "destination-exists", "blocked restore is refused");
        Need(Directory.Exists(Path.Combine(persistent, "mods", "Gamma")) && !Directory.Exists(Path.Combine(persistent, "mods", "Alpha")), "blocked restore moved nothing");
    }

    private static void VerifyStateProbe(string scope)
    {
        string persistent = Path.Combine(scope, "persistent");
        Directory.CreateDirectory(Path.Combine(persistent, "Local"));
        File.WriteAllText(Path.Combine(persistent, "settings.json"), "{\"mods\":{\"enabled\":[\"a\"]},\"volume\":1}");
        File.WriteAllText(Path.Combine(persistent, "Player.log"), "log 1");
        File.WriteAllText(Path.Combine(persistent, "Local", "Display.json"), "{\"fullscreen\":true}");
        string capture = Path.Combine(scope, "run", "capture.json");
        Need(ModStateProbe.Capture(persistent, capture)["fileCount"]!.GetValue<int>() == 2, "capture covers data files and excludes logs");
        Need(RejectedCode(() => ModStateProbe.Capture(persistent, capture)) == "capture-exists", "capture is never overwritten");

        File.WriteAllText(Path.Combine(persistent, "settings.json"), "{\"mods\":{\"enabled\":[\"a\",\"b\"]},\"volume\":1}");
        File.WriteAllText(Path.Combine(persistent, "Player.log"), "log 2");
        File.WriteAllText(Path.Combine(persistent, "NewState.json"), "{}");
        JsonObject diff = ModStateProbe.Compare(persistent, capture);
        Need(diff["addedFiles"]!.AsArray().Single()!.GetValue<string>() == "NewState.json" && diff["removedFiles"]!.AsArray().Count == 0, "added file reported");
        JsonObject changed = diff["changedFiles"]!.AsArray().Single()!.AsObject();
        Need(changed["path"]!.GetValue<string>() == "settings.json" && changed["leafChanges"]!.AsArray().Single()!["path"]!.GetValue<string>() == "$.mods.enabled[1]", "only the changed leaf is reported and logs are ignored");
    }

    private static void VerifyLaunchArguments()
    {
        Need(GameLaunchArguments.Validate(null).Length == 0 && GameLaunchArguments.Validate(new[] { "-flag", "--other=1", "-x y" }).SequenceEqual(new[] { "-flag", "--other=1", "-x y" }), "valid arguments pass through in order");
        Reject<ArgumentException>(() => GameLaunchArguments.Validate(new[] { "" }), "empty argument");
        Reject<ArgumentException>(() => GameLaunchArguments.Validate(new[] { "a\nb" }), "control character");
        Reject<ArgumentException>(() => GameLaunchArguments.Validate(Enumerable.Repeat("-x", GameLaunchArguments.MaxCount + 1)), "too many arguments");
        Need(GameLaunchArguments.QuoteForWindowsCommandLine("-plain") == "-plain", "plain argument is not quoted");
        Need(GameLaunchArguments.QuoteForWindowsCommandLine("a b") == "\"a b\"", "space is quoted");
        Need(GameLaunchArguments.QuoteForWindowsCommandLine("a\"b") == "\"a\\\"b\"", "quote is escaped");
        Need(GameLaunchArguments.QuoteForWindowsCommandLine("a b\\") == "\"a b\\\\\"", "trailing backslash is doubled before the closing quote");
        Need(GameLaunchArguments.QuoteForWindowsCommandLine("") == "\"\"", "empty argument stays addressable");
    }

    private static void VerifyModGatePolicy(string scope)
    {
        HashSet<string> fromFile = ModGatePolicy.BuildDisabledSet(
            new[]
            {
                "# comment line",
                "   ",
                "steam:900001",
                "local:ExtraOne, 999999 ; Sample Workshop Mod"
            },
            null);
        Need(ModGatePolicy.IsDisabled(fromFile, "steam:900001", "900001", "Sample Workshop Mod"), "workshop mod disabled by file");
        Need(ModGatePolicy.IsDisabled(fromFile, "local:ExtraOne", "ExtraOne", "Extra"), "local mod disabled by file");
        Need(ModGatePolicy.IsDisabled(fromFile, "steam:999999", "999999", "Other"), "raw workshop id in file matches");
        Need(!ModGatePolicy.IsDisabled(fromFile, "local:SampleLocalMod", "SampleLocalMod", "Sample Local Mod"), "unlisted mod stays enabled");

        HashSet<string> overridden = ModGatePolicy.BuildDisabledSet(
            new[] { "steam:900001", "local:Alpha" },
            new[]
            {
                "--spz2-enable-mod=900001",
                "--spz2-disable-mod", "local:Beta,local:Shapez2AutomationModGate,steam:3542712030"
            });
        Need(!ModGatePolicy.IsDisabled(overridden, "steam:900001", "900001", "Other"), "--spz2-enable-mod overrides file entry even without prefix");
        Need(ModGatePolicy.IsDisabled(overridden, "local:Alpha", "Alpha", "Alpha"), "other file entry stays disabled");
        Need(ModGatePolicy.IsDisabled(overridden, "local:Beta", "Beta", "Beta"), "--spz2-disable-mod adds space-separated target");
        Need(!ModGatePolicy.IsDisabled(overridden, "local:Shapez2AutomationModGate", "Shapez2AutomationModGate", "Shapez 2 Automation Mod Gate"), "gate mod itself cannot be disabled");
        Need(!ModGatePolicy.IsDisabled(overridden, "steam:3542712030", "3542712030", "MonoMod.RuntimeDetour"), "MonoMod.RuntimeDetour dependency cannot be disabled");

        Need(ModGatePolicy.BuildCanonicalId("SteamModId", "900001") == "steam:900001", "canonical steam mod id");
        Need(ModGatePolicy.BuildCanonicalId("LocalModId", "SampleLocalMod") == "local:SampleLocalMod", "canonical local mod id");

        Need(ModGatePolicy.IsProtectedMod("local:Shapez2AutomationModGate", "Shapez2AutomationModGate", "Shapez2AutomationModGate"), "gate mod protected");
        Need(ModGatePolicy.IsProtectedMod("steam:3542712030", "3542712030", "MonoMod.RuntimeDetour"), "MonoMod dependency protected");
        Need(!ModGatePolicy.IsProtectedMod("steam:900001", "900001", "样例工坊模组"), "normal workshop mod not protected");
        Need(!ModGatePolicy.IsProtectedMod("local:SampleLocalMod", "SampleLocalMod", "SampleLocalMod"), "normal local mod not protected");

        string[] seedLines =
        {
            "# header keep",
            "900001, local:Alpha ; 样例工坊模组",
            "steam:999999"
        };
        string[] reenabled = ModGatePolicy.UpdateDisabledFileLines(
            seedLines, "steam:900001", "900001", "样例工坊模组", shouldDisable: false);
        Need(reenabled.Contains("# header keep"), "comments preserved");
        Need(!ModGatePolicy.IsDisabled(ModGatePolicy.BuildDisabledSet(reenabled, null), "steam:900001", "900001", "样例工坊模组"), "re-enabled mod and all aliases removed");
        Need(ModGatePolicy.IsDisabled(ModGatePolicy.BuildDisabledSet(reenabled, null), "local:Alpha", "Alpha", "Alpha"), "unrelated mod in comma list kept");
        Need(ModGatePolicy.IsDisabled(ModGatePolicy.BuildDisabledSet(reenabled, null), "steam:999999", "999999", "Other"), "other line kept");

        string[] redisabled = ModGatePolicy.UpdateDisabledFileLines(
            reenabled, "steam:900001", "900001", "样例工坊模组", shouldDisable: true);
        Need(ModGatePolicy.IsDisabled(ModGatePolicy.BuildDisabledSet(redisabled, null), "steam:900001", "900001", "样例工坊模组"), "re-disabled mod added back canonically");

        string[] protectedAttempt = ModGatePolicy.UpdateDisabledFileLines(
            Array.Empty<string>(), "steam:3542712030", "3542712030", "MonoMod.RuntimeDetour", shouldDisable: true);
        Need(ModGatePolicy.BuildDisabledSet(protectedAttempt, null).Count == 0, "protected mod never written as disabled");
        Need(protectedAttempt.Any(l => l.StartsWith("#", StringComparison.Ordinal)), "empty file gets header comment");

        Directory.CreateDirectory(scope);
        string atomicPath = Path.Combine(scope, "disabled-mods.txt");
        ModGatePolicy.WriteDisabledFileAtomically(atomicPath, redisabled);
        ModGatePolicy.WriteDisabledFileAtomically(atomicPath, reenabled);
        Need(File.Exists(atomicPath) && !File.Exists(atomicPath + ".tmp"), "atomic write leaves config without .tmp");
        Need(!ModGatePolicy.IsDisabled(ModGatePolicy.BuildDisabledSet(File.ReadAllLines(atomicPath), null), "steam:900001", "900001", "样例工坊模组"), "roundtrip atomic read reflects re-enabled state");

        Need(ModGateLocalization.ResolveLanguage("en-US") == ModGateLanguage.English, "English locale maps to English");
        Need(ModGateLocalization.ResolveLanguage("ja-JP") == ModGateLanguage.English, "unsupported locale falls back to English");
        Need(ModGateLocalization.ResolveLanguage(string.Empty) == ModGateLanguage.English, "empty locale falls back to English");
        Need(ModGateLocalization.ResolveLanguage("zh-CN") == ModGateLanguage.SimplifiedChinese, "zh-CN maps to Simplified Chinese");
        Need(ModGateLocalization.ResolveLanguage("zh-Hans") == ModGateLanguage.SimplifiedChinese, "zh-Hans maps to Simplified Chinese");
        Need(ModGateLocalization.ResolveLanguage("zh-TW") == ModGateLanguage.TraditionalChinese, "zh-TW maps to Traditional Chinese");
        Need(ModGateLocalization.ResolveLanguage("zh-Hant") == ModGateLanguage.TraditionalChinese, "zh-Hant maps to Traditional Chinese");
        Need(ModGateLocalization.FormatModTitle("Demo", true, true, true, ModGateLanguage.SimplifiedChinese) == "Demo", "protected mod omits suffix");
        Need(ModGateLocalization.FormatModTitle("Demo", false, false, true, ModGateLanguage.English) == "Demo [Disable on restart]", "English pending disable suffix");
        Need(ModGateLocalization.FormatModTitle("Demo", false, true, true, ModGateLanguage.English) == "Demo [Disabled]", "English disabled suffix");
        Need(ModGateLocalization.FormatModTitle("Demo", false, true, false, ModGateLanguage.English) == "Demo [Enable on restart]", "English pending enable suffix");
        Need(ModGateLocalization.FormatModTitle("Demo", false, false, true, ModGateLanguage.SimplifiedChinese) == "Demo [下次重启后禁用]", "zh-CN pending disable suffix");
        Need(ModGateLocalization.FormatModTitle("Demo", false, true, true, ModGateLanguage.TraditionalChinese) == "Demo [已停用]", "zh-TW disabled suffix");
        Need(ModGateLocalization.FormatFallbackToggleLabel(true, false, false, ModGateLanguage.English) == "Core", "English fallback protected label");
        Need(ModGateLocalization.FormatFallbackToggleLabel(false, false, false, ModGateLanguage.SimplifiedChinese) == "已启用", "zh-CN fallback enabled label");
        Need(ModGateLocalization.FormatFallbackToggleLabel(false, true, true, ModGateLanguage.TraditionalChinese) == "已停用", "zh-TW fallback disabled label");
    }
}
