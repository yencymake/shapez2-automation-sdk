using System.Reflection;
using Game.Core.Coordinates;
using Game.Core.Map.Simulation;
using Game.Core.Map.Simulation.Clustering;
using Game.Core.Map.Simulation.Systems;
using Game.Core.Simulation;
using Game.Content.Features;
using Game.Content.Features.Fluids;
using Game.Content.Features.Signals.Simulation;
using Game.Content.BuildingPath;
using Game.Content.BuildingPath.Simulation;

// Host-owned routing and factory inputs only. Native MapModel raises the
// lifecycle events; native producer factories/constructors own simulation/state.
internal sealed class FixtureSimulationRouting
{
    internal sealed record Source(BuildingModel Building, object Simulation, object Localized);
    internal readonly Dictionary<int, Source> Sources = new();
    private readonly OfflineBuildingWorld world;
    private readonly SimulationGraph graph;
    internal FixtureSimulationRouting(OfflineBuildingWorld world)
    {
        this.world = world;
        ((IBuildingModelAccessor)world.Model).OnBuildingAdded.Register(Register);
        ((IBuildingModelAccessor)world.Model).OnBeforeBuildingRemoved.Register(Remove);
        var tiles = DispatchProxy.Create<ITileSimulationSystem, TileRoutingProxy>();
        ((TileRoutingProxy)(object)tiles).Owner = this;
        graph = new SimulationGraph(new Ticks(100), false, world.Logger);
        var simulator = OfflineBuildingWorld.Empty<Simulator>();
        OfflineBuildingWorld.Set(simulator, "SimulationGraph", graph);
        OfflineBuildingWorld.Set(simulator, "Systems", Array.Empty<ISimulationSystem>());
        OfflineBuildingWorld.Set(simulator, "TileBasedSystems", new List<ITileSimulationSystem> { tiles });
        OfflineBuildingWorld.Set(simulator, "ChunkBasedSystems", new List<IChunkSimulationSystem>());
        OfflineBuildingWorld.Set(world.Model, "<Simulator>k__BackingField", simulator);
        if (OfflineBuildingWorld.Get(world.Model.Simulator, "ChunkBasedSystems") == null || OfflineBuildingWorld.Get(world.Model.Simulator, "TileBasedSystems") == null)
            throw new InvalidOperationException("native offline simulator system registries were not initialized");
    }
    private void Register(BuildingModel building)
    {
        object simulation;
        BuildingInstance nativeBuilding = (BuildingInstance)OfflineBuildingWorld.Get(OfflineBuildingWorld.Get(building, "Instance"), "Instance");
        if (ReferenceEquals(building.Definition, world.IoBeltDefinition)) {
            var path = new ConveyorPathSimulation(new ConveyorPathSimulationState(), CreateBeltSpeed());
            var localizedPath = new ConnectableConveyorSimulation(new List<BuildingInstance> { nativeBuilding }, path);
            Sources.Add(OfflineBuildingWorld.Number(building.Id), new Source(building, path, localizedPath));
            return;
        }
        if (ReferenceEquals(building.Definition, world.IoTrashDefinition)) {
            var trashState = building.State.Is<TrashSimulationState>(out var oldTrash) ? oldTrash : building.State.New<TrashSimulationState>();
            simulation = new TrashSimulation(trashState, CreateBeltSpeed());
            Sources.Add(OfflineBuildingWorld.Number(building.Id), new Source(building, simulation, new ConnectableBuildingSimulation(nativeBuilding, (ISimulation)simulation)));
            return;
        }
        if (building.Configuration is ItemProducerConfiguration item) {
            var state = building.State.Is<ItemProducerSimulationState>(out var old) ? old : building.State.New<ItemProducerSimulationState>();
            simulation = new ItemProducerSimulationFactory(CreateBeltSpeed()).Produce(item, state);
            if (ReferenceEquals(building.Definition, world.IoProducerDefinition) || ReferenceEquals(building.Definition, world.IoBadCountDefinition)) {
                Sources.Add(OfflineBuildingWorld.Number(building.Id), new Source(building, simulation, new ConnectableBuildingSimulation(nativeBuilding, (ISimulation)simulation)));
                return;
            }
        }
        else if (building.Configuration is FluidProducerConfiguration fluid) {
            simulation = new FluidProducerSimulationFactory().Produce(fluid);
            if (ReferenceEquals(building.Definition, world.IoFluidProducerDefinition) || ReferenceEquals(building.Definition, world.IoFluidBadCountDefinition)) {
                Sources.Add(OfflineBuildingWorld.Number(building.Id), new Source(building, simulation, new ConnectableBuildingSimulation(nativeBuilding, (ISimulation)simulation)));
                return;
            }
        }
        else if (building.Configuration is OfflineFluidStorageConfiguration storage) {
            var state = building.State.Is<FluidStorageSimulationState>(out var oldStorage) ? oldStorage : building.State.New<FluidStorageSimulationState>();
            simulation = new FluidStorageSimulationFactory(storage).Produce(state);
            Sources.Add(OfflineBuildingWorld.Number(building.Id), new Source(building, simulation, new ConnectableBuildingSimulation(nativeBuilding, (ISimulation)simulation)));
            return;
        }
        else if (building.Configuration is ConstantSignalConfiguration signal) {
            simulation = new ConstantSignalSimulationFactory().Produce(signal);
            Sources.Add(OfflineBuildingWorld.Number(building.Id), new Source(building, simulation, new ConnectableBuildingSimulation(nativeBuilding, (ISimulation)simulation)));
            return;
        }
        else return;
        Sources.Add(OfflineBuildingWorld.Number(building.Id), new Source(building, simulation, null));
    }
    private static BeltSpeed CreateBeltSpeed()
    {
        var rate = (StepRate)Activator.CreateInstance(typeof(StepRate), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new object[] { 37800 }, null);
        return new BeltSpeed { StepsPerTick = rate };
    }
    private void Remove(BuildingModel building) => Sources.Remove(OfflineBuildingWorld.Number(building.Id));
    internal void Settle(int id)
    {
        var source = (ItemProducerSimulation)Sources[id].Simulation;
        source.Update(Ticks.Zero, Ticks.FromMilliSeconds(1000));
    }
    internal void Dispose() => graph.Dispose();
    internal bool Lookup(GlobalTileCoordinate position, out ILocalizedTileSimulation result)
    {
        var source = Sources.Values.SingleOrDefault(s => s.Building.Tile_G.Equals(position));
        if (source == null) { result = null; return false; }
        if (source.Localized is ILocalizedTileSimulation nativeLocalized) { result = nativeLocalized; return true; }
        result = DispatchProxy.Create<ILocalizedTileSimulation, LocalizedProxy>();
        ((LocalizedProxy)(object)result).Source = source;
        return true;
    }
}
public class TileRoutingProxy : DispatchProxy
{
    internal FixtureSimulationRouting Owner;
    protected override object Invoke(MethodInfo method, object[] args)
    {
        if (method.Name != "TryGetTileSimulation") throw new InvalidOperationException("headless tile routing does not implement " + method);
        bool found = Owner.Lookup((GlobalTileCoordinate)args[0], out var simulation); args[1] = simulation; return found;
    }
}
public class LocalizedProxy : DispatchProxy
{
    internal FixtureSimulationRouting.Source Source;
    protected override object Invoke(MethodInfo method, object[] args) => method.Name == "get_Simulation" ? Source.Simulation : throw new InvalidOperationException("headless localized fixture does not implement " + method);
}
