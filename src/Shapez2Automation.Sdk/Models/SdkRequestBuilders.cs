using System.Text.Json;
using System.Text.Json.Nodes;

namespace Shapez2Automation;

/// <summary>Building specification for <c>place_fixture_island</c> and <c>create_fixture_batch</c>.</summary>
public sealed record FixtureBuildingSpec(
    string Definition,
    int X,
    int Y,
    int Z = 0,
    int Rotation = 0,
    string? ResourceItemCode = null);

/// <summary>Island specification for <c>place_fixture_island</c> and <c>create_fixture_batch</c>.</summary>
public sealed record FixtureIslandSpec(
    string PlatformDefinition,
    ChunkCoordinate Coordinate,
    int Rotation = 0,
    IReadOnlyList<FixtureBuildingSpec>? Buildings = null,
    string? Label = null);

/// <summary>Fluent builder for <c>create_fixture_batch</c> <c>fixturesJson</c> payloads.</summary>
public sealed class FixtureBatchBuilder
{
    private const int MaximumFixtures = 1000;
    private readonly List<FixtureIslandSpec> fixtures = new();

    /// <summary>Append a validated <see cref="FixtureIslandSpec"/> to the batch.</summary>
    public FixtureBatchBuilder AddIsland(FixtureIslandSpec island)
    {
        ArgumentNullException.ThrowIfNull(island);
        if (string.IsNullOrWhiteSpace(island.PlatformDefinition))
            throw new ArgumentException("PlatformDefinition is required.", nameof(island));
        if (island.Rotation < 0 || island.Rotation > 3)
            throw new ArgumentOutOfRangeException(nameof(island), "Rotation must be 0..3.");
        if (fixtures.Count >= MaximumFixtures)
            throw new InvalidOperationException($"Fixture batch cannot exceed {MaximumFixtures} islands.");
        fixtures.Add(island);
        return this;
    }

    /// <summary>Append an island specification using explicit platform definition, coordinate, rotation, and optional buildings.</summary>
    public FixtureBatchBuilder AddIsland(
        string platformDefinition,
        ChunkCoordinate coordinate,
        int rotation = 0,
        IEnumerable<FixtureBuildingSpec>? buildings = null,
        string? label = null)
        => AddIsland(new FixtureIslandSpec(
            platformDefinition,
            coordinate,
            rotation,
            buildings == null ? Array.Empty<FixtureBuildingSpec>() : buildings.ToArray(),
            label));

    /// <summary>Build the <c>fixturesJson</c> root <see cref="JsonObject"/>.</summary>
    public JsonObject ToJsonObject()
    {
        if (fixtures.Count == 0)
            throw new InvalidOperationException("Fixture batch requires at least one island.");

        var array = new JsonArray();
        foreach (FixtureIslandSpec island in fixtures)
        {
            var buildings = new JsonArray();
            foreach (FixtureBuildingSpec b in island.Buildings ?? Array.Empty<FixtureBuildingSpec>())
            {
                if (string.IsNullOrWhiteSpace(b.Definition))
                    throw new ArgumentException("Building Definition is required.");
                if (b.Rotation < 0 || b.Rotation > 3)
                    throw new ArgumentOutOfRangeException(nameof(b.Rotation), "Building rotation must be 0..3.");
                var bObj = new JsonObject
                {
                    ["definition"] = b.Definition,
                    ["x"] = b.X,
                    ["y"] = b.Y,
                    ["z"] = b.Z,
                    ["rotation"] = b.Rotation,
                };
                if (!string.IsNullOrWhiteSpace(b.ResourceItemCode))
                    bObj["resourceItemCode"] = b.ResourceItemCode;
                buildings.Add(bObj);
            }

            var row = new JsonObject
            {
                ["platformDefinition"] = island.PlatformDefinition,
                ["x"] = island.Coordinate.X,
                ["y"] = island.Coordinate.Y,
                ["z"] = island.Coordinate.Z,
                ["rotation"] = island.Rotation,
                ["buildings"] = buildings,
            };
            if (!string.IsNullOrWhiteSpace(island.Label))
                row["label"] = island.Label;
            array.Add(row);
        }

        return new JsonObject { ["fixtures"] = array };
    }

    /// <summary>Serialize the fixture batch into compact JSON for <c>create_fixture_batch</c>.</summary>
    public string ToJsonString()
        => ToJsonObject().ToJsonString(new JsonSerializerOptions { WriteIndented = false });
}

/// <summary>Native building configuration assignment for <c>add</c> or <c>replace</c> actions in <see cref="LayoutPlanBuilder"/>.</summary>
public sealed record LayoutBuildingConfiguration(string Property, string Value);

/// <summary>Fluent builder for <c>layout_apply</c> plans conforming to <c>layout-plan.schema.json</c>.</summary>
public sealed class LayoutPlanBuilder
{
    private const int MaximumActions = 256;
    private readonly List<JsonObject> actions = new();
    private readonly HashSet<string> clientIds = new(StringComparer.Ordinal);

    /// <summary>Add a building placement action to the layout plan.</summary>
    public LayoutPlanBuilder AddBuilding(
        string clientId,
        long islandId,
        string definition,
        int x,
        int y,
        int z = 0,
        int rotation = 0,
        LayoutBuildingConfiguration? configuration = null)
    {
        if (string.IsNullOrWhiteSpace(definition)) throw new ArgumentException("Definition is required.", nameof(definition));
        ValidateRotation(rotation);
        var row = BeginAction(clientId, "add");
        row["islandId"] = islandId;
        row["definition"] = definition;
        row["x"] = x;
        row["y"] = y;
        row["z"] = z;
        row["rotation"] = rotation;
        AttachConfiguration(row, configuration);
        actions.Add(row);
        return this;
    }

    /// <summary>Add a building move action to the layout plan.</summary>
    public LayoutPlanBuilder MoveBuilding(
        string clientId,
        long buildingId,
        int x,
        int y,
        int z = 0,
        int? rotation = null,
        string? expectedEditToken = null)
    {
        if (rotation is int r) ValidateRotation(r);
        var row = BeginAction(clientId, "move");
        row["buildingId"] = buildingId;
        row["x"] = x;
        row["y"] = y;
        row["z"] = z;
        if (rotation is int rot) row["rotation"] = rot;
        if (!string.IsNullOrWhiteSpace(expectedEditToken)) row["expectedEditToken"] = expectedEditToken;
        actions.Add(row);
        return this;
    }

    /// <summary>Add a building rotation action to the layout plan.</summary>
    public LayoutPlanBuilder RotateBuilding(
        string clientId,
        long buildingId,
        int rotation,
        string? expectedEditToken = null)
    {
        ValidateRotation(rotation);
        var row = BeginAction(clientId, "rotate");
        row["buildingId"] = buildingId;
        row["rotation"] = rotation;
        if (!string.IsNullOrWhiteSpace(expectedEditToken)) row["expectedEditToken"] = expectedEditToken;
        actions.Add(row);
        return this;
    }

    /// <summary>Add a building replacement action to the layout plan.</summary>
    public LayoutPlanBuilder ReplaceBuilding(
        string clientId,
        long buildingId,
        string definition,
        int? rotation = null,
        string? expectedEditToken = null,
        LayoutBuildingConfiguration? configuration = null)
    {
        if (string.IsNullOrWhiteSpace(definition)) throw new ArgumentException("Definition is required.", nameof(definition));
        if (rotation is int r) ValidateRotation(r);
        var row = BeginAction(clientId, "replace");
        row["buildingId"] = buildingId;
        row["definition"] = definition;
        if (rotation is int rot) row["rotation"] = rot;
        if (!string.IsNullOrWhiteSpace(expectedEditToken)) row["expectedEditToken"] = expectedEditToken;
        AttachConfiguration(row, configuration);
        actions.Add(row);
        return this;
    }

    /// <summary>Add a building deletion action to the layout plan.</summary>
    public LayoutPlanBuilder DeleteBuilding(
        string clientId,
        long buildingId,
        string? expectedEditToken = null)
    {
        var row = BeginAction(clientId, "delete");
        row["buildingId"] = buildingId;
        if (!string.IsNullOrWhiteSpace(expectedEditToken)) row["expectedEditToken"] = expectedEditToken;
        actions.Add(row);
        return this;
    }

    /// <summary>Build the layout plan root <see cref="JsonObject"/>.</summary>
    public JsonObject ToJsonObject()
    {
        if (actions.Count == 0)
            throw new InvalidOperationException("Layout plan requires between 1 and 256 actions.");
        var array = new JsonArray();
        foreach (JsonObject action in actions)
            array.Add(action.DeepClone());
        return new JsonObject { ["actions"] = array };
    }

    /// <summary>Serialize the layout plan into compact JSON for <c>layout_apply</c>.</summary>
    public string ToJsonString()
        => ToJsonObject().ToJsonString(new JsonSerializerOptions { WriteIndented = false });

    private JsonObject BeginAction(string clientId, string action)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            throw new ArgumentException("clientId must be non-empty.", nameof(clientId));
        if (actions.Count >= MaximumActions)
            throw new InvalidOperationException($"Layout plan cannot exceed {MaximumActions} actions.");
        if (!clientIds.Add(clientId))
            throw new ArgumentException($"Duplicate layout action clientId: {clientId}", nameof(clientId));
        return new JsonObject
        {
            ["clientId"] = clientId,
            ["action"] = action,
        };
    }

    private static void ValidateRotation(int rotation)
    {
        if (rotation < 0 || rotation > 3)
            throw new ArgumentOutOfRangeException(nameof(rotation), "Rotation must be 0..3.");
    }

    private static void AttachConfiguration(JsonObject row, LayoutBuildingConfiguration? configuration)
    {
        if (configuration == null) return;
        if (string.IsNullOrWhiteSpace(configuration.Property))
            throw new ArgumentException("Configuration property is required.", nameof(configuration));
        row["configuration"] = new JsonObject
        {
            ["property"] = configuration.Property,
            ["value"] = configuration.Value ?? string.Empty,
        };
    }
}
