using System.Globalization;
using System.Text.Json.Nodes;
using Shapez2Automation;

namespace Shapez2Automation;

internal sealed class WorkflowRejectedException : Exception
{
    internal WorkflowRejectedException(JsonObject response)
        : base(response["message"]?.GetValue<string>() ?? "bridge command rejected")
    {
        Response = response;
    }

    internal JsonObject Response { get; }
    internal JsonObject? Failure => Response["failure"] is JsonObject failure ? (JsonObject)failure.DeepClone() : null;
}

internal sealed class WorkflowTransport(string root, TimeSpan timeout)
{
    internal string Root { get; } = Path.GetFullPath(root);
    private readonly MonotonicPhaseBudget budget = new(timeout);
    private readonly AutomationBridgeClient client = new(root);
    private readonly Dictionary<string, string> binding = new();
    internal string? LastCommandId { get; private set; }
    internal bool LastCommandResponseReceived { get; private set; }
    internal Action<string, Dictionary<string, string>, JsonObject?>? Journal { get; set; }
    internal TimeSpan Remaining => budget.Remaining;
    internal bool StartFreshActionPhase() => budget.StartFreshPhase(timeout);
    internal TimeSpan CommandTimeout
    {
        get
        {
            TimeSpan remaining = Remaining;
            if (remaining <= TimeSpan.Zero) throw new TimeoutException("workflow total deadline exceeded");
            return remaining < AutomationBridgeClient.MaximumCommandTimeout ? remaining : AutomationBridgeClient.MaximumCommandTimeout;
        }
    }

    internal void Bind(JsonObject status)
    {
        binding["expectedBridgeProcessId"] = status["bridgeProcessId"] is JsonValue processId && processId.TryGetValue<int>(out int parsedProcessId)
            ? parsedProcessId.ToString(CultureInfo.InvariantCulture)
            : throw new WorkflowFailureException("bridge_process_identity_missing", "session-conflict", "bridge process identity missing", false, "not-dispatched", "Re-read status before sending commands.");
        binding["expectedBridgeInstanceId"] = status["bridgeInstanceId"]?.GetValue<string>() ?? throw new InvalidOperationException("bridge instance identity missing");
        binding["expectedSavegameUuid"] = status["savegameInternalUuid"]?.GetValue<string>() ?? throw new InvalidOperationException("save identity missing");
    }

    internal void RequireWriteGate(JsonObject status)
    {
        if (status["targetTestSaveLoaded"]?.GetValue<bool>() != true || status["writeCommandsAllowed"]?.GetValue<bool>() != true)
            throw new WorkflowFailureException("target_test_save_required", "authorization", "fixed test save and write gates are required", false, "not-dispatched", "Load the configured fixed test save and re-read status before writing.");
    }

    internal JsonObject Send(string operation, Dictionary<string, string> values)
    {
        var request = new Dictionary<string, string>(values);
        foreach (var pair in binding) request[pair.Key] = pair.Value;
        string commandId = Guid.NewGuid().ToString("N"); request["id"] = commandId;
        TimeSpan commandTimeout = CommandTimeout;
        AutomationBridgeClient.ValidateCommandFields(operation, request);
        LastCommandId = commandId; LastCommandResponseReceived = false;
        Journal?.Invoke(operation, request, null);
        JsonObject response = client.SendAsync(operation, request, commandTimeout).GetAwaiter().GetResult();
        LastCommandResponseReceived = true;
        Journal?.Invoke(operation, request, response);
        return response;
    }

    internal JsonObject Data(string operation, Dictionary<string, string> values)
    {
        JsonObject response = Send(operation, values);
        if (response["ok"]?.GetValue<bool>() != true) throw new WorkflowRejectedException(response);
        // Give the caller ownership; response children cannot be inserted into another envelope.
        JsonObject data = response["data"]!.AsObject();
        response.Remove("data");
        return data;
    }

    internal void Cleanup(string operation, Dictionary<string, string> values)
    {
        // Cleanup has its own published 10-second release budget, never extends the action deadline.
        var release = new WorkflowTransport(Root, TimeSpan.FromSeconds(10));
        foreach (var pair in binding) release.binding[pair.Key] = pair.Value;
        release.Journal = Journal;
        release.Data(operation, values);
    }

    internal static JsonObject Envelope(bool ok, string op, string state, string message, JsonObject data, JsonObject? failure = null)
    {
        data["state"] = state;
        var response = new JsonObject
        {
            ["protocolVersion"] = 1,
            ["id"] = Guid.NewGuid().ToString("N"),
            ["op"] = op,
            ["ok"] = ok,
            ["errorCode"] = ok ? "" : failure?["reasonCode"]?.GetValue<string>() ?? "workflow/" + state,
            ["message"] = message,
            ["data"] = data
        };
        if (!ok) response["failure"] = failure?.DeepClone() as JsonObject ?? WorkflowFailureDetails.Unknown(state, message);
        return response;
    }
}

internal static class BlueprintPlacementWorkflow
{
    internal static JsonObject Place(
        string? sourcePath,
        string? sourceCode,
        int x,
        int y,
        int z,
        int rotation,
        bool allowWrite,
        bool confirmPlace,
        WorkflowTransport transport)
    {
        if (!allowWrite || !confirmPlace) throw new ArgumentException("blueprint-place requires --allow-write --confirm-place");
        bool hasPath = !string.IsNullOrEmpty(sourcePath);
        bool hasCode = !string.IsNullOrEmpty(sourceCode);
        if (hasPath == hasCode) throw new ArgumentException("provide exactly one of --path or --code");
        var source = hasPath
            ? new Dictionary<string, string> { ["path"] = Path.GetFullPath(sourcePath!) }
            : new Dictionary<string, string> { ["code"] = sourceCode! };
        if (rotation < 0 || rotation > 3) throw new ArgumentException("rotation must be 0..3");
        JsonObject status = transport.Data("status", new());
        transport.Bind(status); transport.RequireWriteGate(status);
        JsonObject inspection = transport.Data("blueprint_inspect", source);
        int expected = inspection["islandCount"]!.GetValue<int>();
        if (expected < 1) throw new ArgumentException("blueprint-place currently requires an island blueprint");
        HashSet<uint> before = IslandInventory(transport);
        var created = new JsonArray();
        bool started = false;
        JsonObject? outcome = null;
        try
        {
            var previewFields = new Dictionary<string, string>(source) { ["allowWrite"] = "true" };
            transport.Data("blueprint_start_preview", previewFields); started = true;
            JsonObject completion = transport.Data("confirm_blueprint_placement_at_coordinate", new()
            {
                ["x"] = x.ToString(CultureInfo.InvariantCulture),
                ["y"] = y.ToString(CultureInfo.InvariantCulture),
                ["z"] = z.ToString(CultureInfo.InvariantCulture),
                ["rotation"] = rotation.ToString(CultureInfo.InvariantCulture),
                ["allowWrite"] = "true"
            });
            uint[] ids = IslandInventory(transport).Except(before).Order().ToArray();
            foreach (uint value in ids) created.Add(value);
            if (ids.Length != expected) throw new InvalidOperationException($"native blueprint island count mismatch: expected {expected}, observed {ids.Length}");
            JsonObject snapshot;
            do
            {
                snapshot = transport.Data("island_batch_snapshot", new() { ["islandIds"] = string.Join(',', ids), ["coordinateSpace"] = "island-local" });
                int count = snapshot["items"]!.AsArray().Sum(row => row!["buildings"]!.AsArray().Count);
                if (count == inspection["buildingCount"]!.GetValue<int>()) break;
                if (count > inspection["buildingCount"]!.GetValue<int>()) throw new InvalidOperationException("blueprint-created-building-count-exceeded");
                // The next bridge request is paced by native dispatch; retain the original total deadline.
            } while (true);
            return outcome = WorkflowTransport.Envelope(true, "blueprint-place", "succeeded", "native placement and created entity counts observed", new JsonObject
            {
                ["createdIslandIds"] = created,
                ["inspection"] = inspection,
                ["snapshot"] = snapshot,
                ["completion"] = completion,
                ["controlPath"] = "game-controller",
                ["saveInvoked"] = false
            });
        }
        catch (Exception error)
        {
            return outcome = WorkflowTransport.Envelope(false, "blueprint-place", error is TimeoutException ? "unknown" : "failed", error.Message, new JsonObject { ["createdIslandIds"] = created, ["lastCommandId"] = transport.LastCommandId, ["inspection"] = inspection, ["nextAction"] = "inspect command result and current layout before cleanup or retry" },
                WorkflowFailureDetails.FromException(error, transport.LastCommandId, transport.LastCommandResponseReceived));
        }
        finally
        {
            if (started)
            {
                try { transport.Cleanup("stop_blueprint", new() { ["allowWrite"] = "true" }); }
                catch (Exception error)
                {
                    if (outcome == null) throw;
                    outcome["ok"] = false; outcome["errorCode"] = "workflow/cleanup-failed";
                    outcome["data"]!["cleanupError"] = error.Message; outcome["data"]!["state"] = "failed";
                }
            }
        }
    }

    private static HashSet<uint> IslandInventory(WorkflowTransport transport)
    {
        var ids = new HashSet<uint>();
        int offset = 0;
        while (true)
        {
            JsonObject page = transport.Data("list_islands", new() { ["offset"] = offset.ToString(CultureInfo.InvariantCulture), ["limit"] = "500" });
            JsonArray rows = page["items"]!.AsArray();
            foreach (JsonNode? row in rows) if (!ids.Add(row!["id"]!.GetValue<uint>())) throw new InvalidOperationException("island inventory changed while paging");
            offset += rows.Count;
            if (offset >= page["total"]!.GetValue<int>()) return ids;
            if (rows.Count == 0) throw new InvalidOperationException("island inventory pagination did not progress");
        }
    }
}
