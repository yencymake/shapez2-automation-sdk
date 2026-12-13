using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Game.Core.Blueprint;
using Game.Core.Coordinates;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private IslandDeletePlan islandDeletePlan;
    private sealed class IslandDeletePlan
    {
        internal GameSessionOrchestrator Session;
        internal string Token, Fingerprint, TargetLayout, RetainedLayout, Error;
        internal uint[] Ids;
        internal bool Accepted;
        internal string State = "ready";
        internal long DeadlineUnixMs;
        internal int UndoBefore;
    }

    private string IslandBatchLayout(GameSessionOrchestrator session, IEnumerable<IslandModel> source)
    {
        var islands = source.OrderBy(island => island.Id.Id).ToArray();
        string placement = string.Join("\n", islands.Select(FormatIslandJson));
        if (islands.Length == 0) return IslandBatchContract.Hash(placement);
        var blueprint = IslandBlueprint.FromSelection(islands, session.DataSerializers);
        if (blueprint.Entries.Length != islands.Length) throw new InvalidOperationException("batch/native-island-blueprint-count-mismatch");
        // Exported blueprint text includes a gzip envelope and is not a content identity.
        // Hash the native semantic fields, never transport bytes or runtime WIP.
        var entries = new JArray();
        foreach (var island in blueprint.Entries.OrderBy(entry => entry.Chunk_L.z).ThenBy(entry => entry.Chunk_L.y).ThenBy(entry => entry.Chunk_L.x).ThenBy(entry => entry.Definition.Id.ToString(), StringComparer.Ordinal)) {
            var buildings = new JArray();
            if (island.BuildingBlueprint != null) foreach (var building in island.BuildingBlueprint.Entries.OrderBy(entry => entry.Tile_L.z).ThenBy(entry => entry.Tile_L.y).ThenBy(entry => entry.Tile_L.x).ThenBy(entry => entry.Definition.Id.ToString(), StringComparer.Ordinal))
                buildings.Add(new JObject { ["definition"] = building.Definition.Id.ToString(), ["x"] = building.Tile_L.x, ["y"] = building.Tile_L.y, ["z"] = building.Tile_L.z,
                    ["rotation"] = building.Rotation.ToString(), ["configuration"] = building.AdditionalConfigData == null ? null : Convert.ToBase64String(building.AdditionalConfigData) });
            entries.Add(new JObject { ["definition"] = island.Definition.Id.ToString(), ["x"] = island.Chunk_L.x, ["y"] = island.Chunk_L.y, ["z"] = island.Chunk_L.z,
                ["rotation"] = island.Rotation.ToString(), ["configuration"] = island.Configuration == null ? null : Convert.ToBase64String(island.Configuration),
                ["buildingsPresent"] = island.BuildingBlueprint != null, ["buildings"] = buildings });
        }
        return IslandBatchContract.Hash(placement + "\n" + entries.ToString(Formatting.None));
    }

    private string IslandBatchSnapshot(GameSessionOrchestrator session, string id, string op, IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        uint[] ids = IslandBatchContract.Parse(GetString(command, "islandIds", ""));
        var islands = ids.Select(value => {
            if (!session.MapModel.TryGetIsland(new IslandId(value), out IslandModel island)) throw new ArgumentException("island-not-found:" + value);
            return island;
        }).ToArray();
        string space = GetString(command, "coordinateSpace", "global");
        if (space != "global" && space != "island-local") throw new ArgumentException("coordinateSpace must be global or island-local");
        var items = new JArray();
        foreach (var island in islands) {
            var buildings = new JArray();
            foreach (var building in island.Buildings.OrderBy(value => value.Id.Id)) {
                JObject row = BuildingEditSnapshot(building);
                if (space == "global") { row["x"] = building.Tile_G.x; row["y"] = building.Tile_G.y; row["z"] = building.Tile_G.z; }
                row["rotationSpace"] = "island-local";
                buildings.Add(row);
            }
            JArray layout = IslandLocalLayout(session, island);
            items.Add(new JObject { ["island"] = JObject.Parse(FormatIslandJson(island)), ["buildings"] = buildings,
                ["layout"] = layout, ["localLayoutSha256"] = IslandBatchContract.Hash(layout.ToString(Formatting.None)),
                ["configurationEncoding"] = "native-blueprint-current-version-base64" });
        }
        var data = new JObject { ["coordinateSpace"] = space, ["count"] = ids.Length,
            ["fingerprint"] = IslandBatchContract.Fingerprint(ids), ["layoutSha256"] = IslandBatchLayout(session, islands),
            ["bridgeInstanceId"] = bridgeInstanceId, ["savegameInternalUuid"] = session.Savegame.InternalUuid, ["controlPath"] = "read-only", ["items"] = items };
        return BuildResponseJson(id, op, true, "island batch snapshot", data.ToString(Formatting.None));
    }

    private static JArray IslandLocalLayout(GameSessionOrchestrator session, IslandModel island)
    {
        var blueprint = BuildingBlueprint.FromIsland(island, false, session.DataSerializers);
        if (blueprint == null) {
            if (island.BuildingsCount != 0) throw new InvalidOperationException("batch/native-building-blueprint-missing");
            return new JArray();
        }
        var buildings = island.Buildings.ToDictionary(building => Tuple.Create((int)building.Transform_I.Position.x, (int)building.Transform_I.Position.y, (int)building.Transform_I.Position.z));
        var layout = new JArray();
        foreach (var entry in blueprint.Entries.OrderBy(value => value.Tile_L.z).ThenBy(value => value.Tile_L.y).ThenBy(value => value.Tile_L.x)) {
            var building = buildings[Tuple.Create((int)entry.Tile_L.x, (int)entry.Tile_L.y, (int)entry.Tile_L.z)];
            layout.Add(new JObject { ["definition"] = entry.Definition.Id.ToString(), ["x"] = entry.Tile_L.x, ["y"] = entry.Tile_L.y, ["z"] = entry.Tile_L.z,
                // Native BuildingBlueprint stores world rotation even though its tiles are island-local.
                ["rotation"] = building.Transform_I.Rotation.ToString(),
                ["configurationBase64"] = entry.AdditionalConfigData == null ? null : Convert.ToBase64String(entry.AdditionalConfigData) });
        }
        return layout;
    }

    private string DeleteIslands(GameSessionOrchestrator session, string id, string op, IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        uint[] ids = IslandBatchContract.Parse(GetString(command, "islandIds", ""));
        bool dryRun = GetBool(command, "dryRun", false);
        var targets = new HashSet<uint>(ids);
        var selected = session.MapModel.Islands.Where(island => targets.Contains(island.Id.Id)).ToArray();
        if (selected.Length != ids.Length) throw new InvalidOperationException("batch/target-not-found");
        if (islandDeletePlan != null && islandDeletePlan.State == "pending" && ReferenceEquals(islandDeletePlan.Session, session)) throw new InvalidOperationException("batch/operation-pending");
        if (dryRun) {
            islandDeletePlan = new IslandDeletePlan { Session = session, Ids = ids, Token = Guid.NewGuid().ToString("N"),
                Fingerprint = IslandBatchContract.Fingerprint(ids), TargetLayout = IslandBatchLayout(session, selected),
                RetainedLayout = IslandBatchLayout(session, session.MapModel.Islands.Where(island => !targets.Contains(island.Id.Id))) };
            return IslandDeleteResponse(id, op, islandDeletePlan);
        }
        RequireWriteAllowed(session, command);
        var plan = islandDeletePlan;
        if (plan == null || plan.State != "ready" || !ReferenceEquals(plan.Session, session) ||
            plan.Token != GetString(command, "planToken", "") || !plan.Ids.SequenceEqual(ids))
            throw new InvalidOperationException("batch/invalid-plan-token");
        IslandBatchContract.RequireConfirmation(ids, GetInt(command, "expectedCount", -1), GetString(command, "expectedFingerprint", ""), GetBool(command, "confirmDelete", false));
        if (GetString(command, "expectedBridgeInstanceId", "") != bridgeInstanceId ||
            GetString(command, "expectedSavegameUuid", "") != session.Savegame.InternalUuid)
            throw new InvalidOperationException("batch/session-identity-mismatch");
        IslandBatchContract.RequireSelection(ids, session.LocalPlayer.InteractionState.IslandSelection.Select(island => island.Id.Id));
        if (plan.TargetLayout != IslandBatchLayout(session, selected) || plan.RetainedLayout != IslandBatchLayout(session, session.MapModel.Islands.Where(island => !targets.Contains(island.Id.Id))))
            throw new InvalidOperationException("batch/layout-changed-since-preflight");
        foreach (var island in selected) foreach (var building in island.Buildings) RequireNoGeneratorQuota(building.Id.Id);
        if (session.HUD?.Events == null) throw new InvalidOperationException("batch/native-delete-event-unavailable");
        int timeout = GetInt(command, "completionTimeoutMs", IslandBatchContract.DefaultCompletionTimeoutMs);
        if (timeout <= 0 || timeout > IslandBatchContract.MaximumCompletionTimeoutMs) throw new ArgumentException("completionTimeoutMs must be 1..300000");
        plan.UndoBefore = session.PlayerActions.UndoStack.Count;
        plan.DeadlineUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + timeout;
        // Consume the plan before dispatch: an exception or ambiguous response must never permit resubmission.
        plan.State = "pending"; plan.Accepted = true;
        EndPortFlowObservationForIslands(session, ids, "island-deletion");
        try { IslandBatchContract.Dispatch(ids, session.LocalPlayer.InteractionState.IslandSelection.Select(island => island.Id.Id),
            GetInt(command, "expectedCount", -1), GetString(command, "expectedFingerprint", ""), GetBool(command, "confirmDelete", false),
            () => session.HUD.Events.RequestIslandMassSelectDeleteSelection.Invoke()); }
        catch (Exception error) { plan.State = "failed"; plan.Error = error.ToString(); throw; }
        return IslandDeleteResponse(id, op, plan);
    }

    private string IslandOperationStatus(GameSessionOrchestrator session, string id, string op, IReadOnlyDictionary<string, string> command)
    {
        var plan = islandDeletePlan;
        if (plan == null || plan.Token != GetString(command, "planToken", "")) throw new ArgumentException("batch/unknown-operation");
        if (!ReferenceEquals(plan.Session, session)) { plan.State = "failed"; plan.Error = "batch/session-changed"; }
        if (plan.State == "pending") {
            var remaining = new HashSet<uint>(session.MapModel.Islands.Select(island => island.Id.Id));
            if (!plan.Ids.Any(remaining.Contains)) {
                var targets = new HashSet<uint>(plan.Ids);
                bool retained = plan.RetainedLayout == IslandBatchLayout(session, session.MapModel.Islands.Where(island => !targets.Contains(island.Id.Id)));
                bool undo = session.PlayerActions.UndoStack.Count == plan.UndoBefore + 1;
                plan.State = retained && undo ? "succeeded" : "failed";
                if (!retained || !undo) plan.Error = !retained ? "batch/outside-layout-changed" : "batch/undo-history-mismatch";
            } else if (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= plan.DeadlineUnixMs) {
                plan.State = "failed"; plan.Error = "batch/completion-timeout; inspect remaining targets before any further action";
            }
        }
        return IslandDeleteResponse(id, op, plan);
    }

    private string IslandDeleteResponse(string id, string op, IslandDeletePlan plan)
    {
        var data = new JObject { ["planToken"] = plan.Token, ["operationId"] = plan.Token, ["state"] = plan.State,
            ["accepted"] = plan.Accepted, ["completed"] = plan.State == "succeeded", ["error"] = plan.Error,
            ["expectedCount"] = plan.Ids.Length, ["expectedFingerprint"] = plan.Fingerprint,
            ["bridgeInstanceId"] = bridgeInstanceId, ["savegameInternalUuid"] = plan.Session.Savegame.InternalUuid,
            ["islandIds"] = new JArray(plan.Ids), ["controlPath"] = op == "island_operation_status" ? "read-only" : "game-event", ["operationControlPath"] = "game-event", ["saveInvoked"] = false,
            ["undoSemantics"] = "one native player action; undo-player-action once after succeeded; verify independently" };
        return BuildResponseJson(id, op, plan.State != "failed", "batch " + plan.State, data.ToString(Formatting.None));
    }
}
