using System.Diagnostics;
using Newtonsoft.Json.Linq;

internal static class ManualBlueprintReference
{
    // Operator-confirmed one-click native reference: 120 seconds, within the explicit 180-second probe budget.
    private const int ManualReferenceSeconds = 120;
    internal static JObject Capture(NativeCommandClient client, string output, uint source, int x, int y, Action<uint> own)
    {
        JObject Data(string op, Dictionary<string, string> fields) => (JObject)client.Send(op, fields)["data"];
        string origin = x + "," + y + ",0";
        int undoBefore = (int)Data("player_action_history_snapshot", new())["undoStackCount"];
        Data("focus_island", new() { ["islandId"] = source.ToString(), ["viewPreset"] = "interstellar" });
        Data("focus_chunk", new() { ["x"] = x.ToString(), ["y"] = y.ToString(), ["z"] = "0" });
        Data("coordinate_overlay", new() { ["enabled"] = "true", ["maxLabels"] = "32" });
        Data("start_island_blueprint_preview", new() { ["islandId"] = source.ToString(), ["allowWrite"] = "true" });
        string screenshot = Path.Combine(output, "manual-reference.png");
        Data("capture_screenshot", new() { ["path"] = screenshot, ["superSize"] = "1" });
        string marker = Path.Combine(output, "manual-ready.json"), temporary = marker + ".tmp";
        File.WriteAllText(temporary, new JObject { ["state"] = "awaiting-native-ui-placement", ["targetX"] = x, ["targetY"] = y, ["screenshot"] = screenshot,
            ["instructions"] = "Place the current one-platform preview once at the centered chunk " + x + "," + y + "; do not save. Automation observes placement and stops the preview.", ["deadlineUtc"] = DateTime.UtcNow.AddSeconds(ManualReferenceSeconds).ToString("O") }.ToString());
        File.Move(temporary, marker);
        var clock = Stopwatch.StartNew();
        uint id;
        while (true) {
            JObject lookup = Data("island_origin_lookup", new() { ["origins"] = origin });
            var row = lookup["origins"][0];
            if ((int)row["matchCount"] == 1) { id = (uint)row["matches"][0]["id"]; own(id); break; }
            if ((int)row["matchCount"] != 0 || clock.Elapsed.TotalSeconds >= ManualReferenceSeconds) throw new InvalidOperationException("manual reference not observed at the declared target; see manual-ready.json");
        }
        Data("stop_blueprint", new() { ["allowWrite"] = "true" });
        JObject snapshot = Data("island_batch_snapshot", new() { ["islandIds"] = id.ToString(), ["coordinateSpace"] = "island-local" });
        if ((int)Data("player_action_history_snapshot", new())["undoStackCount"] != undoBefore + 1) throw new InvalidOperationException("manual reference did not create exactly one player undo action");
        var reference = new JObject { ["nativeUiReference"] = snapshot, ["undoStackBefore"] = undoBefore, ["observedIslandId"] = id, ["nativeUiObserved"] = true };
        File.WriteAllText(Path.Combine(output, "manual-reference.json"), reference.ToString());
        Data("undo_player_action", new() { ["allowWrite"] = "true" });
        clock.Restart();
        while (true) {
            if ((int)Data("island_origin_lookup", new() { ["origins"] = origin })["origins"][0]["matchCount"] == 0) break;
            if (clock.ElapsedMilliseconds > 10000) throw new InvalidOperationException("manual reference undo was not observed");
        }
        reference["undoRestoredTarget"] = true;
        File.WriteAllText(Path.Combine(output, "manual-reference.json"), reference.ToString());
        return reference;
    }

    internal static JToken Normalize(JObject snapshot)
    {
        var result = new JArray();
        foreach (var row in snapshot["items"]) {
            var island = (JObject)row["island"].DeepClone(); island.Remove("id");
            result.Add(new JObject { ["island"] = island, ["layout"] = row["layout"].DeepClone() });
        }
        return result;
    }

    internal static JObject Reuse(NativeCommandClient client, string output, string sourceDirectory, uint source)
    {
        sourceDirectory = Path.GetFullPath(sourceDirectory);
        JObject previous = JObject.Parse(File.ReadAllText(Path.Combine(sourceDirectory, "run-manifest.json")));
        JObject current = JObject.Parse(File.ReadAllText(Path.Combine(output, "run-manifest.json")));
        if ((string)previous["candidateSha256"] != (string)current["candidateSha256"]) throw new InvalidOperationException("manual reference belongs to a different native bridge candidate");
        if (!JToken.DeepEquals(JObject.Parse(File.ReadAllText(Path.Combine(sourceDirectory, "save-files-before.json"))), JObject.Parse(File.ReadAllText(Path.Combine(output, "save-files-before.json"))))) throw new InvalidOperationException("manual reference save baseline differs");
        JObject reference = JObject.Parse(File.ReadAllText(Path.Combine(sourceDirectory, "manual-reference.json")));
        if ((bool?)reference["nativeUiObserved"] != true || (bool?)reference["undoRestoredTarget"] != true) throw new InvalidOperationException("manual UI reference was not accepted and restored");
        JObject fresh = (JObject)client.Send("island_batch_snapshot", new() { ["islandIds"] = source.ToString(), ["coordinateSpace"] = "island-local" })["data"];
        JToken recorded = reference["nativeUiReference"]["items"][0], recreated = fresh["items"][0];
        if ((string)recorded["localLayoutSha256"] != (string)recreated["localLayoutSha256"] || (string)recorded["island"]["definition"] != (string)recreated["island"]["definition"] || (string)recorded["island"]["rotation"] != (string)recreated["island"]["rotation"])
            throw new InvalidOperationException("recreated native source differs from the recorded UI reference");
        reference["referenceUndoStackBefore"] = reference["undoStackBefore"]?.DeepClone();
        reference["undoStackBefore"] = client.Send("player_action_history_snapshot", new())["data"]["undoStackCount"]?.DeepClone();
        reference["reusedFrom"] = sourceDirectory;
        reference["nativeCandidateMatched"] = true; reference["saveBaselineMatched"] = true; reference["nativeSourceLayoutMatched"] = true;
        File.WriteAllText(Path.Combine(output, "manual-reference.json"), reference.ToString());
        return reference;
    }

    internal static int WaitMarker(string marker, int seconds)
    {
        marker = Path.GetFullPath(marker);
        string parent = Path.GetDirectoryName(marker);
        while (!Directory.Exists(parent)) parent = Directory.GetParent(parent)?.FullName ?? throw new DirectoryNotFoundException(marker);
        using var watcher = new FileSystemWatcher(parent, Path.GetFileName(marker)) { IncludeSubdirectories = true, EnableRaisingEvents = true };
        var clock = Stopwatch.StartNew();
        while (!File.Exists(marker)) {
            int remaining = seconds * 1000 - (int)clock.ElapsedMilliseconds;
            if (remaining <= 0) throw new TimeoutException("marker not published before readiness deadline");
            watcher.WaitForChanged(WatcherChangeTypes.Created | WatcherChangeTypes.Renamed, remaining);
        }
        Console.WriteLine(File.ReadAllText(marker));
        return 0;
    }
}
