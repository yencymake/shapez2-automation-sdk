using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game.Core.Coordinates;
using Newtonsoft.Json.Linq;

namespace Shapez2AutomationBridge;

// Read-only explanation of ActionModifyBuildings' native rejection. This never
// influences the native decision or constructs a force-place payload.
internal static class NativeBuildingPlacementDiagnostics
{
    private static object Read(object target, string name)
    {
        if (target == null) return null;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        return target.GetType().GetProperty(name, flags)?.GetValue(target) ?? target.GetType().GetField(name, flags)?.GetValue(target);
    }
    private static string Text(object value) => value?.ToString();
    private static MethodInfo Method(object target, string name, int count) => target?.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).FirstOrDefault(m => m.Name == name && m.GetParameters().Length == count);
    private static object Invoke(MethodInfo method, object target, params object[] args) => method.Invoke(target, args);

    internal static JObject Build(GameSessionOrchestrator session, IInteractionMode interaction, IBuildingDefinition definition, IBuildingConfiguration configuration, IslandModel island, IslandTileTransform transform, DeleteBuildingPayload[] deletes)
    {
        var result = new JObject { ["diagnostic"] = "native-building-placement-rejection", ["nativeIsPossible"] = false };
        try {
            Player actor = session.LocalPlayer;
            object group = definition.CustomData.Get<IBuildingDefinitionGroup>();
            var groupId = Read(group, "Id"); var islandDefinitionId = Read(island.Definition, "Id");
            short maxLayer = interaction.GetMaximumAllowedBuildingLayer(actor);
            bool groupAllowed = (bool)Invoke(Method(interaction, "AllowBuildingGroup", 3), interaction, actor, groupId, islandDefinitionId);
            result["actor"] = new JObject { ["role"] = Text(Read(actor, "Role")), ["playerType"] = actor.GetType().FullName, ["id"] = Text(Read(actor, "Id")) };
            result["target"] = new JObject { ["islandId"] = island.Id.Id, ["islandDefinition"] = Text(islandDefinitionId), ["definition"] = definition.Id.ToString(), ["groupId"] = Text(groupId), ["x"] = transform.Position.x, ["y"] = transform.Position.y, ["z"] = transform.Position.z, ["rotation"] = transform.Rotation.ToString() };
            result["nativeState"] = new JObject { ["islandBuildingCount"] = island.Buildings.Count(), ["undoStackCount"] = session.PlayerActions.UndoStack.Count };
            result["group"] = new JObject { ["allowed"] = groupAllowed, ["maxAllowedLayer"] = maxLayer, ["allowPlaceOnNonFilledTiles"] = (bool)Read(group, "AllowPlaceOnNonFilledTiles"), ["allowPlaceOnNotch"] = (bool)Read(group, "AllowPlaceOnNotch") };
            var layoutType = island.GetType().GetProperty("LayoutQuery", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.PropertyType;
            object layout = Activator.CreateInstance(layoutType, island.ToDescriptor(), maxLayer);
            var islandTransform = island.Transform; var islandPosition = islandTransform.Position;
            IEnumerable tiles = (IEnumerable)Read(Read(definition, "ConnectorData"), "Tiles");
            var tileResults = new JArray(); var seenGlobalTiles = new HashSet<string>(StringComparer.Ordinal); int index = 0;
            foreach (object tile in tiles) {
                object coord = Invoke(Method(tile, "To_I", 1), tile, transform);
                object global = Invoke(Method(coord, "ToGlobal", 1), coord, islandPosition);
                int z = Convert.ToInt32(Read(coord, "z"));
                bool valid = (bool)Invoke(Method(layout, "IsValidTile_I", 1), layout, coord);
                bool buildable = (bool)Invoke(Method(layout, "IsValidAndBuildableTile_I", 1), layout, coord);
                object notch = Invoke(Method(layout, "GetNotchFlag_I", 1), layout, coord);
                bool occupied = island.TryGetBuilding((IslandTileCoordinate)coord, out BuildingModel existing) && !deletes.Any(d => d.BuildingId == existing.Id);
                string globalText = Text(global);
                tileResults.Add(new JObject { ["index"] = index++, ["local"] = Text(coord), ["global"] = globalText, ["duplicateConnectorTile"] = !seenGlobalTiles.Add(globalText), ["z"] = z, ["withinLayer"] = z >= 0 && z <= maxLayer, ["valid"] = valid, ["buildable"] = buildable, ["notchFlag"] = Text(notch), ["occupiedByNonDeletedBuilding"] = occupied });
            }
            result["connectorTiles"] = tileResults;
            Type descriptorType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("BuildingDescriptor", false)).FirstOrDefault(t => t != null);
            object globalPosition = transform.ToGlobal(in islandPosition);
            object descriptor = Activator.CreateInstance(descriptorType, definition, globalPosition, configuration, new SimulationStateContainer());
            var reqResults = new JArray();
            foreach (object req in (IEnumerable)Read(group, "PlacementRequirements")) {
                MethodInfo check = Method(req, "Check", 3);
                try { reqResults.Add(new JObject { ["type"] = req.GetType().FullName, ["result"] = (bool)Invoke(check, req, actor.CurrentMap, descriptor, island.ToDescriptor()) }); }
                catch (Exception ex) { reqResults.Add(new JObject { ["type"] = req.GetType().FullName, ["result"] = "diagnostic-error", ["error"] = (ex.InnerException ?? ex).Message }); }
            }
            result["placementRequirements"] = reqResults;
            var deleteResults = new JArray();
            foreach (var deletion in deletes) if (session.MapModel.TryGetBuilding(in deletion.BuildingId, out BuildingModel building)) {
                bool allowed = interaction.AllowBuildingDelete(actor, building.DefinitionGroup().Id, building.Island.Definition.Id);
                deleteResults.Add(new JObject { ["buildingId"] = building.Id.Id, ["definition"] = building.Definition.Id.ToString(), ["islandId"] = building.Island.Id.Id, ["groupAllowed"] = allowed });
            }
            result["deleteChecks"] = deleteResults;
        }
        catch (Exception ex) { result["diagnosticError"] = (ex.InnerException ?? ex).GetType().Name + ":" + (ex.InnerException ?? ex).Message; }
        return result;
    }
}
