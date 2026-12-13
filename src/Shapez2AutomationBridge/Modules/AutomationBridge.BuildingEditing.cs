using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Game.Core.Coordinates;
using Game.Interaction;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private static JObject BuildingEditSnapshot(BuildingModel building)
    {
        var transform = building.Transform_I;
        var data = new JObject {
            ["buildingId"] = building.Id.Id, ["islandId"] = building.Island.Id.Id,
            ["definition"] = building.Definition.Id.ToString(),
            ["x"] = transform.Position.x, ["y"] = transform.Position.y, ["z"] = transform.Position.z,
            ["rotation"] = transform.Rotation.ToString()
        };
        using var sha = SHA256.Create();
        data["editToken"] = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(data.ToString(Formatting.None)))).Replace("-", "").ToLowerInvariant();
        return data;
    }

    private string EditBuilding(GameSessionOrchestrator session, string id, string op, IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        BuildingEditInput.ValidateGeometry(command);
        bool dryRun = BuildingEditInput.Boolean(command, "dryRun");
        if (!dryRun) {
            RequireWriteAllowed(session, command);
            if (!BuildingEditInput.Boolean(command, "confirmEdit")) throw new ArgumentException("confirmEdit-is-required");
        }
        FinalizeBuildingEdit(session);
        PreparedBuildingEdit edit = PrepareBuildingEdit(session, command);
        string action = edit.Action;
        bool hasBefore = edit.HasBefore;
        BuildingModel before = edit.Before;
        IslandModel targetIsland = edit.Island;
        IBuildingDefinition definition = edit.Definition;
        IBuildingConfiguration configuration = edit.Configuration;
        IslandTileTransform transform = edit.Transform;
        bool preserveState = edit.PreserveState;
        var delete = edit.Delete;
        var place = edit.Place;
        var nativeAction = new ActionModifyBuildings(session.MapModel, session.LocalPlayer, new ModifyBuildingsPayload(place, delete), false);
        var interaction = NativeBuildingEditContract.Interaction(session.PlayerActions);
        bool nativePossible = nativeAction.IsPossible(interaction);
        if (!nativePossible) {
            JObject rejection = NativeBuildingPlacementDiagnostics.Build(session, interaction, definition, configuration, targetIsland, transform, delete);
            rejection["dryRun"] = dryRun;
            rejection["applied"] = false;
            rejection["nativeActionExecuted"] = false;
            return BuildResponseJson(id, op, false, "native-building-action-rejected", rejection.ToString(Formatting.None), BridgeCommandFailures.NativeRefused("native-building-action-rejected"));
        }
        var data = new JObject {
            ["action"] = action, ["dryRun"] = dryRun, ["before"] = !hasBefore ? null : BuildingEditSnapshot(before),
            ["controlPath"] = "game-controller", ["simulationStatePreserved"] = preserveState,
            ["configurationPreserved"] = hasBefore && ReferenceEquals(configuration, before.Configuration),
            ["undoStackBefore"] = session.PlayerActions.UndoStack.Count, ["saveInvoked"] = false
        };
        if (dryRun) {
            data["applied"] = false;
            data["nativePlacementCheckPassed"] = true;
        }
        else {
            if (hasBefore) EndPortFlowObservationForBuilding(session, before.Id.Id, "building-edit");
            if (!session.PlayerActions.TryExecuteActionImmediate(nativeAction)) {
                JObject rejection = NativeBuildingPlacementDiagnostics.Build(session, interaction, definition, configuration, targetIsland, transform, delete);
                return BuildResponseJson(id, op, false, "native-building-action-rejected", rejection.ToString(Formatting.None), BridgeCommandFailures.NativeRefused("native-building-action-rejected"));
            }
            BuildingModel placed = VerifyBuildingEdit(session, edit);
            if (action != "delete") data["after"] = BuildingEditSnapshot(placed);
            data["applied"] = true;
            data["undoStackAfter"] = session.PlayerActions.UndoStack.Count;
        }
        return BuildResponseJson(id, op, true, dryRun ? "native building edit plan validated" : "building edit applied and inspected", data.ToString(Formatting.None));
    }

    private PreparedBuildingEdit PrepareBuildingEdit(GameSessionOrchestrator session, IReadOnlyDictionary<string, string> command)
    {
        BuildingEditInput.ValidateGeometry(command);
        string action = GetString(command, "action", "");
        if (!new[] { "add", "move", "rotate", "replace", "delete" }.Contains(action)) throw new ArgumentException("edit-action-must-be-add-move-rotate-replace-delete");
        if (command.ContainsKey("rotation") && (GetInt(command, "rotation", -1) < 0 || GetInt(command, "rotation", -1) > 3)) throw new ArgumentException("rotation-must-be-0-1-2-or-3");
        if ((action == "rotate" || action == "replace" || action == "delete") && command.ContainsKey("islandId")) throw new ArgumentException("target-island-is-only-valid-for-add-or-move");
        BuildingModel before = BuildingModel.Invalid;
        bool hasBefore = action != "add";
        if (action != "add") {
            if (!command.ContainsKey("buildingId")) throw new ArgumentException("buildingId-is-required");
            var oldId = new BuildingId(checked((int)GetUInt(command, "buildingId", 0)));
            if (!session.MapModel.TryGetBuilding(in oldId, out before)) throw new ArgumentException("building-not-found");
            RequireNoGeneratorQuota(before.Id.Id);
            string expected = GetString(command, "expectedEditToken", "");
            if (expected.Length == 0 || expected != (string)BuildingEditSnapshot(before)["editToken"]) throw new InvalidOperationException("building-edit-token-conflict; inspect-building-configuration-first");
        }
        var delete = !hasBefore ? Array.Empty<DeleteBuildingPayload>() : new[] { new DeleteBuildingPayload(before, false) };
        IslandModel targetIsland = hasBefore ? before.Island : default;
        IBuildingDefinition definition = hasBefore ? before.Definition : null;
        IBuildingConfiguration configuration = hasBefore ? before.Configuration : null;
        IslandTileTransform transform = !hasBefore ? new IslandTileTransform(new IslandTileCoordinate(0, 0, 0), GridRotation.NoRotate) : before.Transform_I;
        byte[] state = null;
        GameVersion stateVersion = default;
        bool preserveState = action == "move" || action == "rotate";
        if (action != "delete") {
            if (action == "add" || command.ContainsKey("islandId")) {
                if (!command.ContainsKey("islandId")) throw new ArgumentException("islandId-is-required");
                var targetId = new IslandId(GetUInt(command, "islandId", 0));
                if (!session.MapModel.TryGetIsland(targetId, out targetIsland)) throw new ArgumentException("target-island-not-found");
            }
            if (action == "add" || action == "replace") {
                string name = GetString(command, "definition", "");
                if (name.Length == 0) throw new ArgumentException("definition-is-required");
                definition = GetAllBuildingDefinitions(session.Mode.Buildings).SingleOrDefault(d => d.Id == name)?.Definition;
                if (definition == null) throw new ArgumentException("building-definition-not-found:" + name);
                definition.TryCreateConfiguration(out IBuildingConfiguration defaults);
                configuration = defaults;
            }
            if (action == "add" || action == "move") {
                if (!command.ContainsKey("x") || !command.ContainsKey("y") || !command.ContainsKey("z")) throw new ArgumentException("x-y-z-are-required");
                transform = new IslandTileTransform(new IslandTileCoordinate(checked((short)GetInt(command, "x", 0)), checked((short)GetInt(command, "y", 0)), checked((short)GetInt(command, "z", 0))),
                    command.ContainsKey("rotation") ? ParseRotation(GetInt(command, "rotation", 0)) : transform.Rotation);
            }
            else if (command.ContainsKey("x") || command.ContainsKey("y") || command.ContainsKey("z")) throw new ArgumentException("coordinates-are-only-valid-for-add-or-move");
            if (action == "rotate" || command.ContainsKey("rotation")) {
                if (!command.ContainsKey("rotation")) throw new ArgumentException("rotation-is-required");
                transform = new IslandTileTransform(transform.Position, ParseRotation(GetInt(command, "rotation", 0)));
            }
            if (preserveState) {
                // Reuse the native undo snapshot serializer and current session's
                // DataSerializers; do not invent a separate state serialization path.
                var snapshotAction = new ActionModifyBuildings(session.MapModel, session.LocalPlayer, new ModifyBuildingsPayload(delete), false);
                var snapshots = NativeBuildingEditContract.CaptureState(snapshotAction, delete);
                if (snapshots.Count != 1) throw new InvalidOperationException("building-state-snapshot-count-mismatch");
                state = snapshots[0].SerializedState; stateVersion = snapshots[0].AdditionalDataSavegameVersion;
            }
        }
        var place = action == "delete" ? Array.Empty<PlaceBuildingPayload>() : new[] {
            new PlaceBuildingPayload(targetIsland.Id, definition, configuration, transform, state, stateVersion, false)
        };
        return new PreparedBuildingEdit { Action = action, HasBefore = hasBefore, Before = before, Island = targetIsland,
            Definition = definition, Configuration = configuration, Transform = transform, PreserveState = preserveState,
            Place = place, Delete = delete };
    }

    private static BuildingModel VerifyBuildingEdit(GameSessionOrchestrator session, PreparedBuildingEdit edit)
    {
        BuildingModel placed = BuildingModel.Invalid;
        if (edit.Action != "delete") {
            var position = edit.Transform.Position;
            if (!edit.Island.TryGetBuilding(in position, out BuildingModel after) || after.Definition != edit.Definition || !after.Transform_I.Equals(edit.Transform) || !ReferenceEquals(after.Configuration, edit.Configuration))
                throw new InvalidOperationException("native-building-placement-postcondition-failed; inspect-state-before-undo");
            placed = after;
        }
        if (edit.HasBefore) {
            var oldId = edit.Before.Id;
            if (session.MapModel.TryGetBuilding(in oldId, out BuildingModel remaining) && (edit.Action == "delete" || remaining.Id != placed.Id))
                throw new InvalidOperationException("native-building-delete-postcondition-failed");
        }
        return placed;
    }

    private sealed class PreparedBuildingEdit
    {
        internal string Action;
        internal bool HasBefore, PreserveState;
        internal BuildingModel Before;
        internal IslandModel Island;
        internal IBuildingDefinition Definition;
        internal IBuildingConfiguration Configuration;
        internal IslandTileTransform Transform;
        internal PlaceBuildingPayload[] Place;
        internal DeleteBuildingPayload[] Delete;
    }
}
