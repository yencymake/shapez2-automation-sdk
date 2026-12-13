using System.Reflection;
using Core.Logging;
using Game.Core.Coordinates;
using Game.Core.Content.Buildings;
using Game.Core.Content.Islands;
using System.Runtime.CompilerServices;
using Core.Factory;
using Core.Dependency;
using Game.Orchestration;
using Game.Core.Research;
using Game.Core.Simulation;
using Core.Events;
using Game.Core.Serialization;
using Game.Content.Features.Fluids;

internal sealed class OfflineBuildingWorld : IDisposable
{
    internal readonly MapLayout Layout;
    internal readonly Map Map;
    internal readonly MapModel Model;
    internal readonly ILogger Logger = DispatchProxy.Create<ILogger, QuietProxy>();
    internal readonly IslandModel FirstIsland;
    internal readonly IslandModel SecondIsland;
    internal readonly BuildingDefinition SourceDefinition;
    internal readonly BuildingDefinition ReplacementDefinition;
    internal readonly BuildingDefinition FluidDefinition;
    internal readonly BuildingDefinition IoProducerDefinition;
    internal readonly BuildingDefinition IoBadCountDefinition;
    internal readonly BuildingDefinition IoBeltDefinition;
    internal readonly BuildingDefinition IoTrashDefinition;
    internal readonly BuildingDefinition IoFluidProducerDefinition;
    internal readonly BuildingDefinition IoFluidStorageDefinition;
    internal readonly BuildingDefinition IoFluidBadCountDefinition;
    internal readonly BuildingDefinition IoSignalProducerDefinition;
    internal readonly BuildingDefinition IoSignalBadCountDefinition;
    internal readonly IslandDefinition IoIslandDefinition;
    internal readonly GameSessionOrchestrator Session;
    internal readonly string SavegameInternalUuid = Guid.NewGuid().ToString("D");
    internal readonly Player Player;
    internal readonly PlayerActionManager Actions;
    internal readonly ShapeRegistry Registry;
    internal readonly ShapeIdManager ShapeIds;
    internal readonly FlexibleShapeDefinitionFactory Shapes;
    internal readonly FixtureSimulationRouting Routing;
    internal const string FixtureName = "Bridge native offline acceptance";
    private readonly IGameSessionManagers previousManagers = StaticGameCoreAccessor.G;

    internal OfflineBuildingWorld(string output)
    {
        Layout = new MapLayout(Logger);
        Map = new Map(Layout, new FixtureResources(), Logger);
        Model = new MapModel(Map, null, new MapLayers(3, 0, 3), Logger);
        bool[] buildableCells = AcceptanceFixtureGeometry.CreateConservativeBuildableMask();
        var chunk = new IslandChunkData(new ChunkVector(0, 0, 0), Array.Empty<ChunkDirection>(), new ChunkDirection?[AcceptanceFixtureGeometry.ChunkTileWidth * AcceptanceFixtureGeometry.ChunkTileWidth], true, buildableCells, new ChunkEdgeType[4]);
        var layout = new ChunkLayoutLookup<ChunkVector, IslandChunkData>(new[] { new KeyValuePair<ChunkVector, IslandChunkData>(new ChunkVector(0, 0, 0), chunk) });
        var island = new IslandDefinition(new IslandDefinitionId("Foundation_1x1"), layout);
        island.CustomData.Attach(new IslandConnectorData(Array.Empty<EntityIO<LocalChunkPivot, IIslandConnector>>(), new[] { new ChunkVector(0, 0, 0) }));
        // Native blueprint inspection requires the provider even in this explicit
        // zero-cost internal fixture; this host does not qualify player economics.
        island.CustomData.Attach(new ChunkCostProvider(ChunkLimitCurrency.Zero));
        FirstIsland = Model.CreateIsland(island, new GlobalChunkTransform(new GlobalChunkCoordinate(0, 0, 0), GridRotation.NoRotate), null);
        SecondIsland = Model.CreateIsland(island, new GlobalChunkTransform(new GlobalChunkCoordinate(2, 0, 0), GridRotation.NoRotate), null);
        var connectors = new BuildingConnectorData(Array.Empty<IBuildingIO>(), new[] { new TileVector(0, 0, 0) }, default, default, default);
        SourceDefinition = new BuildingDefinition(new BuildingDefinitionId("SandboxItemProducerDefaultInternalVariant"), connectors);
        SourceDefinition.CustomData.Attach(connectors);
        var group = new BuildingDefinitionGroup(new BuildingDefinitionGroupId("AcceptanceSource"), null, null, null,
            isTransportBuilding: false, selectable: true, playerBuildable: true, removable: true, allowPlaceOnNonFilledTiles: false,
            pipetteOverrideId: default, defaultPreferredPlacementMode: default, allowPlaceOnNotch: true, autoAttractIOScoreMultiplier: 0,
            autoConnect: false, autoRotateToFitStructures: false, allowNonForcingReplacementByOtherBuildings: false, shouldSkipReplacementIOChecks: false,
            alwaysProducesConflictIndicators: false, renderConflictIndicatorMeshes: false, renderConflictIndicatorVisualization: false, renderConnectorIndicators: false,
            renderConflictingConnectorIndicators: false, showNotchIndicators: false, showStatBeltProcessingTime: false, showStatBuildingsPerFullBelt: false,
            showInSpeedOverview: false, showAsResearchReward: false, linkedWikiEntry: default, placementIndicatorTypes: Array.Empty<Type>(), placementRequirements: Array.Empty<IBuildingPlacementRequirement>(), structureOverview: null);
        SourceDefinition.CustomData.Attach(group);
        SourceDefinition.CustomData.Attach(new LambdaFactory<IBuildingConfiguration>(() => new ItemProducerConfiguration()));
        typeof(BuildingDefinitionGroup).GetMethod("AddInternalVariant", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(group, new object[] { SourceDefinition });
        ReplacementDefinition = new BuildingDefinition(new BuildingDefinitionId("AcceptanceLabelReplacement"), connectors);
        ReplacementDefinition.CustomData.Attach(connectors); ReplacementDefinition.CustomData.Attach(group);
        ReplacementDefinition.CustomData.Attach(new LambdaFactory<IBuildingConfiguration>(() => new LabelConfiguration()));
        typeof(BuildingDefinitionGroup).GetMethod("AddInternalVariant", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(group, new object[] { ReplacementDefinition });
        FluidDefinition = new BuildingDefinition(new BuildingDefinitionId("SandboxFluidProducerDefaultInternalVariant"), connectors);
        FluidDefinition.CustomData.Attach(connectors); FluidDefinition.CustomData.Attach(group);
        var fluidFlow = new FluidFlow();
        Set(fluidFlow, "UnitsPerTick", FluidRate.FromLitersPerSecond(1));
        FluidDefinition.CustomData.Attach(new LambdaFactory<IBuildingConfiguration>(() => new FluidProducerConfiguration(fluidFlow)));
        typeof(BuildingDefinitionGroup).GetMethod("AddInternalVariant", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(group, new object[] { FluidDefinition });
        var ioProducerOutput = new BuildingItemOutput { Position_L = TileVector.Zero, TileDirection = TileDirection.East };
        var ioProducerConnectors = new BuildingConnectorData(new IBuildingIO[] { ioProducerOutput }, new[] { new TileVector(0, 0, 0) }, default, default, default);
        IoProducerDefinition = new BuildingDefinition(new BuildingDefinitionId("AcceptanceIoProducer"), ioProducerConnectors);
        IoProducerDefinition.CustomData.Attach(ioProducerConnectors); IoProducerDefinition.CustomData.Attach(group);
        IoProducerDefinition.CustomData.Attach(new LambdaFactory<IBuildingConfiguration>(() => new ItemProducerConfiguration()));
        typeof(BuildingDefinitionGroup).GetMethod("AddInternalVariant", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(group, new object[] { IoProducerDefinition });
        var ioBadCountConnectors = new BuildingConnectorData(new IBuildingIO[] {
            new BuildingItemOutput { Position_L = TileVector.Zero, TileDirection = TileDirection.East },
            new BuildingItemOutput { Position_L = new TileVector(0, 1, 0), TileDirection = TileDirection.East }
        }, new[] { new TileVector(0, 0, 0) }, default, default, default);
        IoBadCountDefinition = new BuildingDefinition(new BuildingDefinitionId("AcceptanceIoBadCountProducer"), ioBadCountConnectors);
        IoBadCountDefinition.CustomData.Attach(ioBadCountConnectors); IoBadCountDefinition.CustomData.Attach(group);
        IoBadCountDefinition.CustomData.Attach(new LambdaFactory<IBuildingConfiguration>(() => new ItemProducerConfiguration()));
        typeof(BuildingDefinitionGroup).GetMethod("AddInternalVariant", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(group, new object[] { IoBadCountDefinition });
        var ioBeltInput = new BuildingItemInput { Position_L = TileVector.Zero, TileDirection = TileDirection.West };
        var ioBeltOutput = new BuildingItemOutput { Position_L = TileVector.Zero, TileDirection = TileDirection.East };
        var ioBeltConnectors = new BuildingConnectorData(new IBuildingIO[] { ioBeltInput, ioBeltOutput }, new[] { new TileVector(0, 0, 0) }, default, default, default);
        IoBeltDefinition = new BuildingDefinition(new BuildingDefinitionId("AcceptanceIoBelt"), ioBeltConnectors);
        IoBeltDefinition.CustomData.Attach(ioBeltConnectors); IoBeltDefinition.CustomData.Attach(group);
        IoBeltDefinition.CustomData.Attach(new LambdaFactory<IBuildingConfiguration>(() => new LabelConfiguration()));
        typeof(BuildingDefinitionGroup).GetMethod("AddInternalVariant", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(group, new object[] { IoBeltDefinition });
        var ioTrashConnectors = new BuildingConnectorData(new IBuildingIO[] {
            new BuildingItemInput { Position_L = TileVector.Zero, TileDirection = TileDirection.West },
            new BuildingItemInput { Position_L = TileVector.Zero, TileDirection = TileDirection.East },
            new BuildingItemInput { Position_L = TileVector.Zero, TileDirection = TileDirection.North },
            new BuildingItemInput { Position_L = TileVector.Zero, TileDirection = TileDirection.South }
        }, new[] { new TileVector(0, 0, 0) }, default, default, default);
        IoTrashDefinition = new BuildingDefinition(new BuildingDefinitionId("AcceptanceIoTrash"), ioTrashConnectors);
        IoTrashDefinition.CustomData.Attach(ioTrashConnectors); IoTrashDefinition.CustomData.Attach(group);
        IoTrashDefinition.CustomData.Attach(new LambdaFactory<IBuildingConfiguration>(() => new LabelConfiguration()));
        typeof(BuildingDefinitionGroup).GetMethod("AddInternalVariant", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(group, new object[] { IoTrashDefinition });

        var ioFlow = new FluidFlow(); Set(ioFlow, "UnitsPerTick", FluidRate.FromLitersPerSecond(1));
        var ioFluidProducerConnectors = new BuildingConnectorData(new IBuildingIO[] {
            new BuildingFluidOutput { Position_L = TileVector.Zero, TileDirection = TileDirection.East }
        }, new[] { new TileVector(0, 0, 0) }, default, default, default);
        IoFluidProducerDefinition = new BuildingDefinition(new BuildingDefinitionId("AcceptanceIoFluidProducer"), ioFluidProducerConnectors);
        IoFluidProducerDefinition.CustomData.Attach(ioFluidProducerConnectors); IoFluidProducerDefinition.CustomData.Attach(group);
        IoFluidProducerDefinition.CustomData.Attach(new LambdaFactory<IBuildingConfiguration>(() => new FluidProducerConfiguration(ioFlow)));
        typeof(BuildingDefinitionGroup).GetMethod("AddInternalVariant", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(group, new object[] { IoFluidProducerDefinition });

        var ioFluidStorageConnectors = new BuildingConnectorData(new IBuildingIO[] {
            new BuildingFluidInput { Position_L = TileVector.Zero, TileDirection = TileDirection.West },
            new BuildingFluidOutput { Position_L = TileVector.Zero, TileDirection = TileDirection.East }
        }, new[] { new TileVector(0, 0, 0) }, default, default, default);
        IoFluidStorageDefinition = new BuildingDefinition(new BuildingDefinitionId("AcceptanceIoFluidStorage"), ioFluidStorageConnectors);
        IoFluidStorageDefinition.CustomData.Attach(ioFluidStorageConnectors); IoFluidStorageDefinition.CustomData.Attach(group);
        IoFluidStorageDefinition.CustomData.Attach(new LambdaFactory<IBuildingConfiguration>(() => new OfflineFluidStorageConfiguration()));
        typeof(BuildingDefinitionGroup).GetMethod("AddInternalVariant", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(group, new object[] { IoFluidStorageDefinition });

        var ioFluidBadCountConnectors = new BuildingConnectorData(new IBuildingIO[] {
            new BuildingFluidOutput { Position_L = TileVector.Zero, TileDirection = TileDirection.East },
            new BuildingFluidOutput { Position_L = new TileVector(0, 1, 0), TileDirection = TileDirection.East }
        }, new[] { new TileVector(0, 0, 0) }, default, default, default);
        IoFluidBadCountDefinition = new BuildingDefinition(new BuildingDefinitionId("AcceptanceIoFluidBadCount"), ioFluidBadCountConnectors);
        IoFluidBadCountDefinition.CustomData.Attach(ioFluidBadCountConnectors); IoFluidBadCountDefinition.CustomData.Attach(group);
        IoFluidBadCountDefinition.CustomData.Attach(new LambdaFactory<IBuildingConfiguration>(() => new FluidProducerConfiguration(ioFlow)));
        typeof(BuildingDefinitionGroup).GetMethod("AddInternalVariant", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(group, new object[] { IoFluidBadCountDefinition });

        var ioSignalProducerConnectors = new BuildingConnectorData(new IBuildingIO[] {
            new BuildingSignalOutput { Position_L = TileVector.Zero, TileDirection = TileDirection.East }
        }, new[] { new TileVector(0, 0, 0) }, default, default, default);
        IoSignalProducerDefinition = new BuildingDefinition(new BuildingDefinitionId("AcceptanceIoSignalProducer"), ioSignalProducerConnectors);
        IoSignalProducerDefinition.CustomData.Attach(ioSignalProducerConnectors); IoSignalProducerDefinition.CustomData.Attach(group);
        IoSignalProducerDefinition.CustomData.Attach(new LambdaFactory<IBuildingConfiguration>(() => new ConstantSignalConfiguration()));
        typeof(BuildingDefinitionGroup).GetMethod("AddInternalVariant", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(group, new object[] { IoSignalProducerDefinition });

        var ioSignalBadCountConnectors = new BuildingConnectorData(new IBuildingIO[] {
            new BuildingSignalOutput { Position_L = TileVector.Zero, TileDirection = TileDirection.East },
            new BuildingSignalOutput { Position_L = new TileVector(0, 1, 0), TileDirection = TileDirection.East }
        }, new[] { new TileVector(0, 0, 0) }, default, default, default);
        IoSignalBadCountDefinition = new BuildingDefinition(new BuildingDefinitionId("AcceptanceIoSignalBadCount"), ioSignalBadCountConnectors);
        IoSignalBadCountDefinition.CustomData.Attach(ioSignalBadCountConnectors); IoSignalBadCountDefinition.CustomData.Attach(group);
        IoSignalBadCountDefinition.CustomData.Attach(new LambdaFactory<IBuildingConfiguration>(() => new ConstantSignalConfiguration()));
        typeof(BuildingDefinitionGroup).GetMethod("AddInternalVariant", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(group, new object[] { IoSignalBadCountDefinition });

        bool[] ioBuildable = new bool[AcceptanceFixtureGeometry.ChunkTileWidth * AcceptanceFixtureGeometry.ChunkTileWidth];
        foreach (var point in new[] { (4, 4), (5, 4), (6, 4), (7, 4), (4, 5), (4, 6), (8, 4), (4, 7), (4, 8), (5, 5), (5, 6), (5, 7), (6, 5), (6, 6), (7, 5), (7, 6), (8, 5) }) ioBuildable[point.Item2 * AcceptanceFixtureGeometry.ChunkTileWidth + point.Item1] = true;
        var ioChunk = new IslandChunkData(new ChunkVector(0, 0, 0), Array.Empty<ChunkDirection>(), new ChunkDirection?[AcceptanceFixtureGeometry.ChunkTileWidth * AcceptanceFixtureGeometry.ChunkTileWidth], true, ioBuildable, new ChunkEdgeType[4]);
        var ioLayout = new ChunkLayoutLookup<ChunkVector, IslandChunkData>(new[] { new KeyValuePair<ChunkVector, IslandChunkData>(new ChunkVector(0, 0, 0), ioChunk) });
        IoIslandDefinition = new IslandDefinition(new IslandDefinitionId("AcceptanceIoFixtureIsland"), ioLayout);
        IoIslandDefinition.CustomData.Attach(new IslandConnectorData(Array.Empty<EntityIO<LocalChunkPivot, IIslandConnector>>(), new[] { new ChunkVector(0, 0, 0) }));
        IoIslandDefinition.CustomData.Attach(new ChunkCostProvider(ChunkLimitCurrency.Zero));
        var buildings = Empty<GameBuildings>();
        Set(buildings, "_All", new List<BuildingDefinitionGroup> { group });
        Set(buildings, "_AllDecorations", new List<BuildingDefinitionGroup>());
        var mechanics = Empty<ResearchMechanics>();
        mechanics.BuildingLayerUnlocks = new List<ResearchMechanicId> { default, default, default };
        mechanics.IslandLayerUnlocks = new List<ResearchMechanicId> { default, default, default };
        var scenario = Empty<GameScenario>(); scenario.Mechanics = mechanics;
        var mode = Empty<GameMode>(); Set(mode, "Buildings", buildings); Set(mode, "Scenario", scenario);
        var islands = Empty<GameIslands>();
        Set(islands, "DefinitionsById", new Dictionary<IslandDefinitionId, IIslandDefinition> { [island.Id] = island });
        var catalog = new FixtureIslandsCatalog(island.Id);
        Set(islands, "<CatalogPair>k__BackingField", new IslandCatalogPair(catalog, catalog));
        Set(mode, "Islands", islands);
        Player = new Player(PlayerRole.GameInternal); Player.CurrentMap = Model;
        var interaction = Empty<BaseMapInteractionMode>(); Set(interaction, "Mode", mode);
        Actions = new PlayerActionManager(Player, DispatchProxy.Create<IEventSender, QuietProxy>(), Logger, interaction);
        var colors = "urgbwyc".Select(c => (IShapeColor)new FixtureColor(c)).ToArray();
        var colorScheme = Empty<ShapeColorScheme>();
        Set(colorScheme, "<Colors>k__BackingField", colors); Set(colorScheme, "ColorByCode", colors.ToDictionary(c => c.Code));
        Set(mode, "ShapeColorScheme", colorScheme);
        ShapeIds = new ShapeIdManager();
        Shapes = new FlexibleShapeDefinitionFactory("CRSW".Select(c => (IShapeSubPart)new FixturePart(c)), colors, new ShapeHashParser(), ShapeIds);
        Registry = new ShapeRegistry(Shapes, ShapeIds);
        var fluids = new FluidRegistry(colors);
        var serializers = GameSerializerFactory.CreateSerializers(Registry, ShapeIds, fluids, colorScheme, Logger);
        var parameters = Empty<GameParameters>(); parameters.SavegameName = FixtureName;
        var save = Empty<Savegame>(); Set(save, "<Parameters>k__BackingField", parameters);
        Set(save, "<InternalUuid>k__BackingField", SavegameInternalUuid);
        Session = Empty<GameSessionOrchestrator>();
        Set(Session, "IsInitialized", true); Set(Session, "MapModel", Model); Set(Session, "Mode", mode);
        Set(Session, "<LocalPlayer>k__BackingField", Player); Set(Session, "PlayerActions", Actions); Set(Session, "Savegame", save);
        // Match the already-created native serializer set used by the offline managers;
        // the uninitialized session cannot lazily construct it from absent runtime managers.
        Set(Session, "_DataSerializers", serializers);
        Set(Session, "SimulationUpdateTask", Task.CompletedTask); Set(Session, "PredictionUpdateTask", Task.CompletedTask);
        var dependencies = new DependencyContainer();
        dependencies.Bind<IShapeDefinitionFactory>().To(Shapes); dependencies.Bind<IShapeRegistry>().To(Registry);
        Set(Session, "DependencyContainer", dependencies);
        StaticGameCoreAccessor.AssignGameSessionManagers(new GameSessionManagers(Player, save, mode, null, Registry, fluids, null, null, null, null, null, interaction, null, serializers, null));
        Routing = new FixtureSimulationRouting(this);
        if (Model.BuildingCount != 0 || Model.IslandCount != 2) throw new InvalidOperationException("native fixture map inventory mismatch");
        Console.WriteLine("actual native map, player, action manager and serializers initialized");
    }
    internal void Synchronize(GameSessionOrchestrator session)
    {
        if (!ReferenceEquals(session, Session) || !((Task)Get(session, "SimulationUpdateTask")).IsCompleted || !((Task)Get(session, "PredictionUpdateTask")).IsCompleted)
            throw new InvalidOperationException("headless host must have no pending simulation jobs");
    }
    internal ShapeItem Decode(string hash) { if (!Shapes.TryCreateShapeDefinition(hash, out var shape)) throw new ArgumentException("invalid fixture shape"); return Registry.GetItem(shape.Id); }
    internal void SettleSource(int id)
    {
        Routing.Settle(id);
    }
    internal static T Empty<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    internal static object Get(object target, string field) => target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(target);
    internal static void Set(object target, string field, object value) => target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(target, value);
    internal static int Number(object id) => Convert.ToInt32(Get(id, "Id"));
    public void Dispose() { StaticGameCoreAccessor.AssignGameSessionManagers(previousManagers); Actions?.Dispose(); Player?.Dispose(); Routing?.Dispose(); Model.Dispose(); Map.Dispose(); Layout.Dispose(); }

    private sealed class FixturePart(char code) : IShapeSubPart { public char Code => code; public bool DestroyOnFallDown => false; public bool AllowColor => true; public bool AllowChangingColor => true; }
    private sealed class FixtureColor(char code) : IShapeColor { public char Code => code; }
}

internal sealed class OfflineFluidStorageConfiguration : IBuildingConfiguration, IFluidStorageConfiguration
{
    public IStoringFluidContainerConfiguration ContainerConfig { get; } = new StoringFluidContainerConfiguration();
    public void Sync(ISerializationVisitor visitor) { }
    public bool Equals(IEntityConfiguration other) => ReferenceEquals(this, other);
}

internal sealed class FixtureIslandsCatalog : IIslandsCatalog
{
    private readonly IslandDefinitionId island;
    internal FixtureIslandsCatalog(IslandDefinitionId island) => this.island = island;
    public IEnumerable<IslandDefinitionId> IslandIds => new[] { island };
    public IEnumerable<IslandDefinitionGroupId> IslandGroupIds => Array.Empty<IslandDefinitionGroupId>();
    public bool HasIsland(IslandDefinitionId islandDefinitionId) => islandDefinitionId.Equals(island);
    public bool HasIslandGroup(IslandDefinitionGroupId islandDefinitionGroupId) => false;
    public IReadOnlyCollection<IslandDefinitionId> GetGroupedIslands(IslandDefinitionGroupId group) => Array.Empty<IslandDefinitionId>();
    public IslandDefinitionGroupId GetIslandGroup(IslandDefinitionId island) => throw new KeyNotFoundException("fixture island groups are not registered");
}

internal sealed class FixtureResources : IGameResourcesMap
{
    private readonly Dictionary<SuperChunkCoordinate, MapSuperChunk> chunks = new();
    public IEnumerable<MapSuperChunk> SuperChunks => chunks.Values;
    public IMapResourceSource GetResourceAt_GC(in GlobalChunkCoordinate point) => null;
    public void PopulateSuperChunkCachesAround(SuperChunkCoordinate point) { }
    public MapSuperChunk GetOrCreateSuperChunkAt_SC(in SuperChunkCoordinate point)
    {
        if (!chunks.TryGetValue(point, out var chunk)) chunks.Add(point, chunk = new MapSuperChunk(point));
        return chunk;
    }
}
