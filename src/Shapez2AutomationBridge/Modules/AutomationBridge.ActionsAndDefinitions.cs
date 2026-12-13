using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Game.Core.Blueprint;
using Game.Core.Blueprint.Exporter;
using Game.Core.Blueprint.Importer;
using Game.Core.Content.Islands;
using Game.Core.Coordinates;
using Game.Core.Map.Simulation;
using Game.Core.Simulation;
using Game.Content.Features.SpacePaths.IslandIO;
using Game.Content.Features.Fluids;
using Game.Interaction;
using Game.Interaction.EntitiesPlacement;
using Unity.Mathematics;
using UnityEngine;
using ILogger = Core.Logging.ILogger;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private string ConfirmBlueprintPlacementAtCoordinate(
        GameSessionOrchestrator session,
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        int rotation = GetInt(command, "rotation", 0);
        if (rotation < 0 || rotation > 3)
        {
            return BuildResponseJson(id, op, ok: false, message: "rotation must be between 0 and 3", dataJson: "{}");
        }
        GlobalChunkCoordinate target = new GlobalChunkCoordinate(
            GetInt(command, "x", 0), GetInt(command, "y", 0), checked((short)GetInt(command, "z", 0)));
        coordinateBlueprintPlacementController.Start(session, id, op, target, ParseRotation(rotation));
        return null;
    }

    private void WriteCoordinateBlueprintPlacementCompletion(GameSessionOrchestrator session)
    {
        if (!coordinateBlueprintPlacementController.TryTakeCompletion(out CoordinateBlueprintPlacementCompletion completion))
        {
            return;
        }

        if (CompleteNativeFixturePlacement(session, completion)) return;

        IslandModel? existingIsland = null;
        if (session?.MapModel != null &&
            session.MapModel.TryGetIsland(completion.Target, out IslandModel observedIsland) &&
            observedIsland != null)
        {
            existingIsland = observedIsland;
        }

        string diagnostics = BuildCoordinatePlacementDiagnosticsJson(session, completion.Target, existingIsland);
        StringBuilder data = BeginExtendedJsonObject(diagnostics);
        AppendJsonProperty(data, "stability", "experimental", trailingComma: true);
        AppendJsonProperty(data, "controlPath", "game-controller", trailingComma: true);
        AppendJsonProperty(data, "coordinatePlacementProfileId", CoordinateBlueprintPlacementCompatibilityProfile.CurrentProfileId, trailingComma: true);
        AppendJsonProperty(data, "pending", false, trailingComma: true);
        AppendJsonProperty(data, "reason", completion.Reason, trailingComma: true);
        AppendJsonProperty(data, "trackerApplied", completion.TrackerApplied, trailingComma: true);
        AppendJsonProperty(data, "nativeValidObserved", completion.NativeValidObserved, trailingComma: true);
        AppendJsonProperty(data, "placementEnded", completion.PlacementEnded, trailingComma: true);
        AppendJsonProperty(data, "mapObserved", completion.MapObserved, trailingComma: true);
        AppendJsonProperty(data, "cleanupFailed", completion.CleanupFailure != null, trailingComma: completion.CleanupFailure != null);
        if (completion.CleanupFailure != null)
        {
            AppendJsonProperty(data, "cleanupErrorType", completion.CleanupFailure.GetType().Name, trailingComma: true);
            AppendJsonProperty(data, "cleanupError", completion.CleanupFailure.Message, trailingComma: false);
        }
        data.Append('}');

        WriteTextAtomic(
            Path.Combine(outboxDirectory, completion.Id + ".json"),
            BuildResponseJson(completion.Id, completion.Op, completion.Ok, completion.Message, data.ToString()));
    }


    private string DeleteBuildingAction(
        GameSessionOrchestrator session,
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        if (!GetBool(command, "confirmDeleteBuilding", fallback: false))
        {
            return BuildResponseJson(
                id,
                op,
                ok: false,
                message: "delete-building-action requires confirmDeleteBuilding=true",
                dataJson: "{}");
        }

        BuildingId buildingId = new BuildingId(checked((int)GetUInt(command, "buildingId", GetUInt(command, "id", 0))));
        if (!session.MapModel.TryGetBuilding(in buildingId, out BuildingModel building))
        {
            return BuildResponseJson(id, op, ok: false, message: $"building not found: {buildingId}", dataJson: "{}");
        }

        RequireNoGeneratorQuota(building.Id.Id);
        EndPortFlowObservationForBuilding(session, building.Id.Id, "building-deletion");
        string dataJson =
            "{" +
            "\"buildingId\":" + building.Id.Id.ToString(CultureInfo.InvariantCulture) + "," +
            "\"definition\":" + Quote(building.Definition.Id.ToString()) + "," +
            "\"islandId\":" + building.Island.Id.Id.ToString(CultureInfo.InvariantCulture) + "," +
            "\"tile\":" + Quote(building.Tile_G.ToString()) + "," +
            "\"undoStackBefore\":" + session.PlayerActions.UndoStack.Count.ToString(CultureInfo.InvariantCulture) +
            "}";
        var payload = new ModifyBuildingsPayload(new[]
        {
            new DeleteBuildingPayload(building, false),
        });
        var action = new ActionModifyBuildings(session.MapModel, session.LocalPlayer, payload, false);
        bool scheduled = session.PlayerActions.TryScheduleAction(action);
        return BuildResponseJson(
            id,
            op,
            ok: scheduled,
            message: scheduled ? "building delete action scheduled" : "building delete action rejected",
            dataJson: dataJson);
    }

    private string UndoPlayerAction(
        GameSessionOrchestrator session,
        string id,
        string op)
    {
        RequireSession(session);
        if (HasGeneratorQuotas) throw new InvalidOperationException("clear-generator-quotas-before-undo");
        bool canUndo = session.PlayerActions.CanUndo();
        int undoStackBefore = session.PlayerActions.UndoStack.Count;
        int redoStackBefore = session.PlayerActions.RedoStack.Count;
        if (canUndo)
        {
            if (IsBuildingAcceptanceSession(session)) FinalizeBuildingEdit(session);
            session.PlayerActions.ScheduleUndo();
            if (IsBuildingAcceptanceSession(session)) session.PlayerActions.ExecuteScheduledActions();
        }

        string dataJson =
            "{" +
            "\"canUndo\":" + (canUndo ? "true" : "false") + "," +
            "\"undoScheduled\":" + (canUndo ? "true" : "false") + "," +
            "\"undoStackBefore\":" + undoStackBefore.ToString(CultureInfo.InvariantCulture) + "," +
            "\"redoStackBefore\":" + redoStackBefore.ToString(CultureInfo.InvariantCulture) +
            "}";
        return BuildResponseJson(
            id,
            op,
            ok: canUndo,
            message: canUndo ? "undo scheduled" : "undo stack is empty",
            dataJson: dataJson);
    }

    private string StartIslandBlueprintPreview(
        GameSessionOrchestrator session,
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        IslandId islandId = new IslandId(GetUInt(command, "islandId", GetUInt(command, "id", 0)));
        if (!session.MapModel.TryGetIsland(islandId, out IslandModel island))
        {
            return BuildResponseJson(id, op, ok: false, message: $"island not found: {islandId}", dataJson: "{}");
        }

        if (!BlueprintRuntimeAuthority.TryResolve(
                session,
                out IBlueprintImporter importer,
                out IBlueprintExporter exporter,
                out string serviceError))
        {
            return BuildResponseJson(id, op, ok: false, message: serviceError, dataJson: "{}");
        }

        IslandBlueprint blueprint = IslandBlueprint.FromSelection(new[] { island }, session.DataSerializers);
        IAnnotatedBlueprint exportedBlueprint = AnnotatedIslandBlueprint.WithoutMeta(blueprint);
        string blueprintCode = exporter.Export(exportedBlueprint);
        bool canImport = importer.TryImport(
            blueprintCode,
            out IAnnotatedBlueprint importedBlueprint,
            out int blueprintVersion,
            out BlueprintException blueprintException);
        if (!canImport || !(importedBlueprint?.Blueprint is IslandBlueprint))
        {
            string error = blueprintException == null ? "unknown blueprint error" : blueprintException.GetType().Name;
            return BuildResponseJson(id, op, ok: false, message: $"blueprint import failed at format version {blueprintVersion}: {error}", dataJson: "{}");
        }

        session.PlayerInteractionOrchestrator.BlueprintStarter.StartBlueprintPlacement(importedBlueprint, null);
        string dataJson =
            "{" +
            "\"island\":" + FormatIslandJson(island) + "," +
            "\"blueprintLength\":" + blueprintCode.Length.ToString(CultureInfo.InvariantCulture) + "," +
            "\"blueprintVersion\":" + blueprintVersion.ToString(CultureInfo.InvariantCulture) + "," +
            "\"importDiagnostic\":" + Quote(blueprintException == null ? string.Empty : blueprintException.GetType().Name) +
            "}";
        return BuildResponseJson(id, op, ok: true, message: "island blueprint preview started", dataJson: dataJson);
    }

    private string StartBlueprintFilePreview(
        GameSessionOrchestrator session,
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        string requestedPath = GetString(command, "path", string.Empty);
        if (string.IsNullOrWhiteSpace(requestedPath))
        {
            return BuildResponseJson(id, op, ok: false, message: "blueprint path is required", dataJson: "{}");
        }

        string path = Path.GetFullPath(requestedPath);
        if (!string.Equals(Path.GetExtension(path), ".spz2bp", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(path))
        {
            return BuildResponseJson(id, op, ok: false, message: "blueprint file not found or extension is not .spz2bp", dataJson: "{}");
        }

        string blueprintCode = File.ReadAllText(path, Encoding.UTF8).Trim();
        if (!BlueprintRuntimeAuthority.TryResolve(
                session,
                out IBlueprintImporter importer,
                out _,
                out string serviceError))
        {
            return BuildResponseJson(id, op, ok: false, message: serviceError, dataJson: "{}");
        }

        bool canImport = importer.TryImport(
            blueprintCode,
            out IAnnotatedBlueprint annotatedBlueprint,
            out int blueprintVersion,
            out BlueprintException blueprintException);
        if (!canImport || annotatedBlueprint == null)
        {
            string error = blueprintException == null ? "unknown blueprint error" : blueprintException.GetType().Name;
            return BuildResponseJson(id, op, ok: false, message: $"blueprint import failed at format version {blueprintVersion}: {error}", dataJson: "{}");
        }

        session.PlayerInteractionOrchestrator.BlueprintStarter.StartBlueprintPlacement(annotatedBlueprint, null);
        string dataJson =
            "{" +
            "\"path\":" + Quote(path) + "," +
            "\"blueprintType\":" + Quote(annotatedBlueprint.Blueprint.GetType().Name) + "," +
            "\"blueprintLength\":" + blueprintCode.Length.ToString(CultureInfo.InvariantCulture) + "," +
            "\"blueprintVersion\":" + blueprintVersion.ToString(CultureInfo.InvariantCulture) + "," +
            "\"importDiagnostic\":" + Quote(blueprintException == null ? string.Empty : blueprintException.GetType().Name) +
            "}";
        return BuildResponseJson(id, op, ok: true, message: "blueprint file preview started", dataJson: dataJson);
    }

    private string DefinitionStatus(
        GameSessionOrchestrator session,
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        var registry = session.Mode.Islands;
        if (registry == null)
        {
            return BuildResponseJson(id, op, ok: false, message: "Islands registry is null", dataJson: "{}");
        }

        string filter = GetString(command, "filter", string.Empty).Trim();
        int limit = Math.Max(1, GetInt(command, "limit", 200));
        List<IIslandDefinition> allDefs = GetAllIslandDefinitions(registry)
           .Where(definition => string.IsNullOrWhiteSpace(filter) ||
                               definition.Id.ToString().IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
           .OrderBy(definition => definition.Id.ToString(), StringComparer.Ordinal)
           .Take(limit)
           .ToList();

        var builder = new StringBuilder();
        builder.Append("{\"definitions\":[");
        bool first = true;
        foreach (var def in allDefs)
        {
            string defId = def.Id.ToString();
            if (!first)
            {
                builder.Append(',');
            }
            first = false;

            int chunkCount = 0;
            int notchCount = 0;
            if (def.Layout != null)
            {
                var positions = def.Layout.GetChunkPositions();
                chunkCount = positions != null ? positions.Count : 0;
                var chunkInfo = def.Layout.GetChunkInformation();
                notchCount = chunkInfo != null ? chunkInfo.Sum(chunk => chunk.Notches != null ? chunk.Notches.Length : 0) : 0;
            }

            builder.Append('{');
            AppendJsonProperty(builder, "id", defId, trailingComma: true);
            AppendJsonProperty(builder, "chunkCount", chunkCount, trailingComma: true);
            AppendJsonProperty(builder, "notchCount", notchCount, trailingComma: true);
            builder.Append("\"registered\":true");
            builder.Append('}');
        }
        builder.Append("]}");

        return BuildResponseJson(id, op, ok: true, message: "ok", dataJson: builder.ToString());
    }

    private string BuildingDefinitionStatus(
        GameSessionOrchestrator session,
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        string filter = GetString(command, "filter", string.Empty);
        int limit = Math.Max(1, GetInt(command, "limit", 200));

        List<BuildingDefinitionInfo> definitions = GetAllBuildingDefinitions(session.Mode.Buildings)
           .Where(info => string.IsNullOrWhiteSpace(filter) ||
                          info.Id.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                          info.GroupId.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
           .OrderBy(info => info.GroupId, StringComparer.Ordinal)
           .ThenBy(info => info.Id, StringComparer.Ordinal)
           .Take(limit)
           .ToList();

        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "filter", filter, trailingComma: true);
        AppendJsonProperty(builder, "count", definitions.Count, trailingComma: true);
        builder.Append("\"definitions\":[");
        AppendJoined(builder, definitions.Select(info => info.ToJson()));
        builder.Append("]}");

        return BuildResponseJson(id, op, ok: true, message: "ok", dataJson: builder.ToString());
    }


    private static bool IsFixtureDryRun(IReadOnlyDictionary<string, string> command)
    {
        return GetBool(command, "dryRun", fallback: false) ||
               GetBool(command, "preflight", fallback: false);
    }

    private static string BuildFixtureBuildingPlanJson(
        IReadOnlyDictionary<string, string> command,
        int buildingCount)
    {
        var builder = new StringBuilder();
        builder.Append('[');
        for (int index = 1; index <= buildingCount; index++)
        {
            if (index > 1)
            {
                builder.Append(',');
            }

            string prefix = "building" + index.ToString(CultureInfo.InvariantCulture);
            builder.Append('{');
            AppendJsonProperty(builder, "definition", GetString(command, prefix + "Definition", string.Empty), trailingComma: true);
            AppendJsonProperty(builder, "x", GetInt(command, prefix + "X", 0), trailingComma: true);
            AppendJsonProperty(builder, "y", GetInt(command, prefix + "Y", index - 1), trailingComma: true);
            AppendJsonProperty(builder, "z", GetInt(command, prefix + "Z", 0), trailingComma: true);
            AppendJsonProperty(builder, "rotation", GetInt(command, prefix + "Rotation", 0), trailingComma: command.ContainsKey(prefix + "ResourceItemCode"));
            if (command.TryGetValue(prefix + "ResourceItemCode", out string resourceItemCode))
            {
                AppendJsonProperty(builder, "resourceItemCode", resourceItemCode, trailingComma: false);
            }
            builder.Append('}');
        }

        builder.Append(']');
        return builder.ToString();
    }

    private static List<IIslandDefinition> GetAllIslandDefinitions(object registry)
    {
        var list = new List<IIslandDefinition>();
        if (registry == null) return list;

        if (registry is System.Collections.IEnumerable enumerable)
        {
            foreach (object item in enumerable)
            {
                if (item is IIslandDefinition def)
                {
                    list.Add(def);
                }
            }
            if (list.Count > 0) return list;
        }

        var type = registry.GetType();
        var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        foreach (var field in type.GetFields(flags))
        {
            object value;
            try
            {
                value = field.GetValue(registry);
            }
            catch
            {
                continue;
            }
            if (value == null) continue;

            if (value is System.Collections.IEnumerable fEnumerable)
            {
                foreach (object item in fEnumerable)
                {
                    if (item is IIslandDefinition def)
                    {
                        list.Add(def);
                    }
                    else if (item != null)
                    {
                        var itemType = item.GetType();
                        if (itemType.IsGenericType && itemType.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
                        {
                            var valProp = itemType.GetProperty("Value");
                            if (valProp != null && valProp.GetValue(item) is IIslandDefinition valDef)
                            {
                                list.Add(valDef);
                            }
                        }
                    }
                }
                if (list.Count > 0) return list;
            }
        }

        foreach (var prop in type.GetProperties(flags))
        {
            object value;
            try
            {
                value = prop.GetValue(registry);
            }
            catch
            {
                continue;
            }
            if (value == null) continue;

            if (value is System.Collections.IEnumerable pEnumerable)
            {
                foreach (object item in pEnumerable)
                {
                    if (item is IIslandDefinition def)
                    {
                        list.Add(def);
                    }
                    else if (item != null)
                    {
                        var itemType = item.GetType();
                        if (itemType.IsGenericType && itemType.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
                        {
                            var valProp = itemType.GetProperty("Value");
                            if (valProp != null && valProp.GetValue(item) is IIslandDefinition valDef)
                            {
                                list.Add(valDef);
                            }
                        }
                    }
                }
                if (list.Count > 0) return list;
            }
        }

        return list;
    }

    private static List<BuildingDefinitionInfo> GetAllBuildingDefinitions(object registry)
    {
        var result = new List<BuildingDefinitionInfo>();
        var visitedDefinitions = new HashSet<string>(StringComparer.Ordinal);
        foreach (IBuildingDefinitionGroup group in EnumerateBuildingDefinitionGroups(registry))
        {
            string groupId = group?.Id.ToString() ?? string.Empty;
            IReadOnlyList<IBuildingDefinition> definitions = group?.Definitions ?? Array.Empty<IBuildingDefinition>();
            foreach (IBuildingDefinition definition in definitions)
            {
                if (definition == null)
                {
                    continue;
                }

                string definitionId = definition.Id.ToString();
                if (visitedDefinitions.Add(definitionId))
                {
                    result.Add(new BuildingDefinitionInfo(definition, definitionId, groupId));
                }
            }
        }

        foreach (IBuildingDefinition definition in EnumerateBuildingDefinitions(registry))
        {
            if (definition == null)
            {
                continue;
            }

            string definitionId = definition.Id.ToString();
            if (visitedDefinitions.Add(definitionId))
            {
                result.Add(new BuildingDefinitionInfo(definition, definitionId, string.Empty));
            }
        }

        return result;
    }

    private static IEnumerable<IBuildingDefinitionGroup> EnumerateBuildingDefinitionGroups(object value)
    {
        foreach (object item in EnumerateObjects(value, maxDepth: 4))
        {
            if (item is IBuildingDefinitionGroup group)
            {
                yield return group;
            }
        }
    }

    private static IEnumerable<IBuildingDefinition> EnumerateBuildingDefinitions(object value)
    {
        foreach (object item in EnumerateObjects(value, maxDepth: 4))
        {
            if (item is IBuildingDefinition definition)
            {
                yield return definition;
            }
        }
    }

    private static IEnumerable<object> EnumerateObjects(object root, int maxDepth)
    {
        if (root == null || maxDepth < 0)
        {
            yield break;
        }

        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var queue = new Queue<Tuple<object, int>>();
        queue.Enqueue(Tuple.Create(root, 0));
        visited.Add(root);

        while (queue.Count > 0)
        {
            Tuple<object, int> current = queue.Dequeue();
            object value = current.Item1;
            int depth = current.Item2;
            yield return value;

            if (depth >= maxDepth ||
                value is string ||
                value.GetType().IsPrimitive)
            {
                continue;
            }

            if (value is System.Collections.IEnumerable enumerable)
            {
                foreach (object child in enumerable)
                {
                    if (child != null && visited.Add(child))
                    {
                        queue.Enqueue(Tuple.Create(child, depth + 1));
                    }
                }
            }

            Type type = value.GetType();
            BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            foreach (FieldInfo field in type.GetFields(flags))
            {
                if (field.FieldType.IsPrimitive || field.FieldType == typeof(string))
                {
                    continue;
                }

                object child;
                try
                {
                    child = field.GetValue(value);
                }
                catch
                {
                    continue;
                }

                if (child != null && visited.Add(child))
                {
                    queue.Enqueue(Tuple.Create(child, depth + 1));
                }
            }

            foreach (PropertyInfo prop in type.GetProperties(flags))
            {
                if (prop.GetIndexParameters().Length > 0 ||
                    prop.PropertyType.IsPrimitive ||
                    prop.PropertyType == typeof(string))
                {
                    continue;
                }

                object child;
                try
                {
                    child = prop.GetValue(value);
                }
                catch
                {
                    continue;
                }

                if (child != null && visited.Add(child))
                {
                    queue.Enqueue(Tuple.Create(child, depth + 1));
                }
            }
        }
    }


    private sealed class BuildingDefinitionInfo
    {
        public BuildingDefinitionInfo(IBuildingDefinition definition, string id, string groupId)
        {
            Definition = definition;
            Id = id ?? string.Empty;
            GroupId = groupId ?? string.Empty;
        }

        public IBuildingDefinition Definition { get; }

        public string Id { get; }

        public string GroupId { get; }

        public string ToJson()
        {
            var builder = new StringBuilder();
            builder.Append('{');
            AppendJsonProperty(builder, "id", Id, trailingComma: true);
            AppendJsonProperty(builder, "groupId", GroupId, trailingComma: true);
            AppendJsonProperty(builder, "canCreateConfiguration", Definition.CanCreateConfiguration(), trailingComma: false);
            builder.Append('}');
            return builder.ToString();
        }
    }


}
