using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private NativeGeneratorQuotaHooks generatorQuotas;
    private GameSessionOrchestrator generatorQuotaSession;
    private void FinalizeGeneratorQuotaOwner(GameSessionOrchestrator owner)
    {
        if (owner != null && !NativeSessionIsDisposed(owner)) FinalizeBuildingEdit(owner);
    }

    private void ObserveGeneratorQuotaSession(GameSessionOrchestrator session)
    {
        GameSessionOrchestrator actual = NativeBuildingSession(session);
        if (generatorQuotas != null && !ReferenceEquals(actual, generatorQuotaSession)) {
            FinalizeGeneratorQuotaOwner(generatorQuotaSession);
            ClearGeneratorQuotas();
        }
    }

    private void ClearGeneratorQuotas()
    {
        generatorQuotas?.Dispose();
        generatorQuotas = null;
        generatorQuotaSession = null;
    }

    private void RequireNoGeneratorQuota(int buildingId)
    {
        if (generatorQuotas != null && generatorQuotas.Entries.Values.Any(e => e.BuildingId == buildingId))
            throw new InvalidOperationException("clear-generator-quota-before-editing-building");
    }

    private string GeneratorQuota(GameSessionOrchestrator session, string id, string op, IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        string action = GetString(command, "action", "");
        if (action != "set" && action != "status" && action != "clear") throw new ArgumentException("quota-action-must-be-set-status-or-clear");
        bool dryRun = BuildingEditInput.Boolean(command, "dryRun");
        BuildingEditInput.Boolean(command, "allowWrite");
        if (action != "status" && !dryRun) RequireWriteAllowed(session, command);
        if (!command.ContainsKey("buildingId")) throw new ArgumentException("buildingId-is-required");
        int number = BuildingEditInput.Identifier(command, "buildingId");
        var entry = generatorQuotas?.Entries.Values.SingleOrDefault(e => e.BuildingId == number);
        var data = new JObject { ["buildingId"] = number, ["action"] = action, ["dryRun"] = dryRun, ["controlPath"] = "fixture-only" };
        if (action == "status") {
            data["armed"] = entry != null;
            data["quota"] = entry?.Quota.Snapshot();
            if (entry != null) {
                var checkId = new BuildingId(number);
                data["bindingValid"] = session.MapModel.TryGetBuilding(in checkId, out BuildingModel current) &&
                    ReferenceEquals(current.Configuration, entry.Configuration) && session.MapModel.Simulator.TryFindTileSimulation(current.Tile_G, out var localized) && ReferenceEquals(localized.Simulation, entry.Simulation);
                data["hookCalls"] = new JObject {
                    ["itemUpdate"] = System.Threading.Interlocked.Read(ref entry.ItemCalls),
                    ["fluidUpdate"] = System.Threading.Interlocked.Read(ref entry.FluidCalls),
                    ["publicSupply"] = System.Threading.Interlocked.Read(ref entry.PublicSupplyCalls),
                    ["internalSupply"] = System.Threading.Interlocked.Read(ref entry.InternalSupplyCalls),
                    ["take"] = System.Threading.Interlocked.Read(ref entry.TakeCalls)
                };
            }
        }
        else if (action == "clear") {
            if (entry == null) throw new ArgumentException("generator-quota-not-armed");
            data["quota"] = entry.Quota.Snapshot();
            if (!dryRun) {
                FinalizeBuildingEdit(session);
                generatorQuotas.Entries.Remove(entry.Simulation);
                if (generatorQuotas.Entries.Count == 0) ClearGeneratorQuotas();
            }
            data["cleared"] = !dryRun;
        }
        else {
            if (entry != null) throw new InvalidOperationException("generator-quota-already-armed; clear-before-rearming");
            var buildingId = new BuildingId(number);
            if (!session.MapModel.TryGetBuilding(in buildingId, out BuildingModel building)) throw new ArgumentException("building-not-found");
            bool fluid = building.Configuration is FluidProducerConfiguration;
            if (!fluid && building.Configuration is not ItemProducerConfiguration) throw new ArgumentException("building-is-not-a-supported-generator");
            if (!command.TryGetValue("quantity", out string quantity) || !command.TryGetValue("unit", out string unit)) throw new ArgumentException("quantity-and-unit-are-required");
            var quota = new NativeGeneratorQuota(NativeGeneratorQuota.ParseQuantity(quantity, unit, fluid), fluid);
            if (!dryRun) FinalizeBuildingEdit(session);
            if (!session.MapModel.Simulator.TryFindTileSimulation(building.Tile_G, out var localized) || localized.Simulation == null)
                throw new InvalidOperationException("generator-native-simulation-unavailable");
            object simulation = localized.Simulation;
            if ((!fluid && simulation.GetType() != typeof(ItemProducerSimulation)) || (fluid && simulation.GetType() != typeof(FluidProducerSimulation)))
                throw new InvalidOperationException("generator-native-simulation-type-mismatch");
            var field = simulation.GetType().GetField("Config", BindingFlags.Instance | BindingFlags.NonPublic);
            if (!ReferenceEquals(field?.GetValue(simulation), building.Configuration)) throw new InvalidOperationException("generator-native-configuration-reference-mismatch");
            if (!dryRun) {
                generatorQuotas ??= new NativeGeneratorQuotaHooks();
                generatorQuotaSession = NativeBuildingSession(session);
                generatorQuotas.Entries.Add(simulation, new NativeGeneratorQuotaHooks.Entry { BuildingId = number, Configuration = building.Configuration, Simulation = simulation, Quota = quota });
            }
            data["armed"] = !dryRun;
            data["quota"] = quota.Snapshot();
        }
        return BuildResponseJson(id, op, true, "generator quota", data.ToString(Formatting.None));
    }
}
