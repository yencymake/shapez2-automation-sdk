using System.Globalization;
using System.Diagnostics;
using System.Text.Json.Nodes;
using Shapez2Automation;

namespace Shapez2Automation;

internal static partial class AutomationSession
{
    private static readonly object CapabilitiesCacheGate = new();
    private static readonly Dictionary<string, JsonObject> CachedCapabilitiesByInstance = new(StringComparer.Ordinal);

    private static JsonObject ReadCachedCapabilities(string bridgeRoot, JsonObject liveStatus, WorkflowTransport transport)
    {
        string instanceId = liveStatus["bridgeInstanceId"]?.GetValue<string>() ?? "";
        string cacheKey = Path.GetFullPath(bridgeRoot) + "|" + instanceId;
        if (instanceId.Length != 0)
        {
            lock (CapabilitiesCacheGate)
            {
                if (CachedCapabilitiesByInstance.TryGetValue(cacheKey, out JsonObject? cached))
                    return cached;
            }
        }
        // Query capabilities directly without duplicating the ~25 KB descriptor table into session.json on every command.
        var client = new Shapez2Automation.AutomationBridgeClient(bridgeRoot);
        JsonObject response = client.SendAsync("capabilities", new Dictionary<string, string>(), transport.CommandTimeout).GetAwaiter().GetResult();
        if (response["ok"]?.GetValue<bool>() != true || response["data"] is not JsonObject data)
            throw new InvalidOperationException("capabilities query failed: " + (response["message"]?.GetValue<string>() ?? "unknown"));
        if (instanceId.Length != 0)
        {
            lock (CapabilitiesCacheGate) CachedCapabilitiesByInstance[cacheKey] = data;
        }
        return data;
    }

    internal static JsonObject DispatchClientCommand(string directory, string bridgeRoot, TimeSpan timeout, bool allowWrite, string operation, Dictionary<string,string> parameters)
    {
        using FileStream operationLock = Lock(directory);
        JsonObject manifest = Load(directory);
        if (manifest["bridgeRoot"]?.GetValue<string>() != Path.GetFullPath(bridgeRoot)) throw new InvalidOperationException("session bridge root differs from client bridge root");
        EnsureNoActiveProbe(manifest, Environment.ProcessId);
        if (operation is "save_game" or "open_test_save" or "cleanup_bridge_files") throw new ArgumentException("session clients cannot save, change sessions, or remove recovery evidence");
        if ((manifest["probeState"]?.GetValue<string>() is "running" or "unknown") && allowWrite && manifest["probeAllowWrite"]?.GetValue<bool>() != true)
            throw new InvalidOperationException("parent session did not authorize probe writes");
        var transport = new WorkflowTransport(bridgeRoot, timeout);
        JsonObject liveStatus = BindLive(manifest, transport);
        transport.Journal = (op, fields, response) => Journal(directory, manifest, op, fields, response);
        JsonObject capabilities = ReadCachedCapabilities(bridgeRoot, liveStatus, transport);
        JsonObject? descriptor = capabilities["commands"]?.AsArray().OfType<JsonObject>().FirstOrDefault(row => row["op"]?.GetValue<string>() == operation);
        if (descriptor == null) throw new ArgumentException("unsupported operation: " + operation);
        ValidateDescriptorParameters(new JsonObject { ["op"] = operation, ["parameters"] = JsonSerializerNode(parameters) }, descriptor);
        bool write = RequiresWrite(operation, descriptor, parameters);
        if (write && !allowWrite) throw new InvalidOperationException("session client write requires explicit allowWrite authority");
        ValidateConfirmation(operation, descriptor, parameters, write);
        if (write) { transport.RequireWriteGate(liveStatus); parameters["allowWrite"] = "true"; RegisterRestoration(manifest, operation, parameters, -1); Save(directory, manifest); }
        JsonObject response = transport.Send(operation, parameters);
        manifest["lastClientCommandUtc"] = DateTime.UtcNow.ToString("O"); Save(directory, manifest);
        return response;
    }

    internal static JsonObject PlaceBlueprintClient(string directory, string bridgeRoot, TimeSpan timeout, bool allowWrite, BlueprintPlacementRequest request)
    {
        using FileStream operationLock = Lock(directory);
        JsonObject manifest = Load(directory);
        if (manifest["bridgeRoot"]?.GetValue<string>() != Path.GetFullPath(bridgeRoot)) throw new InvalidOperationException("session bridge root differs from client bridge root");
        EnsureNoActiveProbe(manifest, Environment.ProcessId);
        if (!allowWrite) throw new InvalidOperationException("blueprint placement requires explicit allowWrite authority");
        if ((manifest["probeState"]?.GetValue<string>() is "running" or "unknown") && manifest["probeAllowWrite"]?.GetValue<bool>() != true)
            throw new InvalidOperationException("parent session did not authorize probe writes");
        var transport = new WorkflowTransport(bridgeRoot, timeout);
        BindLive(manifest, transport);
        int priorCommands = manifest["commands"]!.AsArray().Count;
        transport.Journal = (op, fields, response) => {
            if (op == "blueprint_start_preview" && response == null) RegisterRestoration(manifest, op, fields, -1);
            Journal(directory, manifest, op, fields, response);
        };
        JsonObject outcome = BlueprintPlacementWorkflow.Place(request.Path, request.Code, request.X, request.Y, request.Z, request.Rotation, allowWrite: true, confirmPlace: true, transport);
        if (outcome["ok"]?.GetValue<bool>() == true && outcome["data"] is JsonObject data) {
            JsonObject provenance = manifest["commands"]!.AsArray().OfType<JsonObject>().Skip(priorCommands).LastOrDefault(row =>
                row["op"]?.GetValue<string>() == "confirm_blueprint_placement_at_coordinate" && row["response"]?["ok"]?.GetValue<bool>() == true)
                ?? throw new InvalidDataException("verified placement has no corresponding native command in this session");
            CaptureReturnedResources(manifest, provenance, "blueprint-place", new JsonObject { ["ok"] = true, ["data"] = data.DeepClone() });
        }
        Save(directory, manifest);
        return outcome;
    }

    internal static JsonObject ObserveClientOperation(string directory, string bridgeRoot, TimeSpan timeout, string commandId)
    {
        using FileStream operationLock = Lock(directory);
        JsonObject manifest = Load(directory);
        if (manifest["bridgeRoot"]?.GetValue<string>() != Path.GetFullPath(bridgeRoot)) throw new InvalidOperationException("session bridge root differs from client bridge root");
        EnsureNoActiveProbe(manifest, Environment.ProcessId);
        JsonObject? command = manifest["commands"]!.AsArray().OfType<JsonObject>().LastOrDefault(row => row["id"]?.GetValue<string>() == commandId);
        if (command == null || !IsAsyncOperationOwner(command["op"]?.GetValue<string>())) throw new ArgumentException("command id is not a journaled asynchronous operation owner");
        var transport = new WorkflowTransport(bridgeRoot, timeout);
        BindLive(manifest, transport);
        transport.Journal = (op, fields, response) => Journal(directory, manifest, op, fields, response);
        ReconcileUnknownCommands(directory, manifest, transport);
        ReconcilePendingOperations(directory, manifest, transport, commandId);
        command = manifest["commands"]!.AsArray().OfType<JsonObject>().Last(row => row["id"]?.GetValue<string>() == commandId);
        if (command["op"]?.GetValue<string>() == "delete_islands" && command["completionState"]?.GetValue<string>() == "succeeded") ReleaseObservedDeletionResources(manifest, command);
        Save(directory, manifest);
        return WorkflowTransport.Envelope(command["completionState"]?.GetValue<string>() == "succeeded", "session-operation-observe",
            command["completionState"]?.GetValue<string>() ?? "unknown", "observed existing operation without redispatch", new JsonObject {
                ["commandId"] = commandId, ["originalResponse"] = command["response"]?.DeepClone(), ["completionResponse"] = command["completionResponse"]?.DeepClone()
            });
    }

    internal static void EnsureNoActiveProbe(JsonObject manifest, int? allowedOwnerPid = null)
    {
        string? state = manifest["probeState"]?.GetValue<string>();
        bool isRecordedProbeOwner = false;
        if (allowedOwnerPid is int currentPid && manifest["probeOwnerPid"]?.GetValue<int>() == currentPid) {
            try { using Process current = Process.GetProcessById(currentPid); isRecordedProbeOwner = !current.HasExited && ProcessStartTimesMatch(current.StartTime, manifest["probeOwnerStartedUtc"]?.GetValue<string>()); } catch (ArgumentException) { }
        }
        if (isRecordedProbeOwner) return;
        if (state == "starting" && manifest["probeCollectorPid"] == null) throw new InvalidOperationException("session probe startup identity is incomplete; inspect the recorded process manifest before recovery");
        if (manifest["probeCollectorPid"] is JsonValue collectorValue && collectorValue.TryGetValue<int>(out int collectorPid) && collectorPid > 0) {
            string? collectorStart = manifest["probeCollectorStartedUtc"]?.GetValue<string>();
            try { using Process collector = Process.GetProcessById(collectorPid); if (!collector.HasExited) { if (!ProcessStartTimesMatch(collector.StartTime, collectorStart)) throw new InvalidOperationException("session probe collector PID was reused; inspect process manifest before recovery"); throw new InvalidOperationException("session probe collector is still active; concurrent session operations are blocked"); } } catch (ArgumentException) { }
        }
        if (manifest["probeOwnerPid"] is not JsonValue pidValue || !pidValue.TryGetValue<int>(out int pid) || pid <= 0) return;
        string? expected = manifest["probeOwnerStartedUtc"]?.GetValue<string>();
        try { using Process owner = Process.GetProcessById(pid); if (!owner.HasExited && ProcessStartTimesMatch(owner.StartTime, expected)) throw new InvalidOperationException("session probe is still active; concurrent session operations are blocked"); } catch (ArgumentException) { }
    }

    private static void ReleaseObservedDeletionResources(JsonObject manifest, JsonObject command)
    {
        string commandId = command["id"]?.GetValue<string>() ?? "";
        string? targetsText = command["parameters"]?["islandIds"]?.GetValue<string>();
        uint[] targets = (targetsText ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(value => uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out uint id) ? id : 0).Where(id => id != 0).Distinct().ToArray();
        if (targets.Length == 0 || command["parameters"]?["dryRun"]?.GetValue<string>() == "true" || command["response"]?["ok"]?.GetValue<bool>() != true) return;
        string? initialState = command["response"]?["data"]?["state"]?.GetValue<string>();
        string? token = command["response"]?["data"]?["planToken"]?.GetValue<string>();
        JsonObject? observer = manifest["commands"]!.AsArray().OfType<JsonObject>().LastOrDefault(row => row["op"]?.GetValue<string>() == "island_operation_status" && row["parameters"]?["planToken"]?.GetValue<string>() == token && row["response"]?["data"]?["state"]?.GetValue<string>() == "succeeded");
        if (initialState != "succeeded" && (initialState != "pending" || observer == null)) return;
        foreach (JsonObject resource in manifest["resources"]!.AsArray().OfType<JsonObject>().Where(row => row["released"]?.GetValue<bool>() != true && row["islandId"]?.GetValue<uint>() is uint id && targets.Contains(id))) {
            resource["released"] = true; resource["releasedBy"] = "observed-delete-command"; resource["releasedByCommandId"] = commandId;
        }
    }
}
