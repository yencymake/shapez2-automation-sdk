using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using Game.Content.Features;
using Game.Core.Coordinates;
using Game.Core.Content.Buildings;
using Game.Core.Map.Simulation;
using Game.Core.Simulation;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private const int PortFlowObservationDefaultDurationMs = 120000;
    private const int PortFlowObservationMinimumDurationMs = 1000;
    private const int PortFlowObservationMaximumDurationMs = 600000;
    private const long PortFlowObservationPruneIntervalMs = 250;
    private PortFlowObservationRun portFlowObservation;
    private long lastPortFlowObservationSweepUnixMs;

    private sealed class PortFlowObservationRun
    {
        internal readonly string Token;
        internal readonly uint[] IslandIds;
        internal readonly int DurationMs;
        internal readonly long StartedUnixMs;
        internal readonly long ExpiresUnixMs;
        internal readonly long StartedSimulationTicks;
        internal readonly Dictionary<IItemReceiver, PortFlowObservationEntry> Entries = new Dictionary<IItemReceiver, PortFlowObservationEntry>(ReferenceEqualityComparer.Instance);
        internal readonly Dictionary<int, PortFlowBuildingIdentity> Membership = new Dictionary<int, PortFlowBuildingIdentity>();
        internal GameSessionOrchestrator Session;
        internal string State = "active", EndReason, Diagnostic;
        internal long? EndedUnixMs;
        internal int ForeignHooksPreserved = 1;
        private readonly object diagnosticLock = new object();

        internal PortFlowObservationRun(string token, uint[] islandIds, int durationMs, GameSessionOrchestrator session, Ticks simulationTime)
        {
            Token = token; IslandIds = (uint[])islandIds.Clone(); DurationMs = durationMs; Session = session;
            StartedUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); ExpiresUnixMs = StartedUnixMs + durationMs;
            StartedSimulationTicks = simulationTime.Value;
        }

        internal void RecordDiagnostic(string value) { lock (diagnosticLock) Diagnostic = AppendDiagnostic(Diagnostic, value); }
    }

    private sealed class PortFlowBuildingIdentity
    {
        internal int BuildingId;
        internal uint IslandId;
        internal object Simulation;
        internal IItemReceiver[] Receivers;
    }

    private sealed class PortFlowObservationEntry
    {
        private readonly object sync = new object();
        private readonly PortFlowObservationRun run;
        private readonly Dictionary<string, long> acceptedShapes = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly Delegate[] foreignHooksBefore;
        private long acceptedTotal;

        internal readonly int BuildingId;
        internal readonly int ReceiverIndex;
        internal readonly IHookableItemReceiver Hookable;
        internal readonly PostAcceptHookDelegate Callback;

        internal PortFlowObservationEntry(PortFlowObservationRun run, int buildingId, int receiverIndex, IHookableItemReceiver hookable)
        {
            this.run = run; BuildingId = buildingId; ReceiverIndex = receiverIndex; Hookable = hookable;
            foreignHooksBefore = hookable.PostAcceptHook?.GetInvocationList() ?? Array.Empty<Delegate>();
            Callback = OnPostAccept;
        }

        internal long AcceptedTotal { get { lock (sync) return acceptedTotal; } }
        internal int ForeignHookCountBefore => foreignHooksBefore.Length;
        internal IReadOnlyDictionary<string, long> AcceptedShapes { get { lock (sync) return new Dictionary<string, long>(acceptedShapes, StringComparer.Ordinal); } }

        internal bool OwnCallbackAttached => Hookable.PostAcceptHook?.GetInvocationList().Any(callback => callback.Equals((Delegate)Callback)) == true;

        internal bool ForeignHooksPreserved
        {
            get
            {
                Delegate[] current = Hookable.PostAcceptHook?.GetInvocationList() ?? Array.Empty<Delegate>();
                current = current.Where(callback => !callback.Equals((Delegate)Callback)).ToArray();
                return current.SequenceEqual(foreignHooksBefore);
            }
        }

        internal float? AcceptedPerSecond(long startedUnixMs)
        {
            long elapsedMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - startedUnixMs;
            return elapsedMs <= 0 ? null : (float)(AcceptedTotal / (elapsedMs / 1000.0));
        }

        internal float? AcceptedPerSecond() => AcceptedPerSecond(run.StartedUnixMs);

        internal float? AcceptedPerSimulationSecond(Ticks simulationTime)
        {
            long elapsedTicks = simulationTime.Value - run.StartedSimulationTicks;
            if (elapsedTicks <= 0) return null;
            double elapsed = elapsedTicks / (double)Ticks.TicksPerSecond;
            return (float)(AcceptedTotal / elapsed);
        }

        internal void OnPostAccept(IItemReceiver receiver, IBeltItem item)
        {
            if (!ReferenceEquals(receiver, Hookable)) { run.RecordDiagnostic("post-accept callback receiver identity changed"); return; }
            try {
                string code = GetItemCode(item);
                lock (sync) {
                    acceptedTotal++;
                    acceptedShapes.TryGetValue(code, out long count);
                    acceptedShapes[code] = count + 1;
                }
            } catch (Exception error) { run.RecordDiagnostic("post-accept counter failed: " + error.GetType().Name + ": " + error.Message); }
        }
    }

    private PortFlowObservationEntry GetPortFlowObservationEntry(IItemReceiver receiver)
    {
        PortFlowObservationRun run = portFlowObservation;
        if (run == null || run.State != "active" || receiver == null) return null;
        return run.Entries.TryGetValue(receiver, out PortFlowObservationEntry entry) ? entry : null;
    }

    private void TickPortFlowObservation(GameSessionOrchestrator session)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (now - lastPortFlowObservationSweepUnixMs < PortFlowObservationPruneIntervalMs) return;
        lastPortFlowObservationSweepUnixMs = now;
        RefreshPortFlowObservation(session);
    }

    private void RefreshPortFlowObservation(GameSessionOrchestrator session)
    {
        PortFlowObservationRun run = portFlowObservation;
        if (run == null) return;
        if (run.State == "cleanup-failed") { StopPortFlowObservation(run, run.EndReason ?? "cleanup-retry"); return; }
        if (run.State != "active") return;
        if (!ReferenceEquals(session, run.Session)) { StopPortFlowObservation(run, "session-changed"); return; }
        if (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= run.ExpiresUnixMs) { StopPortFlowObservation(run, "expired"); return; }
        if (!string.IsNullOrEmpty(run.Diagnostic)) { StopPortFlowObservation(run, "callback-diagnostic"); return; }
        try {
            Dictionary<int, PortFlowBuildingIdentity> current = CapturePortFlowMembership(session, run.IslandIds);
            if (!SamePortFlowMembership(run.Membership, current)) StopPortFlowObservation(run, "simulation-membership-changed");
        } catch (Exception error) {
            run.RecordDiagnostic("membership check failed: " + error.GetType().Name + ": " + error.Message);
            StopPortFlowObservation(run, "membership-check-failed");
        }
    }

    private Dictionary<int, PortFlowBuildingIdentity> CapturePortFlowMembership(GameSessionOrchestrator session, uint[] islandIds)
    {
        var result = new Dictionary<int, PortFlowBuildingIdentity>();
        foreach (uint rawIslandId in islandIds) {
            if (!session.MapModel.TryGetIsland(new IslandId(rawIslandId), out IslandModel island)) throw new InvalidOperationException("observed island disappeared: " + rawIslandId);
            foreach (BuildingModel building in island.Buildings.OrderBy(value => value.Id.Id)) {
                object simulation = session.MapModel.Simulator.TryFindTileSimulation(building.Tile_G, out ILocalizedTileSimulation localized) ? localized?.Simulation : null;
                IItemReceiver[] receivers = simulation is IItemSimulation itemSimulation
                    ? Enumerable.Range(0, itemSimulation.NumItemReceivers).Select(itemSimulation.GetItemReceiver).ToArray()
                    : Array.Empty<IItemReceiver>();
                result.Add(building.Id.Id, new PortFlowBuildingIdentity { BuildingId = building.Id.Id, IslandId = island.Id.Id, Simulation = simulation, Receivers = receivers });
            }
        }
        return result;
    }

    private static bool SamePortFlowMembership(Dictionary<int, PortFlowBuildingIdentity> expected, Dictionary<int, PortFlowBuildingIdentity> actual)
    {
        if (expected.Count != actual.Count) return false;
        foreach (KeyValuePair<int, PortFlowBuildingIdentity> pair in expected) {
            if (!actual.TryGetValue(pair.Key, out PortFlowBuildingIdentity current)) return false;
            PortFlowBuildingIdentity previous = pair.Value;
            if (previous.BuildingId != current.BuildingId || previous.IslandId != current.IslandId || !ReferenceEquals(previous.Simulation, current.Simulation) || previous.Receivers.Length != current.Receivers.Length) return false;
            for (int index = 0; index < previous.Receivers.Length; index++) if (!ReferenceEquals(previous.Receivers[index], current.Receivers[index])) return false;
        }
        return true;
    }

    private string PortFlowObservationCommand(GameSessionOrchestrator session, string id, string op, IReadOnlyDictionary<string, string> command)
    {
        string action = GetString(command, "action", "");
        string token = GetString(command, "token", "");
        if (action is not ("start" or "status" or "stop")) throw new ArgumentException("port-flow-observation/action-must-be-start-status-or-stop");
        if (string.IsNullOrWhiteSpace(token)) throw new ArgumentException("port-flow-observation/token-is-required");
        if (action == "start") {
            RequireSession(session); RequireWriteAllowed(session, command);
            RefreshPortFlowObservation(session);
            if (portFlowObservation?.State is "active" or "cleanup-failed") throw new InvalidOperationException("port-flow-observation/already-active-or-cleanup-pending");
            if (portFlowObservation != null && string.Equals(portFlowObservation.Token, token, StringComparison.Ordinal))
                throw new InvalidOperationException("port-flow-observation/token-already-used");
            uint[] islandIds = IslandBatchContract.Parse(GetString(command, "islandIds", ""));
            if (islandIds.Length == 0) throw new ArgumentException("port-flow-observation/island-ids-required");
            int duration = GetInt(command, "durationMs", PortFlowObservationDefaultDurationMs);
            if (duration < PortFlowObservationMinimumDurationMs || duration > PortFlowObservationMaximumDurationMs)
                throw new ArgumentException("port-flow-observation/duration-ms-must-be-1000-to-600000");
            FinalizeBuildingEdit(session);
            var run = new PortFlowObservationRun(token, islandIds, duration, session, session.MapModel.Simulator.SimulationTime);
            portFlowObservation = run;
            try {
                foreach (KeyValuePair<int, PortFlowBuildingIdentity> building in CapturePortFlowMembership(session, islandIds)) {
                    run.Membership.Add(building.Key, building.Value);
                    for (int index = 0; index < building.Value.Receivers.Length; index++) {
                        if (building.Value.Receivers[index] is not IHookableItemReceiver hookable) continue;
                        if (run.Entries.ContainsKey(hookable)) continue;
                        var entry = new PortFlowObservationEntry(run, building.Key, index, hookable);
                        hookable.PostAcceptHook += entry.Callback;
                        run.Entries.Add(hookable, entry);
                    }
                }
            } catch (Exception error) {
                run.RecordDiagnostic("observer start failed: " + error.GetType().Name + ": " + error.Message);
                StopPortFlowObservation(run, "start-failed");
                throw;
            }
        } else {
            if (portFlowObservation == null || !string.Equals(portFlowObservation.Token, token, StringComparison.Ordinal))
                throw new InvalidOperationException("port-flow-observation/token-not-current");
            if (action == "stop") { RequireSession(session); RequireWriteAllowed(session, command); }
            RefreshPortFlowObservation(session);
            if (action == "stop" && (portFlowObservation.State is "active" or "cleanup-failed")) {
                StopPortFlowObservation(portFlowObservation, "requested");
            }
        }
        return BuildResponseJson(id, op, true, "port-flow observation " + portFlowObservation.State, BuildPortFlowObservationStatus(portFlowObservation).ToString(Formatting.None));
    }

    private void StopPortFlowObservation(PortFlowObservationRun run, string reason)
    {
        if (run == null || run.State is "stopped" or "expired" or "failed") return;
        string diagnostic = run.Diagnostic;
        try {
            if (run.Session != null && !NativeSessionIsDisposed(run.Session)) FinalizeBuildingEdit(run.Session);
        } catch (Exception error) { diagnostic = AppendDiagnostic(diagnostic, "synchronization before observer detach failed: " + error.GetType().Name + ": " + error.Message); }
        bool cleanupFailed = false;
        foreach (PortFlowObservationEntry entry in run.Entries.Values.ToArray()) {
            try {
                entry.Hookable.PostAcceptHook -= entry.Callback;
                if (entry.OwnCallbackAttached) { cleanupFailed = true; diagnostic = AppendDiagnostic(diagnostic, "observer callback remains attached for building " + entry.BuildingId); }
                if (!entry.ForeignHooksPreserved) run.ForeignHooksPreserved = 0;
            } catch (Exception error) {
                cleanupFailed = true; diagnostic = AppendDiagnostic(diagnostic, "observer detach failed for building " + entry.BuildingId + ": " + error.GetType().Name + ": " + error.Message);
            }
            if (!entry.OwnCallbackAttached) run.Entries.Remove(entry.Hookable);
        }
        run.EndReason = reason; run.EndedUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); run.Diagnostic = diagnostic;
        run.Membership.Clear();
        if (cleanupFailed) { run.State = "cleanup-failed"; return; }
        run.Session = null;
        run.State = reason == "expired" ? "expired" : diagnostic != null ? "failed" : "stopped";
    }

    private static string AppendDiagnostic(string existing, string value) => string.IsNullOrEmpty(existing) ? value : existing + "; " + value;

    private static JObject BuildPortFlowObservationStatus(PortFlowObservationRun run)
    {
        int hookCount = run.Entries.Values.Count(entry => entry.OwnCallbackAttached);
        var result = new JObject {
            ["token"] = run.Token, ["state"] = run.State, ["endReason"] = run.EndReason,
            ["startedUnixMs"] = run.StartedUnixMs, ["expiresUnixMs"] = run.ExpiresUnixMs, ["endedUnixMs"] = run.EndedUnixMs,
            ["durationMs"] = run.DurationMs, ["islandIds"] = new JArray(run.IslandIds),
            ["attachedReceiverCount"] = run.Entries.Count, ["hooksRemain"] = hookCount != 0,
            ["attachedHookCount"] = hookCount, ["foreignHooksPreserved"] = run.ForeignHooksPreserved != 0,
            ["callbackModuleMvid"] = typeof(PortFlowObservationEntry).GetMethod("OnPostAccept", BindingFlags.Instance | BindingFlags.NonPublic).Module.ModuleVersionId.ToString("D"),
            ["callbackMethod"] = typeof(PortFlowObservationEntry).FullName + ".OnPostAccept", ["diagnostic"] = run.Diagnostic
        };
        result["receivers"] = new JArray(run.Entries.Values.OrderBy(entry => entry.BuildingId).ThenBy(entry => entry.ReceiverIndex).Select(entry => new JObject {
            ["buildingId"] = entry.BuildingId, ["receiverIndex"] = entry.ReceiverIndex,
            ["acceptedTotal"] = entry.AcceptedTotal, ["acceptedShapes"] = JObject.FromObject(entry.AcceptedShapes),
            ["foreignHookCountBefore"] = entry.ForeignHookCountBefore, ["ownHookAttached"] = entry.OwnCallbackAttached
        }));
        return result;
    }

    private void EndPortFlowObservationForIslands(GameSessionOrchestrator session, IEnumerable<uint> islandIds, string reason)
    {
        PortFlowObservationRun run = portFlowObservation;
        if (run == null || run.State != "active" || !ReferenceEquals(run.Session, NativeBuildingSession(session))) return;
        var requested = new HashSet<uint>(islandIds);
        if (run.IslandIds.Any(requested.Contains)) StopPortFlowObservation(run, reason);
    }

    private void EndPortFlowObservationForBuilding(GameSessionOrchestrator session, int buildingId, string reason)
    {
        PortFlowObservationRun run = portFlowObservation;
        if (run == null || run.State != "active" || !ReferenceEquals(run.Session, NativeBuildingSession(session))) return;
        if (run.Membership.ContainsKey(buildingId)) StopPortFlowObservation(run, reason);
    }

    private string PortFlowCountStatusForReceiver(IItemReceiver receiver)
    {
        PortFlowObservationRun run = portFlowObservation;
        if (run == null || run.State != "active") return "observer-not-active";
        if (receiver == null) return "receiver-unavailable";
        if (run.Entries.ContainsKey(receiver)) return "observed";
        if (run.Membership.Values.Any(identity => identity.Receivers.Any(candidate => ReferenceEquals(candidate, receiver)))) return "receiver-not-hookable";
        return "observer-scope-mismatch";
    }
}
