using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Game.Core.Blueprint;
using Game.Core.Blueprint.Importer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private const int MaximumBlueprintCodeBytes = 8 * 1024 * 1024; // explicit request text limit, bytes

    private string InspectBlueprint(GameSessionOrchestrator session, string id, string op, IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        IAnnotatedBlueprint annotated = ReadNativeBlueprint(session, command, out string code, out int version, out BlueprintException diagnostic);
        return DescribeNativeBlueprint(session, id, op, annotated, code, version, diagnostic);
    }

    private IAnnotatedBlueprint ReadNativeBlueprint(GameSessionOrchestrator session, IReadOnlyDictionary<string, string> command, out string code, out int version, out BlueprintException diagnostic)
    {
        string path = GetString(command, "path", ""); code = GetString(command, "code", "");
        if ((path.Length == 0) == (code.Length == 0)) throw new ArgumentException("provide-exactly-one-blueprint-path-or-code");
        if (path.Length != 0) {
            path = Path.GetFullPath(path);
            if (!path.EndsWith(".spz2bp", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) throw new ArgumentException("blueprint-file-not-found-or-invalid-extension");
        if (new FileInfo(path).Length > MaximumBlueprintCodeBytes) throw BridgeCommandFailures.InvalidParameter("blueprint-input-exceeds-8-MiB");
            code = File.ReadAllText(path, Encoding.UTF8).Trim();
        }
        if (Encoding.UTF8.GetByteCount(code) > MaximumBlueprintCodeBytes) throw BridgeCommandFailures.InvalidParameter("blueprint-input-exceeds-8-MiB");
        if (!BlueprintRuntimeAuthority.TryResolve(session, out IBlueprintImporter importer, out _, out string error)) throw BridgeCommandFailures.NativeUnsupported(error);
        if (!importer.TryImport(code, out IAnnotatedBlueprint annotated, out version, out diagnostic) || annotated == null)
            throw BridgeCommandFailures.InvalidParameter("native-blueprint-import-failed:" + diagnostic?.GetType().Name);
        return annotated;
    }

    private string BlueprintStartPreview(GameSessionOrchestrator session, string id, string op, IReadOnlyDictionary<string, string> command)
    {
        RequireWriteAllowed(session, command);
        var runner = session.PlayerInteractionOrchestrator.EntityPlacementRunner;
        if (runner.TryGetCurrentPlacer(out _)) throw BridgeCommandFailures.NativeBusy("native-placer-busy; confirm-or-cancel-before-blueprint-place");
        IAnnotatedBlueprint annotated = ReadNativeBlueprint(session, command, out _, out _, out _);
        session.PlayerInteractionOrchestrator.BlueprintStarter.StartBlueprintPlacement(annotated, null);
        return BuildResponseJson(id, op, true, "native preview started; placement is not complete", "{\"previewStarted\":true,\"completed\":false}");
    }

    private string DescribeNativeBlueprint(GameSessionOrchestrator session, string id, string op, IAnnotatedBlueprint annotated, string code, int version, BlueprintException diagnostic)
    {
        var entries = new JArray();
        int buildingCount = 0;
        JArray Buildings(BuildingBlueprint blueprint) {
            var result = new JArray();
            if (blueprint == null) return result;
            foreach (var building in blueprint.Entries) {
                if (building.Definition == null) throw new InvalidOperationException("blueprint-building-definition-unresolved");
                result.Add(new JObject { ["definition"] = building.Definition.Id.ToString(), ["x"] = building.Tile_L.x, ["y"] = building.Tile_L.y, ["z"] = building.Tile_L.z,
                    ["rotation"] = building.Rotation.ToString(), ["configurationBytes"] = building.AdditionalConfigData?.Length ?? 0,
                    ["configurationBase64Sha256"] = building.AdditionalConfigData == null ? null : IslandBatchContract.Hash(Convert.ToBase64String(building.AdditionalConfigData)),
                    ["configurationDecodeStatus"] = "deferred-to-native-placement" });
                buildingCount++;
            }
            return result;
        }
        if (annotated.Blueprint is IslandBlueprint islands) foreach (var island in islands.Entries) {
            if (island.Definition == null) throw new InvalidOperationException("blueprint-island-definition-unresolved");
            entries.Add(new JObject { ["definition"] = island.Definition.Id.ToString(), ["x"] = island.Chunk_L.x, ["y"] = island.Chunk_L.y, ["z"] = island.Chunk_L.z,
                ["rotation"] = island.Rotation.ToString(), ["buildings"] = Buildings(island.BuildingBlueprint) });
        }
        else if (annotated.Blueprint is BuildingBlueprint buildings) entries.Add(new JObject { ["buildings"] = Buildings(buildings) });
        else throw new ArgumentException("blueprint-kind-not-supported:" + annotated.Blueprint.GetType().Name);
        var data = new JObject { ["blueprintType"] = annotated.Blueprint.GetType().Name, ["blueprintVersion"] = version,
            ["nativeImportAccepted"] = true, ["placementValidated"] = false, ["islandCount"] = annotated.Blueprint is IslandBlueprint ? entries.Count : 0,
            ["buildingCount"] = buildingCount, ["entries"] = entries, ["codeSha256"] = IslandBatchContract.Hash(code),
            ["importDiagnostic"] = diagnostic?.GetType().Name ?? "", ["controlPath"] = "read-only", ["previewStarted"] = false,
            ["bridgeInstanceId"] = bridgeInstanceId, ["savegameInternalUuid"] = session.Savegame.InternalUuid };
        return BuildResponseJson(id, op, true, "blueprint inspected using active native importer without preview", data.ToString(Formatting.None));
    }

    private void ValidateSessionBinding(GameSessionOrchestrator session, IReadOnlyDictionary<string, string> command)
    {
        if (command.TryGetValue("expectedBridgeProcessId", out string processText))
        {
            if (!int.TryParse(processText, out int expectedProcessId))
                throw BridgeCommandFailures.InvalidParameter("expectedBridgeProcessId-must-be-an-integer");
            if (expectedProcessId != bridgeProcessId)
                throw BridgeCommandFailures.BridgeProcessChanged("session/bridge-process-changed");
        }
        if (command.TryGetValue("expectedBridgeInstanceId", out string instance) && instance != bridgeInstanceId)
            throw BridgeCommandFailures.BridgeInstanceChanged("session/bridge-instance-changed");
        if (command.TryGetValue("expectedSavegameUuid", out string uuid) && (session?.Savegame == null || uuid != session.Savegame.InternalUuid))
            throw BridgeCommandFailures.SavegameChanged("session/savegame-changed");
    }

    private string ExportBlueprint(GameSessionOrchestrator session, string id, string op, IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        uint[] ids = IslandBatchContract.Parse(GetString(command, "islandIds", ""));
        var islands = ids.Select(value => session.MapModel.TryGetIsland(new IslandId(value), out IslandModel island) ? island : throw new ArgumentException("island-not-found:" + value)).ToArray();
        if (!BlueprintRuntimeAuthority.TryResolve(session, out _, out var exporter, out string error)) throw BridgeCommandFailures.NativeUnsupported(error);
        string code = exporter.Export(AnnotatedIslandBlueprint.WithoutMeta(IslandBlueprint.FromSelection(islands, session.DataSerializers)));
        return BuildResponseJson(id, op, true, "native island blueprint exported without preview or clipboard", new JObject { ["code"] = code, ["islandCount"] = ids.Length,
            ["bridgeInstanceId"] = bridgeInstanceId, ["savegameInternalUuid"] = session.Savegame.InternalUuid, ["controlPath"] = "read-only" }.ToString(Formatting.None));
    }

    private string IslandResourceStatus(GameSessionOrchestrator session, string id, string op, IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        var present = new JArray(); var missing = new JArray();
        foreach (uint value in IslandBatchContract.Parse(GetString(command, "islandIds", ""))) {
            if (session.MapModel.TryGetIsland(new IslandId(value), out IslandModel island)) present.Add(JObject.Parse(FormatIslandJson(island)));
            else missing.Add(value);
        }
        return BuildResponseJson(id, op, true, "exact owned island inventory", new JObject { ["present"] = present, ["missingIslandIds"] = missing,
            ["bridgeInstanceId"] = bridgeInstanceId, ["savegameInternalUuid"] = session.Savegame.InternalUuid }.ToString(Formatting.None));
    }
}
