using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using Core.Events;
using Game.Core.Coordinates;
using Game.Interaction.EntitiesPlacement;
using Game.Placement.Data;
using UnityEngine;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private readonly PlacementEventObserver placementEventObserver = new PlacementEventObserver();

    private string StartPlacementObservation(GameSessionOrchestrator session, string id, string op)
    {
        RequireSession(session);
        string observationId = placementEventObserver.Start(session);
        return BuildResponseJson(id, op, ok: true, message: "native placement event observation started", dataJson:
            "{\"observationId\":" + Quote(observationId) + ",\"bridgeProcessId\":" + bridgeProcessId.ToString(CultureInfo.InvariantCulture) +
            ",\"savegameInternalUuid\":" + Quote(session.Savegame?.InternalUuid ?? string.Empty) + "}");
    }

    private string ReadPlacementObservation(GameSessionOrchestrator session, string id, string op)
    {
        RequireSession(session);
        if (!placementEventObserver.TryRead(session, out string snapshot, out string error))
            return BuildResponseJson(id, op, ok: false, message: error, dataJson: snapshot);
        return BuildResponseJson(id, op, ok: true, message: "native placement event observation snapshot", dataJson: snapshot);
    }

    private string StopPlacementObservation(GameSessionOrchestrator session, string id, string op)
    {
        RequireSession(session);
        string snapshot = placementEventObserver.Stop(session, out bool cleanupComplete);
        return BuildResponseJson(id, op, ok: cleanupComplete, message: cleanupComplete
            ? "native placement event observation stopped"
            : "native placement event observation cleanup failed", dataJson: snapshot);
    }

    private sealed class PlacementEventObserver
    {
        private const int MaximumExecutionEvents = 16;
        private const int MaximumDataSnapshots = 64;
        private const int MaximumPublicSnapshotDepth = 6;
        private const int MaximumPublicSnapshotItems = 10000;

        private GameSessionOrchestrator session;
        private EntityPlacementRunner runner;
        private IEntityPlacer activePlacer;
        private IEntityPlacer lastEndedPlacer;
        private Action<IEntityPlacer> onStart;
        private Action<IEntityPlacer> onEnd;
        private Action<IPlacementData, PlacementInputHolder> onDataChanged;
        private Action onValid;
        private Action onInvalid;
        private Action onUnexpectedError;
        private bool startRegistered;
        private bool endRegistered;
        private bool dataChangedRegistered;
        private bool validRegistered;
        private bool invalidRegistered;
        private bool unexpectedErrorRegistered;
        private string observationId;
        private string lastDataSnapshot;
        private string observerError;
        private readonly List<string> executionEvents = new List<string>();
        private int startedPlacerCount;
        private int endedPlacerCount;
        private int dataChangedCount;
        private bool isActive;
        private bool cleanupAttempted;
        private bool eventLimitExceeded;

        internal string Start(GameSessionOrchestrator currentSession)
        {
            if (isActive) throw new InvalidOperationException("a placement event observation is already active");
            EntityPlacementRunner currentRunner = currentSession.PlayerInteractionOrchestrator?.EntityPlacementRunner;
            if (currentRunner == null) throw new InvalidOperationException("native entity placement runner is unavailable");
            if (currentRunner.TryGetCurrentPlacer(out IEntityPlacer currentPlacer) && currentPlacer != null)
                throw new InvalidOperationException("placement observation must start while no placer is active");

            session = currentSession;
            runner = currentRunner;
            isActive = true;
            cleanupAttempted = false;
            lastDataSnapshot = null;
            observerError = null;
            executionEvents.Clear();
            startedPlacerCount = 0;
            endedPlacerCount = 0;
            dataChangedCount = 0;
            eventLimitExceeded = false;
            activePlacer = null;
            lastEndedPlacer = null;
            observationId = Guid.NewGuid().ToString("N");
            onStart = OnStart;
            onEnd = OnEnd;
            onDataChanged = OnDataChanged;
            onValid = () => RecordExecution("valid");
            onInvalid = () => RecordExecution("invalid");
            onUnexpectedError = () => RecordExecution("unexpected-error");
            try
            {
                Register(currentRunner.OnStartPlacement, onStart, ref startRegistered);
                Register(currentRunner.OnEndPlacement, onEnd, ref endRegistered);
                Register(currentRunner.OnPlacementDataChanged, onDataChanged, ref dataChangedRegistered);
                Register(currentRunner.OnExecuteValidPlacement, onValid, ref validRegistered);
                Register(currentRunner.OnExecuteInvalidPlacement, onInvalid, ref invalidRegistered);
                Register(currentRunner.OnPlacementFailsToExecuteDueToUnexpectedErrors, onUnexpectedError, ref unexpectedErrorRegistered);
            }
            catch (Exception error)
            {
                string cleanupFailure = Detach();
                if (cleanupFailure.Length > 0) observerError = "registration cleanup failed: " + cleanupFailure;
                isActive = cleanupFailure.Length > 0;
                cleanupAttempted = cleanupFailure.Length > 0;
                if (cleanupFailure.Length == 0)
                {
                    session = null;
                    runner = null;
                }
                throw new InvalidOperationException("native placement observation registration failed" +
                    (cleanupFailure.Length == 0 ? string.Empty : "; cleanup failed: " + cleanupFailure), error);
            }
            return observationId;
        }

        internal void Tick(GameSessionOrchestrator currentSession)
        {
            if (!isActive || ReferenceEquals(session, currentSession)) return;
            observerError ??= "game session changed while placement observation was active";
            EndSession("session-changed");
        }

        internal string EndSession(string reason, bool retry = false)
        {
            if (runner == null || (cleanupAttempted && !retry)) return string.Empty;
            string cleanupFailure = Detach();
            if (cleanupFailure.Length > 0)
                observerError = string.IsNullOrEmpty(observerError) ? cleanupFailure : observerError + "; cleanup failed: " + cleanupFailure;
            isActive = false;
            cleanupAttempted = cleanupFailure.Length > 0;
            activePlacer = null;
            lastEndedPlacer = null;
            if (cleanupFailure.Length == 0)
            {
                session = null;
                runner = null;
            }
            return cleanupFailure;
        }

        internal bool TryRead(GameSessionOrchestrator currentSession, out string snapshot, out string error)
        {
            if (!isActive)
            {
                snapshot = BuildSnapshot(currentSession);
                error = "no active native placement event observation";
                return false;
            }
            if (!ReferenceEquals(session, currentSession))
            {
                Tick(currentSession);
                snapshot = BuildSnapshot(currentSession);
                error = "placement observation belongs to a different game session";
                return false;
            }
            snapshot = BuildSnapshot(currentSession);
            error = observerError ?? string.Empty;
            return error.Length == 0;
        }

        internal string Stop(GameSessionOrchestrator currentSession, out bool cleanupComplete)
        {
            if (!isActive)
            {
                if (runner != null)
                {
                    cleanupAttempted = false;
                    string retryFailure = EndSession("explicit-stop", retry: true);
                    cleanupComplete = retryFailure.Length == 0 &&
                        !startRegistered && !endRegistered && !dataChangedRegistered &&
                        !validRegistered && !invalidRegistered && !unexpectedErrorRegistered &&
                        string.IsNullOrEmpty(observerError);
                    return BuildSnapshot(currentSession);
                }
                cleanupComplete = false;
                return BuildSnapshot(currentSession);
            }
            if (!ReferenceEquals(session, currentSession))
            {
                Tick(currentSession);
                cleanupComplete = false;
                return BuildSnapshot(currentSession);
            }
            string cleanupFailure = Detach();
            if (cleanupFailure.Length > 0)
                observerError = string.IsNullOrEmpty(observerError) ? cleanupFailure : observerError + "; cleanup failed: " + cleanupFailure;
            cleanupComplete = cleanupFailure.Length == 0 && string.IsNullOrEmpty(observerError);
            isActive = false;
            cleanupAttempted = cleanupFailure.Length > 0;
            activePlacer = null;
            lastEndedPlacer = null;
            string result = BuildSnapshot(currentSession);
            if (cleanupFailure.Length == 0)
            {
                session = null;
                runner = null;
            }
            return result;
        }

        private static void Register(IEvent gameEvent, Action callback, ref bool registered)
        {
            if (gameEvent.IsRegistered(callback)) throw new InvalidOperationException("placement observer callback was already registered");
            if (!gameEvent.TryRegister(callback)) throw new InvalidOperationException("placement observer callback registration was rejected");
            registered = true;
        }

        private static void Register<T>(IEvent<T> gameEvent, Action<T> callback, ref bool registered)
        {
            if (gameEvent.IsRegistered(callback)) throw new InvalidOperationException("placement observer callback was already registered");
            if (!gameEvent.TryRegister(callback)) throw new InvalidOperationException("placement observer callback registration was rejected");
            registered = true;
        }

        private static void Register<T0, T1>(IEvent<T0, T1> gameEvent, Action<T0, T1> callback, ref bool registered)
        {
            if (gameEvent.IsRegistered(callback)) throw new InvalidOperationException("placement observer callback was already registered");
            if (!gameEvent.TryRegister(callback)) throw new InvalidOperationException("placement observer callback registration was rejected");
            registered = true;
        }

        private void OnStart(IEntityPlacer started)
        {
            Guard(() =>
            {
                startedPlacerCount++;
                if (activePlacer != null && !ReferenceEquals(activePlacer, started))
                    throw new InvalidOperationException("a second placer started before the observed placer ended");
                activePlacer = started;
                lastEndedPlacer = null;
            });
        }

        private void OnEnd(IEntityPlacer ended)
        {
            Guard(() =>
            {
                if (!ReferenceEquals(activePlacer, ended))
                    throw new InvalidOperationException("a different placer ended than the observer tracked");
                endedPlacerCount++;
                lastEndedPlacer = ended;
                activePlacer = null;
            });
        }

        private void OnDataChanged(IPlacementData data, PlacementInputHolder inputHolder)
        {
            Guard(() =>
            {
                if (data is not FlatPlacementData flat)
                    throw new InvalidOperationException("observed placement data is not the audited FlatPlacementData type");
                if (runner == null)
                    throw new InvalidOperationException("placement data event arrived after its runner was detached");
                if (!runner.TryGetCurrentPlacer(out IEntityPlacer currentPlacer, out IPlacementData currentData) || currentPlacer == null)
                {
                    // EntityPlacementRunner clears its pooled FlatPlacementData and raises one final data event
                    // after nulling CurrentPlacer but before OnEndPlacement. Keep the preceding deep copy.
                    if (activePlacer != null) return;
                    throw new InvalidOperationException("placement data changed without an owned placer");
                }
                if (activePlacer == null) activePlacer = currentPlacer;
                if (!ReferenceEquals(currentPlacer, activePlacer) || !ReferenceEquals(currentData, data))
                    throw new InvalidOperationException("placement data event did not match the currently owned placer and data");
                if (!inputHolder.TryAs(out IBlueprintInput<GlobalChunkCoordinate> blueprintInput))
                    throw new InvalidOperationException("observed placement input is not a global-coordinate blueprint input");
                dataChangedCount++;
                if (dataChangedCount > MaximumDataSnapshots)
                {
                    eventLimitExceeded = true;
                    throw new InvalidOperationException("placement event observation reached its declared data snapshot limit");
                }
                var actionable = (IActionablePlacementInput)blueprintInput;
                lastDataSnapshot = CaptureDataSnapshot(flat, blueprintInput, actionable);
            });
        }

        private void RecordExecution(string outcome)
        {
            Guard(() =>
            {
                IEntityPlacer observedPlacer = activePlacer ?? lastEndedPlacer;
                if (observedPlacer == null || string.IsNullOrEmpty(lastDataSnapshot))
                    throw new InvalidOperationException("native placement result has no matching active placer or processed data snapshot");
                if (executionEvents.Count >= MaximumExecutionEvents)
                {
                    eventLimitExceeded = true;
                    throw new InvalidOperationException("placement event observation reached its declared event limit");
                }
                var builder = new StringBuilder("{");
                AppendJsonProperty(builder, "sequence", executionEvents.Count + 1, trailingComma: true);
                AppendJsonProperty(builder, "outcome", outcome, trailingComma: true);
                AppendJsonProperty(builder, "capturedUnixMs", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), trailingComma: true);
                AppendJsonProperty(builder, "frameNumber", Time.frameCount, trailingComma: true);
                AppendJsonProperty(builder, "placerType", observedPlacer.GetType().FullName ?? observedPlacer.GetType().Name, trailingComma: true);
                AppendJsonProperty(builder, "islandCountAfterSchedule", session.MapModel.IslandCount, trailingComma: true);
                AppendJsonProperty(builder, "buildingCountAfterSchedule", session.MapModel.BuildingCount, trailingComma: true);
                AppendJsonProperty(builder, "undoStackCountAfterSchedule", session.PlayerActions.UndoStack.Count, trailingComma: true);
                AppendJsonProperty(builder, "redoStackCountAfterSchedule", session.PlayerActions.RedoStack.Count, trailingComma: true);
                builder.Append("\"processedData\":").Append(lastDataSnapshot).Append('}');
                executionEvents.Add(builder.ToString());
            });
        }

        private string Detach()
        {
            if (runner == null) return string.Empty;
            var failures = new List<string>();
            Unregister(runner.OnStartPlacement, onStart, ref startRegistered, "start", failures);
            Unregister(runner.OnEndPlacement, onEnd, ref endRegistered, "end", failures);
            Unregister(runner.OnPlacementDataChanged, onDataChanged, ref dataChangedRegistered, "data-changed", failures);
            Unregister(runner.OnExecuteValidPlacement, onValid, ref validRegistered, "valid", failures);
            Unregister(runner.OnExecuteInvalidPlacement, onInvalid, ref invalidRegistered, "invalid", failures);
            Unregister(runner.OnPlacementFailsToExecuteDueToUnexpectedErrors, onUnexpectedError, ref unexpectedErrorRegistered, "unexpected-error", failures);
            return string.Join(";", failures);
        }

        private static void Unregister<T>(IEvent<T> gameEvent, Action<T> callback, ref bool registered, string name, List<string> failures)
        {
            if (!registered) return;
            try
            {
                if (!gameEvent.TryUnregister(callback) && gameEvent.IsRegistered(callback))
                    failures.Add(name + ":callback-not-removed");
                registered = gameEvent.IsRegistered(callback);
                if (registered) failures.Add(name + ":callback-still-registered");
            }
            catch (Exception error) { failures.Add(name + ":" + error.GetType().Name + ":" + error.Message); }
        }

        private static void Unregister<T0, T1>(IEvent<T0, T1> gameEvent, Action<T0, T1> callback, ref bool registered, string name, List<string> failures)
        {
            if (!registered) return;
            try
            {
                if (!gameEvent.TryUnregister(callback) && gameEvent.IsRegistered(callback))
                    failures.Add(name + ":callback-not-removed");
                registered = gameEvent.IsRegistered(callback);
                if (registered) failures.Add(name + ":callback-still-registered");
            }
            catch (Exception error) { failures.Add(name + ":" + error.GetType().Name + ":" + error.Message); }
        }

        private static void Unregister(IEvent gameEvent, Action callback, ref bool registered, string name, List<string> failures)
        {
            if (!registered) return;
            try
            {
                if (!gameEvent.TryUnregister(callback) && gameEvent.IsRegistered(callback))
                    failures.Add(name + ":callback-not-removed");
                registered = gameEvent.IsRegistered(callback);
                if (registered) failures.Add(name + ":callback-still-registered");
            }
            catch (Exception error) { failures.Add(name + ":" + error.GetType().Name + ":" + error.Message); }
        }

        private string BuildSnapshot(GameSessionOrchestrator currentSession)
        {
            var builder = new StringBuilder("{");
            AppendJsonProperty(builder, "observationId", observationId ?? string.Empty, trailingComma: true);
            AppendJsonProperty(builder, "active", isActive, trailingComma: true);
            AppendJsonProperty(builder, "sessionMatches", ReferenceEquals(session, currentSession), trailingComma: true);
            AppendJsonProperty(builder, "observerError", observerError ?? string.Empty, trailingComma: true);
            AppendJsonProperty(builder, "eventLimitExceeded", eventLimitExceeded, trailingComma: true);
            AppendJsonProperty(builder, "startCallbackRegistered", startRegistered, trailingComma: true);
            AppendJsonProperty(builder, "endCallbackRegistered", endRegistered, trailingComma: true);
            AppendJsonProperty(builder, "dataChangedCallbackRegistered", dataChangedRegistered, trailingComma: true);
            AppendJsonProperty(builder, "validCallbackRegistered", validRegistered, trailingComma: true);
            AppendJsonProperty(builder, "invalidCallbackRegistered", invalidRegistered, trailingComma: true);
            AppendJsonProperty(builder, "unexpectedErrorCallbackRegistered", unexpectedErrorRegistered, trailingComma: true);
            AppendJsonProperty(builder, "startedPlacerCount", startedPlacerCount, trailingComma: true);
            AppendJsonProperty(builder, "endedPlacerCount", endedPlacerCount, trailingComma: true);
            AppendJsonProperty(builder, "dataChangedCount", dataChangedCount, trailingComma: true);
            AppendJsonProperty(builder, "dataSnapshotAvailable", !string.IsNullOrEmpty(lastDataSnapshot), trailingComma: true);
            if (!string.IsNullOrEmpty(lastDataSnapshot)) builder.Append("\"latestProcessedData\":").Append(lastDataSnapshot).Append(',');
            AppendJsonProperty(builder, "activePlacerType", activePlacer?.GetType().FullName ?? string.Empty, trailingComma: true);
            builder.Append("\"executionEvents\":[").Append(string.Join(",", executionEvents)).Append("]}");
            return builder.ToString();
        }

        private static string CaptureDataSnapshot(FlatPlacementData data, IBlueprintInput<GlobalChunkCoordinate> input, IActionablePlacementInput actionable)
        {
            bool blueprintCostComplete = true;
            bool chunkCostComplete = true;
            bool additionalDataComplete = true;
            bool islandAllowabilityComplete = true;
            bool buildingAllowabilityComplete = true;
            string blueprintCost = CapturePublicValue(data.BlueprintCost, ref blueprintCostComplete, new HashSet<object>(ReferenceEqualityComparer.Instance), 0);
            string chunkCost = CapturePublicValue(data.ChunkCost, ref chunkCostComplete, new HashSet<object>(ReferenceEqualityComparer.Instance), 0);
            string additionalData = CapturePublicValue(data.AdditionalData, ref additionalDataComplete, new HashSet<object>(ReferenceEqualityComparer.Instance), 0);
            string islandAllowability = CaptureAllowabilityHistogram(data.Islands, ref islandAllowabilityComplete);
            string buildingAllowability = CaptureAllowabilityHistogram(data.Buildings, ref buildingAllowabilityComplete);
            var builder = new StringBuilder("{");
            AppendJsonProperty(builder, "dataType", data.GetType().FullName ?? data.GetType().Name, trailingComma: true);
            AppendJsonProperty(builder, "startPosition", input.StartPosition.ToString(), trailingComma: true);
            AppendJsonProperty(builder, "endPosition", input.EndPosition.ToString(), trailingComma: true);
            AppendJsonProperty(builder, "rotation", input.Rotation.ToString(), trailingComma: true);
            AppendJsonProperty(builder, "confirmed", actionable.Confirmed, trailingComma: true);
            AppendJsonProperty(builder, "cancelled", actionable.Cancelled, trailingComma: true);
            AppendJsonProperty(builder, "islandPlacements", data.IslandsCount, trailingComma: true);
            AppendJsonProperty(builder, "buildingPlacements", data.BuildingsCount, trailingComma: true);
            AppendJsonProperty(builder, "maxIslandIndex", data.MaxIslandIndex, trailingComma: true);
            AppendJsonProperty(builder, "maxBuildingIndex", data.MaxBuildingIndex, trailingComma: true);
            AppendJsonProperty(builder, "costBlueprintPoints", data.CostBlueprintPoints, trailingComma: true);
            AppendJsonProperty(builder, "blueprintCostComplete", blueprintCostComplete, trailingComma: true);
            builder.Append("\"blueprintCost\":").Append(blueprintCost).Append(',');
            AppendJsonProperty(builder, "chunkCostComplete", chunkCostComplete, trailingComma: true);
            builder.Append("\"chunkCost\":").Append(chunkCost).Append(',');
            AppendJsonProperty(builder, "canAffordBlueprintCost", data.CanAffordBlueprintCost, trailingComma: true);
            AppendJsonProperty(builder, "canFitChunkLimit", data.CanFitChunkLimit, trailingComma: true);
            AppendJsonProperty(builder, "canAfford", data.CanAfford, trailingComma: true);
            AppendJsonProperty(builder, "additionalDataComplete", additionalDataComplete, trailingComma: true);
            builder.Append("\"additionalData\":").Append(additionalData).Append(',');
            AppendJsonProperty(builder, "extraIslandRemovals", data.ExtraIslandsToRemovePositions.Count, trailingComma: true);
            AppendJsonProperty(builder, "extraBuildingRemovals", data.ExtraBuildingsToRemovePositions.Count, trailingComma: true);
            AppendJsonProperty(builder, "islandAllowabilityComplete", islandAllowabilityComplete, trailingComma: true);
            builder.Append("\"islandAllowability\":").Append(islandAllowability).Append(',');
            AppendJsonProperty(builder, "buildingAllowabilityComplete", buildingAllowabilityComplete, trailingComma: true);
            builder.Append("\"buildingAllowability\":").Append(buildingAllowability);
            builder.Append('}');
            return builder.ToString();
        }

        private static string CaptureAllowabilityHistogram<T>(IEnumerable<T> placements, ref bool complete)
        {
            var histogram = new SortedDictionary<string, int>(StringComparer.Ordinal);
            int seen = 0;
            foreach (T placement in placements)
            {
                if (seen >= MaximumPublicSnapshotItems)
                {
                    complete = false;
                    break;
                }
                seen++;
                object boxed = placement;
                PropertyInfo property = boxed?.GetType().GetProperty("Allowability", BindingFlags.Instance | BindingFlags.Public) ??
                    boxed?.GetType().GetProperty("PlacementAllowability", BindingFlags.Instance | BindingFlags.Public);
                string value = property == null ? "<unavailable>" : Convert.ToString(property.GetValue(boxed), CultureInfo.InvariantCulture) ?? "<null>";
                if (property == null) complete = false;
                histogram[value] = histogram.TryGetValue(value, out int count) ? count + 1 : 1;
            }
            var builder = new StringBuilder("{");
            bool first = true;
            foreach (var entry in histogram)
            {
                if (!first) builder.Append(',');
                AppendJsonProperty(builder, entry.Key, entry.Value, trailingComma: false);
                first = false;
            }
            builder.Append('}');
            return builder.ToString();
        }

        private static string CapturePublicValue(object value, ref bool complete, HashSet<object> visited, int depth)
        {
            if (value == null) return "null";
            Type type = value.GetType();
            if (value is string text) return Quote(text);
            if (type.IsEnum) return "{\"type\":" + Quote(type.FullName ?? type.Name) + ",\"value\":" + Quote(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty) + "}";
            if (type.IsPrimitive || value is decimal || value is DateTime || value is DateTimeOffset || value is Guid)
                return Quote(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty);
            if (depth >= MaximumPublicSnapshotDepth)
            {
                complete = false;
                return "{\"type\":" + Quote(type.FullName ?? type.Name) + ",\"complete\":false}";
            }
            if (!type.IsValueType && !visited.Add(value))
            {
                complete = false;
                return "{\"type\":" + Quote(type.FullName ?? type.Name) + ",\"cycle\":true}";
            }
            if (value is IEnumerable sequence)
            {
                var builder = new StringBuilder("[");
                int count = 0;
                foreach (object item in sequence)
                {
                    if (count > 0) builder.Append(',');
                    builder.Append(CapturePublicValue(item, ref complete, visited, depth + 1));
                    count++;
                    if (count >= MaximumPublicSnapshotItems)
                    {
                        complete = false;
                        break;
                    }
                }
                if (!type.IsValueType) visited.Remove(value);
                return builder.Append(']').ToString();
            }
            var members = new List<MemberInfo>();
            members.AddRange(type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(property => property.GetIndexParameters().Length == 0 && property.GetMethod != null));
            members.AddRange(type.GetFields(BindingFlags.Instance | BindingFlags.Public));
            members = members.OrderBy(member => member.Name, StringComparer.Ordinal).ToList();
            if (members.Count == 0)
            {
                complete = false;
                if (!type.IsValueType) visited.Remove(value);
                return "{\"type\":" + Quote(type.FullName ?? type.Name) + ",\"value\":" + Quote(value.ToString() ?? string.Empty) + ",\"complete\":false}";
            }
            var objectBuilder = new StringBuilder("{\"type\":").Append(Quote(type.FullName ?? type.Name));
            foreach (MemberInfo member in members)
            {
                object memberValue;
                try
                {
                    memberValue = member is PropertyInfo property ? property.GetValue(value) : ((FieldInfo)member).GetValue(value);
                }
                catch (Exception error)
                {
                    complete = false;
                    objectBuilder.Append(',').Append(Quote(member.Name)).Append(":{\"readError\":").Append(Quote(error.GetType().Name)).Append('}');
                    continue;
                }
                objectBuilder.Append(',').Append(Quote(member.Name)).Append(':')
                    .Append(CapturePublicValue(memberValue, ref complete, visited, depth + 1));
            }
            if (!type.IsValueType) visited.Remove(value);
            return objectBuilder.Append('}').ToString();
        }

        private void Guard(Action callback)
        {
            if (!isActive) return;
            try { callback(); }
            catch (Exception error) { observerError ??= error.GetType().Name + ":" + error.Message; }
        }
    }
}
