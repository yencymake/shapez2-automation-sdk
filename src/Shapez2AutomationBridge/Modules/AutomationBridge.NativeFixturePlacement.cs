using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Game.Core.Blueprint;
using Game.Core.Coordinates;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private string PlaceFixtureIsland(GameSessionOrchestrator session, string id, string op, IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        var fields = new Dictionary<string, string>(command);
        fields["platformDefinition"] = GetString(command, "platformDefinition", "Foundation_1x1");
        foreach (string axis in new[] { "x", "y", "z", "rotation", "buildingCount" })
            fields[axis] = GetInt(command, axis, axis == "x" || axis == "y" ? 12000 : 0).ToString(CultureInfo.InvariantCulture);
        PrepareNativeFixture(session, fields, new GlobalChunkCoordinate(0, 0, 0));
        if (IsFixtureDryRun(command)) {
            var data = new JObject {
            ["dryRun"] = true, ["wouldCreateIsland"] = true, ["buildingCount"] = GetInt(fields, "buildingCount", 0),
            ["buildings"] = JArray.Parse(BuildFixtureBuildingPlanJson(fields, GetInt(fields, "buildingCount", 0))),
            ["controlPath"] = "game-controller", ["placementValidated"] = false
            };
            AddNativeFixtureMetadata(data, fields);
            return BuildResponseJson(id, op, true, "native blueprint fixture prepared; placement rules are checked by the game at execution", data.ToString(Formatting.None));
        }
        RequireWriteAllowed(session, command);
        StartNativeFixtures(session, new List<Dictionary<string, string>> { fields }, id, op, true, IslandBatchContract.DefaultCompletionTimeoutMs);
        return null; // Completion is written only after native placement and independent layout verification.
    }

    private IslandBlueprint.Entry PrepareNativeFixture(GameSessionOrchestrator session, Dictionary<string, string> fields, GlobalChunkCoordinate anchor)
    {
        string definitionId = fields["platformDefinition"];
        if (!session.Mode.Islands.TryGetDefinition(new IslandDefinitionId(definitionId), out IIslandDefinition definition) || definition == null)
            throw new ArgumentException("platform-definition-not-found:" + definitionId);
        var position = new GlobalChunkCoordinate(GetInt(fields, "x", 0), GetInt(fields, "y", 0), checked((short)GetInt(fields, "z", 0)));
        int rotation = GetInt(fields, "rotation", 0);
        if (rotation < 0 || rotation > 3) throw new ArgumentException("rotation-must-be-0..3");
        int count = GetInt(fields, "buildingCount", 0);
        if (count < 0 || count > 1000) throw new ArgumentException("fixture-building-count-must-be-0..1000"); // request size bound, not a game limit
        var definitions = GetAllBuildingDefinitions(session.Mode.Buildings).ToDictionary(row => row.Id, row => row.Definition, StringComparer.Ordinal);
        var converter = new BlueprintRawDataConverter(session.DataSerializers, logger);
        var buildings = new List<BuildingBlueprint.Entry>();
        for (int i = 1; i <= count; i++) {
            string prefix = "building" + i.ToString(CultureInfo.InvariantCulture);
            string name = GetString(fields, prefix + "Definition", "");
            if (!definitions.TryGetValue(name, out IBuildingDefinition building)) throw new ArgumentException("building-definition-not-found:" + name);
            building.TryCreateConfiguration(out IBuildingConfiguration configuration);
            if (fields.TryGetValue(prefix + "ResourceItemCode", out string shape)) {
                if (!FixtureShapeItemAuthority.TryConfigureItemProducer(session, configuration, shape, out string resolved, out string error)) throw new ArgumentException(error);
                fields[prefix + "ResolvedResourceItemCode"] = resolved;
            }
            short x = checked((short)GetInt(fields, prefix + "X", 0)), y = checked((short)GetInt(fields, prefix + "Y", i - 1)), z = checked((short)GetInt(fields, prefix + "Z", 0));
            int buildingRotation = GetInt(fields, prefix + "Rotation", 0);
            if (buildingRotation < 0 || buildingRotation > 3) throw new ArgumentException("building-rotation-must-be-0..3");
            // IslandTileTransform axes remain aligned to the world. Platform rotation
            // does not rotate its building coordinates or their requested orientation.
            buildings.Add(new BuildingBlueprint.Entry(building, new TileVector(x, y, z), ParseRotation(buildingRotation),
                configuration == null ? null : converter.SerializeDataIntoByteArray(configuration.Sync)));
            fields[prefix + "X"] = x.ToString(CultureInfo.InvariantCulture); fields[prefix + "Y"] = y.ToString(CultureInfo.InvariantCulture);
            fields[prefix + "Z"] = z.ToString(CultureInfo.InvariantCulture); fields[prefix + "Rotation"] = buildingRotation.ToString(CultureInfo.InvariantCulture);
        }
        definition.TryCreateConfiguration(out IIslandConfiguration islandConfiguration);
        return new IslandBlueprint.Entry(definition, position - anchor, ParseRotation(rotation),
            islandConfiguration == null ? null : converter.SerializeDataIntoByteArray(islandConfiguration.Sync),
            count == 0 ? null : new BuildingBlueprint(buildings));
    }

    private static void AddNativeFixtureMetadata(JObject data, Dictionary<string, string> fields)
    {
        foreach (string name in new[] { "x", "y", "z", "rotation", "buildingCount" }) data[name] = int.Parse(fields[name], CultureInfo.InvariantCulture);
        data["platformDefinition"] = fields["platformDefinition"];
        var bindings = new JArray();
        for (int i = 1; i <= (int)data["buildingCount"]; i++) {
            string prefix = "building" + i.ToString(CultureInfo.InvariantCulture);
            if (fields.TryGetValue(prefix + "ResourceItemCode", out string shape)) bindings.Add(new JObject {
                ["buildingIndex"] = i, ["definition"] = fields[prefix + "Definition"], ["requestedShapeHash"] = shape,
                ["resolvedShapeHash"] = fields[prefix + "ResolvedResourceItemCode"], ["runtimeType"] = "ShapeItem"
            });
        }
        data["configuredResourceItemCount"] = bindings.Count; data["resourceItemBindings"] = bindings;
    }

    private void StartNativeFixtures(GameSessionOrchestrator session, List<Dictionary<string, string>> fixtures, string id, string op, bool single, int timeout)
    {
        if (fixtureBatchPlan?.State == "pending") throw new InvalidOperationException("fixture-batch/operation-pending");
        if (fixtureBatchPlan?.State == "failed" && ReferenceEquals(fixtureBatchPlan.Session, session) &&
            fixtureBatchPlan.Created.Any(item => session.MapModel.TryGetIsland(new IslandId(item.Item1), out _)))
            throw new InvalidOperationException("fixture-batch/cleanup-required-before-next-batch");
        var runner = session.PlayerInteractionOrchestrator?.EntityPlacementRunner ?? throw new InvalidOperationException("native-placement-runner-unavailable");
        if (runner.TryGetCurrentPlacer(out _)) throw new InvalidOperationException("native-placer-busy; confirm-or-cancel-first");
        var anchor = new GlobalChunkCoordinate(int.Parse(fixtures[0]["x"], CultureInfo.InvariantCulture), int.Parse(fixtures[0]["y"], CultureInfo.InvariantCulture), short.Parse(fixtures[0]["z"], CultureInfo.InvariantCulture));
        var entries = fixtures.Select(fields => PrepareNativeFixture(session, fields, anchor)).ToArray();
        var blueprint = AnnotatedIslandBlueprint.WithoutMeta(new IslandBlueprint(entries));
        var plan = new FixtureBatchPlan { Session = session, Requested = fixtures.Count, Fixtures = fixtures,
            Id = id, Op = op, Single = single, Before = new HashSet<uint>(session.MapModel.Islands.Select(island => island.Id.Id)),
            DeadlineUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + timeout };
        plan.PreparedUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        for (int i = 0; i < fixtures.Count; i++) {
            plan.ExpectedIslandConfigurations.Add(fixtures[i], entries[i].Configuration);
            var layout = new JArray();
            if (entries[i].BuildingBlueprint != null) foreach (var building in entries[i].BuildingBlueprint.Entries.OrderBy(row => row.Tile_L.z).ThenBy(row => row.Tile_L.y).ThenBy(row => row.Tile_L.x))
                layout.Add(new JObject { ["definition"] = building.Definition.Id.ToString(), ["x"] = building.Tile_L.x, ["y"] = building.Tile_L.y, ["z"] = building.Tile_L.z,
                    ["rotation"] = building.Rotation.ToString(),
                    ["configurationBase64"] = building.AdditionalConfigData == null || building.AdditionalConfigData.Length == 0 ? null : Convert.ToBase64String(building.AdditionalConfigData) });
            plan.ExpectedLayouts.Add(fixtures[i], layout);
        }
        // Only input is supplied here. Native processors own allowability, replacement, costs, action and undo.
        session.PlayerInteractionOrchestrator.BlueprintStarter.StartBlueprintPlacement(blueprint, null);
        try { coordinateBlueprintPlacementController.Start(session, id, op, anchor, GridRotation.NoRotate); }
        catch { session.PlayerInteractionOrchestrator.BlueprintStarter.StopBlueprintPlacement(); throw; }
        plan.NativeStarted = true;
        plan.InputStartedUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        fixtureBatchPlan = plan;
    }

    private bool CompleteNativeFixturePlacement(GameSessionOrchestrator session, CoordinateBlueprintPlacementCompletion completion)
    {
        var plan = fixtureBatchPlan;
        if (plan == null || plan.Id != completion.Id) return false;
        plan.NativeFinished = true;
        plan.NativeResultObservedUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        plan.NativeResultOk = completion.Ok; plan.NativeResultReason = completion.Reason;
        if (!ReferenceEquals(session, plan.Session) || !completion.Ok) { plan.State = "failed"; plan.Error = completion.Message; }
        if (ReferenceEquals(session, plan.Session)) CollectNativeFixtureResources(plan);
        if (plan.State == "pending" && plan.Created.Count != plan.Requested) { plan.State = "failed"; plan.Error = "fixture-batch/native-placement-created-count-mismatch"; }
        if (ReferenceEquals(session, plan.Session)) {
            try { session.PlayerInteractionOrchestrator.BlueprintStarter.StopBlueprintPlacement(); plan.PreviewReleasedUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }
            catch (Exception error) { plan.State = "failed"; plan.Error = "fixture-batch/native-preview-cleanup-failed:" + error; }
        }
        string response;
        try { response = FixtureBatchStatus(session, plan.Id, plan.Op, new Dictionary<string, string> { ["operationId"] = plan.Token }); }
        catch (Exception error) { plan.State = "failed"; plan.Error = "fixture-batch/postcondition-failed:" + error; response = FixtureBatchResponse(plan.Id, plan.Op, plan); }
        if (plan.Single) {
            JObject data = (JObject)JObject.Parse(response)["data"];
            if (plan.Created.Count == 1 && session.MapModel.TryGetIsland(new IslandId(plan.Created[0].Item1), out IslandModel island)) data["created"] = JObject.Parse(FormatIslandJson(island));
            data["dryRun"] = false; data["buildingPlacementScheduled"] = false;
            AddNativeFixtureMetadata(data, plan.Fixtures[0]);
            WriteTextAtomic(Path.Combine(outboxDirectory, plan.Id + ".json"), BuildResponseJson(plan.Id, plan.Op, plan.State == "succeeded", "native fixture placement " + plan.State, data.ToString(Formatting.None)));
        }
        return true;
    }

    private static void CollectNativeFixtureResources(FixtureBatchPlan plan)
    {
        foreach (var fixture in plan.Fixtures) {
            var position = new GlobalChunkCoordinate(int.Parse(fixture["x"], CultureInfo.InvariantCulture), int.Parse(fixture["y"], CultureInfo.InvariantCulture), short.Parse(fixture["z"], CultureInfo.InvariantCulture));
            if (plan.Session.MapModel.TryGetIsland(position, out IslandModel island) && island != null && !plan.Before.Contains(island.Id.Id) && !plan.Created.Any(row => row.Item1 == island.Id.Id))
                plan.Created.Add(Tuple.Create(island.Id.Id, fixture));
        }
    }
}
