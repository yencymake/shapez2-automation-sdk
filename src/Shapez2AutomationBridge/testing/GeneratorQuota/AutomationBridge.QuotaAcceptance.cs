using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Game.Core.Simulation;
using Game.Content.Features.Fluids;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static FluidUnit PublicSupplyThroughProvider(IFluidProvider provider, IFluid fluid, Ticks delta, out Ticks needed)
        => provider.CurrentSupply(fluid, delta, out needed);

    private string QuotaAcceptance(GameSessionOrchestrator session, string id, string op, IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session); RequireWriteAllowed(session, command);
        if (!BuildingEditInput.Boolean(command, "confirmProbe")) throw new ArgumentException("confirmProbe-is-required-for-owned-disposable-fixture-sources");
        if (generatorQuotas != null || NativeGeneratorQuotaHooks.ActiveHookCount != 0) throw new InvalidOperationException("quota acceptance requires no existing quotas");
        FinalizeBuildingEdit(session);
        int firstId = BuildingEditInput.Identifier(command, "itemBuildingId"), secondId = BuildingEditInput.Identifier(command, "secondItemBuildingId"), fluidId = BuildingEditInput.Identifier(command, "fluidBuildingId");
        if (new[] { firstId, secondId, fluidId }.Distinct().Count() != 3) throw new ArgumentException("three-distinct-owned-fixture-sources-required");
        (BuildingModel Building, object Simulation) FindSource(int number, Type expected) {
            var key = new BuildingId(number);
            if (!session.MapModel.TryGetBuilding(in key, out var building) || !session.MapModel.Simulator.TryFindTileSimulation(building.Tile_G, out var localized) || localized.Simulation?.GetType() != expected)
                throw new ArgumentException("native fixture source unavailable: " + number);
            return (building, localized.Simulation);
        }
        var first = FindSource(firstId, typeof(ItemProducerSimulation)); var second = FindSource(secondId, typeof(ItemProducerSimulation)); var fluid = FindSource(fluidId, typeof(FluidProducerSimulation));
        var a = (ItemProducerSimulation)first.Simulation; var b = (ItemProducerSimulation)second.Simulation; var f = (FluidProducerSimulation)fluid.Simulation;
        if (((ItemProducerConfiguration)first.Building.Configuration).ResourceItem == null || ((ItemProducerConfiguration)second.Building.Configuration).ResourceItem == null || f.Fluid == null)
            throw new ArgumentException("configure all disposable fixture sources before acceptance");
        var oldA = a.OutputLane.NextLane; var oldB = b.OutputLane.NextLane; var oldF = f.Next;
        var sinkA = new AcceptanceItemSink(); var sinkB = new AcceptanceItemSink(); var sinkF = new AcceptanceFluidSink();
        var checks = new JArray(); var witnesses = new JObject();
        string traceDirectory = Path.Combine(rootDirectory, "acceptance"); Directory.CreateDirectory(traceDirectory);
        string tracePath = Path.Combine(traceDirectory, id + ".trace.jsonl");
        void Check(bool success, string name) {
            File.AppendAllText(tracePath, new JObject { ["check"] = name, ["passed"] = success, ["activeHooks"] = NativeGeneratorQuotaHooks.ActiveHookCount }.ToString(Formatting.None) + Environment.NewLine);
            if (!success) throw new InvalidOperationException("quota acceptance: " + name); checks.Add(name);
        }
        JObject Issue(string operation, Dictionary<string, string> args) => JObject.Parse(ExecuteCommand(session, id + "-probe-" + checks.Count, operation, args, string.Empty));
        void Set(int number, long amount, string unit) {
            var response = Issue("generator_quota", new Dictionary<string, string> { ["action"] = "set", ["buildingId"] = number.ToString(CultureInfo.InvariantCulture), ["quantity"] = amount.ToString(CultureInfo.InvariantCulture), ["unit"] = unit, ["allowWrite"] = "true" });
            if (!(bool)response["ok"]) throw new InvalidOperationException("real quota command rejected: " + response);
        }
        void Clear(int number) {
            var response = Issue("generator_quota", new Dictionary<string, string> { ["action"] = "clear", ["buildingId"] = number.ToString(CultureInfo.InvariantCulture), ["allowWrite"] = "true" });
            if (!(bool)response["ok"]) throw new InvalidOperationException("real quota clear rejected: " + response);
        }
        NativeGeneratorQuotaHooks.Entry Entry(object simulation) => generatorQuotas.Entries[simulation];
        Ticks delta = Ticks.FromMilliSeconds(1000);
        void StepItem(ItemProducerSimulation source, int count) {
            var sink = (AcceptanceItemSink)source.OutputLane.NextLane;
            for (int i = 0; i < count; i++) { sink.Credit = 1; source.Update(Ticks.Zero, delta); }
        }
        try {
            a.ClearContent(); b.ClearContent(); a.OutputLane.NextLane = sinkA; b.OutputLane.NextLane = sinkB; f.Next = sinkF;
            Set(firstId, 0, "items"); var zero = Entry(a); StepItem(a, 4);
            Check(zero.ItemCalls > 0 && zero.Quota.Produced == 0 && sinkA.Count == 0, "actual item Update detour enforces zero quota");
            Clear(firstId); Check(NativeGeneratorQuotaHooks.ActiveHookCount == 0, "clearing last quota releases every detour");
            StepItem(a, 4); Check(sinkA.Count > 0, "native unlimited generation resumes after clear");
            a.ClearContent(); sinkA.Count = 0; sinkA.Blocked = true;
            Set(firstId, 7, "items"); var item = Entry(a); StepItem(a, 8);
            Check(item.Quota.Produced == 1 && sinkA.Count == 0, "real hooked source preserves blocked buffered item without consuming remaining quota");
            sinkA.Blocked = false; StepItem(a, 64);
            Check(item.Quota.Produced == 7 && sinkA.Count == 7 && item.Quota.Remaining == 0, "real hooked source stops at exact seven accepted new items");
            StepItem(a, 4); Check(sinkA.Count == 7, "completed real item quota stays stopped");
            StepItem(b, 4); Check(sinkB.Count > 0 && item.Quota.Produced == 7, "unbound second source retains native unlimited behavior");
            b.ClearContent(); sinkB.Count = 0; Set(secondId, 3, "items"); StepItem(b, 64); StepItem(a, 2);
            Check(sinkB.Count == 3 && Entry(b).Quota.Produced == 3 && sinkA.Count == 7, "two real source quotas remain isolated");
            bool rejected = false;
            try { Issue("undo_player_action", new Dictionary<string, string> { ["allowWrite"] = "true" }); } catch (InvalidOperationException e) when (e.Message.Contains("clear-generator-quotas-before-undo")) { rejected = true; }
            Check(rejected, "actual undo command rejects active quota ownership");
            Clear(secondId); Clear(firstId);
            Set(fluidId, 23, "fluid-units"); var flow = Entry(f);
            // This concrete call site may already have been JIT-inlined before the
            // runtime hook is installed; retain it as a diagnostic only. The
            // provider-interface helper is first invoked after hooks are active.
            FluidUnit preJitConcreteSupply = f.CurrentSupply(f.Fluid, delta, out _);
            long publicCallsAfterConcrete = System.Threading.Interlocked.Read(ref flow.PublicSupplyCalls);
            FluidUnit publicProviderSupply = PublicSupplyThroughProvider(f, f.Fluid, delta, out _);
            var privateSupply = typeof(FluidProducerSimulation).GetMethod("CurrentSupply", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(Ticks), typeof(Ticks).MakeByRefType() }, null);
            FluidUnit internalSupply = (FluidUnit)privateSupply.Invoke(f, new object[] { delta, Ticks.Zero });
            FluidRate unitsPerTick = ((IFluidProducerSimulationConfiguration)fluid.Building.Configuration).ProvidingFlow.UnitsPerTick;
            var fluidSupplyObservation = new JObject {
                ["event"] = "fluid-supply-observation-before-assertion",
                ["preJitConcreteSupplyUnits"] = preJitConcreteSupply.Units,
                ["publicHookCallsAfterConcreteDiagnostic"] = publicCallsAfterConcrete,
                ["publicProviderSupplyUnits"] = publicProviderSupply.Units,
                ["internalSupplyUnits"] = internalSupply.Units,
                ["publicSupplyHookCalls"] = System.Threading.Interlocked.Read(ref flow.PublicSupplyCalls),
                ["internalSupplyHookCalls"] = System.Threading.Interlocked.Read(ref flow.InternalSupplyCalls),
                ["quotaRemaining"] = flow.Quota.Remaining,
                ["nativeFlowUnitsPerTick"] = unitsPerTick.ToString()
            };
            File.AppendAllText(tracePath, fluidSupplyObservation.ToString(Formatting.None) + Environment.NewLine);
            witnesses["fluidSupplyObservation"] = fluidSupplyObservation;
            Check(publicProviderSupply.Units == 23 && internalSupply.Units == 23 && flow.PublicSupplyCalls > 0 && flow.InternalSupplyCalls > 0, "public provider-interface and internal native fluid supply detours cap at remaining quota");
            sinkF.Demand = 0; f.Update(Ticks.Zero, delta); Check(flow.Quota.Produced == 0, "actual fluid Update detour accounts for native backpressure");
            sinkF.Demand = 7; for (int i = 0; i < 8; i++) f.Update(Ticks.Zero, delta);
            Check(flow.FluidCalls > 0 && flow.Quota.Produced == 23 && sinkF.Count == 23, "hooked fluid pushes exactly twenty-three raw units under partial demand");
            Clear(fluidId); Set(fluidId, 11, "fluid-units"); var pull = Entry(f);
            f.Take(f.Fluid, new FluidUnit(4), delta, out _);
            Check(pull.TakeCalls > 0 && pull.Quota.Produced == 4 && pull.Quota.Remaining == 7, "native Take detour accounts for external pulls");
            rejected = false; try { f.Take(f.Fluid, new FluidUnit(8), delta, out _); } catch (InvalidOperationException e) when (e.Message.Contains("quota")) { rejected = true; }
            Check(rejected && pull.Quota.Produced == 4, "native over-quota pull rejects without changing accounting");
            Clear(fluidId); Set(firstId, 0, "items");
            ObserveGeneratorQuotaSession(NativeBuildingSession(session));
            Check(generatorQuotas != null && NativeGeneratorQuotaHooks.ActiveHookCount == NativeGeneratorQuotaContract.Methods.Length, "same actual game session retains quota owner and hooks");
            ObserveGeneratorQuotaSession(null);
            Check(generatorQuotas == null && NativeGeneratorQuotaHooks.ActiveHookCount == 0, "actual session-change observer releases quota owner and hooks");
            string scopedRoot = Path.Combine(rootDirectory, "acceptance", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scopedRoot); File.WriteAllText(Path.Combine(scopedRoot, TestSaveProfile.FileName), RequiredTestSaveName);
            var scoped = new AutomationBridge(logger, scopedRoot, scopedSession => FinalizeBuildingEdit(scopedSession));
            try {
                GameSessionOrchestrator actualSession = NativeBuildingSession(session);
                scoped.GeneratorQuota(actualSession, id + "-menu-tick", "generator_quota", new Dictionary<string, string> { ["action"] = "set", ["buildingId"] = firstId.ToString(CultureInfo.InvariantCulture), ["quantity"] = "0", ["unit"] = "items", ["allowWrite"] = "true" });
                Check(NativeGeneratorQuotaHooks.ActiveHookCount == NativeGeneratorQuotaContract.Methods.Length, "disposable bridge owns complete real hook set");
                scoped.Tick((MainMenuOrchestrator)null, 0f);
                Check(scoped.generatorQuotas == null && NativeGeneratorQuotaHooks.ActiveHookCount == 0, "actual public main-menu Tick releases quota hooks after session end");
                scoped.GeneratorQuota(actualSession, id + "-dispose", "generator_quota", new Dictionary<string, string> { ["action"] = "set", ["buildingId"] = firstId.ToString(CultureInfo.InvariantCulture), ["quantity"] = "0", ["unit"] = "items", ["allowWrite"] = "true" });
                Check(NativeGeneratorQuotaHooks.ActiveHookCount == NativeGeneratorQuotaContract.Methods.Length, "quota hooks rearm after main-menu Tick release");
            }
            finally { scoped.Dispose(); }
            Check(NativeGeneratorQuotaHooks.ActiveHookCount == 0, "actual bridge Dispose releases complete hook set");
            long afterDispose = sinkA.Count; StepItem(a, 4); Check(sinkA.Count > afterDispose, "native source operates after bridge disposal");
            witnesses["itemUpdate"] = item.ItemCalls; witnesses["fluidUpdate"] = flow.FluidCalls;
            witnesses["publicSupply"] = flow.PublicSupplyCalls; witnesses["internalSupply"] = flow.InternalSupplyCalls; witnesses["take"] = pull.TakeCalls;
        }
        finally {
            ClearGeneratorQuotas(); a.OutputLane.NextLane = oldA; b.OutputLane.NextLane = oldB; f.Next = oldF;
        }
        var result = new JObject { ["scenario"] = "native-generator-quota-hooks-v1", ["checks"] = checks, ["hookWitnesses"] = witnesses,
            ["itemQuota"] = 7, ["fluidQuotaUnits"] = 23, ["allHooksReleased"] = NativeGeneratorQuotaHooks.ActiveHookCount == 0, ["saveInvoked"] = false };
        return BuildResponseJson(id, op, true, "real native quota hooks and lifecycle verified on disposable fixture sources", result.ToString(Formatting.None));
    }
    private sealed class AcceptanceItemSink : IItemReceiver
    {
        internal bool Blocked; internal long Count; internal int Credit;
        public Steps MaxStep_S => Blocked || Credit == 0 ? Steps.Zero : LaneConstants.ItemSpacing;
        public bool CanAcceptItem(IBeltItem item) => !Blocked && Credit > 0;
        public void HandOverItem(IBeltItem item, Ticks residual) { if (Blocked || Credit == 0) throw new InvalidOperationException("blocked acceptance receiver"); Credit--; Count++; }
    }
    private sealed class AcceptanceFluidSink : IFluidReceiver
    {
        internal long Demand, Count;
        public IFluid Fluid => null;
        public FluidPriority ConsumptionPriority => FluidPriority.Primary;
        public FluidUnit CurrentDemand(IFluid fluid, Ticks delta, out Ticks needed) { needed = delta; return new FluidUnit(Demand); }
        public void Give(IFluid fluid, FluidUnit amount, Ticks delta, out Ticks needed) { needed = delta; if (amount.Units < 0 || amount.Units > Demand) throw new InvalidOperationException("acceptance fluid demand exceeded"); Count += amount.Units; }
    }
}
