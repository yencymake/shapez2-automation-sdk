using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Shapez2Automation.Contracts;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private const string InvalidFeatureDescriptorCode = "service/invalid-descriptor";

    private string FeatureServices(GameSessionOrchestrator session, string id, string op, IReadOnlyDictionary<string, string> command)
    {
        var registrations = FeatureServiceRegistry.Snapshot();
        if (op == "feature_services") {
            var catalog = new JArray();
            var invalidServices = new JArray();
            foreach (var registration in registrations) {
                if (TryDescribeFeatureService(registration, out var entry, out string error)) catalog.Add(entry);
                else invalidServices.Add(new JObject {
                    ["serviceId"] = registration.Id, ["serviceInstanceId"] = registration.InstanceId,
                    ["errorCode"] = InvalidFeatureDescriptorCode, ["message"] = error
                });
            }
            var discovery = new JObject {
                ["services"] = catalog, ["count"] = catalog.Count, ["protocolVersion"] = 1, ["controlPath"] = "read-only"
            };
            if (invalidServices.Count > 0) discovery["invalidServices"] = invalidServices;
            return BuildResponseJson(id, op, true, "registered optional Mod services", discovery.ToString(Formatting.None));
        }
        RequireSession(session);
        string serviceId = GetString(command, "serviceId", "");
        var service = registrations.SingleOrDefault(item => item.Id == serviceId);
        if (service == null) return FeatureFailure(id, op, "service/not-found", "No registered service: " + serviceId,
            "Inspect feature-services and install or enable the owning Mod.");
        string expected = GetString(command, "expectedServiceInstanceId", "");
        if (expected.Length == 0 || expected != service.InstanceId) return FeatureFailure(id, op, "service/instance-mismatch",
            "The exact advertised service instance is required.", "Refresh feature-services and bind to the current service instance.");
        if (!TryDescribeFeatureService(service, out var descriptor, out string descriptorError))
            return FeatureFailure(id, op, InvalidFeatureDescriptorCode, descriptorError,
                "Check the owning Mod's service descriptor against feature-service.schema.json.", new JObject {
                    ["serviceId"] = service.Id, ["serviceInstanceId"] = service.InstanceId
                });
        var request = new JObject { ["protocolVersion"] = 1, ["gameProcessId"] = Process.GetCurrentProcess().Id,
            ["bridgeInstanceId"] = bridgeInstanceId, ["savegameInternalUuid"] = session.Savegame.InternalUuid,
            ["expectedServiceInstanceId"] = expected };
        if (op == "feature_action") {
            RequireWriteAllowed(session, command);
            if (!GetBool(command, "confirmAction", false)) return FeatureFailure(id, op, "service/confirmation-required",
                "feature-action requires confirmAction.", "Confirm the owning Mod action explicitly before dispatch.");
            string action = GetString(command, "action", "");
            JObject actionDescriptor = descriptor["actions"].OfType<JObject>().SingleOrDefault(row => (string)row["id"] == action);
            if (actionDescriptor == null) return FeatureFailure(id, op, "service/action-unsupported", "Action is not advertised: " + action,
                "Use an action advertised by the current service.");
            if (GetBool(command, "dryRun", false) && (bool?)actionDescriptor["supportsDryRun"] != true)
                return FeatureFailure(id, op, "service/preflight-unsupported", "The owning Mod does not advertise a dry-run for this action.",
                    "Do not treat discovery as placement acceptance; use a supported Mod preflight or explicit action.");
            request["kind"] = GetBool(command, "dryRun", false) ? "preflight" : "action";
            request["operationId"] = id; // Persisted command identity is known before invoking the optional Mod.
            request["action"] = action; request["allowWrite"] = true; request["confirmAction"] = true;
            request["islandIds"] = new JArray(IslandBatchContract.Parse(GetString(command, "islandIds", "")));
            if (!request["islandIds"].Any()) return FeatureFailure(id, op, "service/target-required", "Explicit island IDs are required.", "Provide the exact target island IDs.");
        } else if (op == "feature_operation_status") {
            string operationId = GetString(command, "operationId", "");
            if (operationId.Length == 0) return FeatureFailure(id, op, "service/operation-id-required", "The original operation ID is required.", "Keep the ID returned by feature-action.");
            request["kind"] = "operation-status"; request["operationId"] = operationId;
        } else if (op == "feature_io_snapshot") {
            FinalizeBuildingEdit(session);
            request["kind"] = "io-snapshot";
            request["islandIds"] = new JArray(IslandBatchContract.Parse(GetString(command, "islandIds", "")));
            if (!request["islandIds"].Any()) return FeatureFailure(id, op, "service/target-required", "Explicit island IDs are required.", "Provide the exact target island IDs.");
        } else throw new ArgumentException("Unknown feature service command");
        JObject result;
        try { result = JObject.Parse(service.Invoke(request.ToString(Formatting.None))); }
        catch (Exception error) {
            return FeatureFailure(id, op, "service/invocation-outcome-unknown", error.ToString(),
                "Query the original service operation ID before any repeated write.",
                new JObject { ["operationId"] = id, ["serviceId"] = service.Id, ["serviceInstanceId"] = service.InstanceId }, "unknown");
        }
        if (result["ok"]?.Type != JTokenType.Boolean || result["data"] is not JObject data)
            return FeatureFailure(id, op, "service/invalid-response", "The owning Mod returned an invalid service envelope.",
                "Inspect the original command and Mod diagnostic; do not repeat the write.", writeOutcome: "unknown");
        bool ok = (bool)result["ok"];
        if (ok && op == "feature_action" && request["kind"].Value<string>() == "action" &&
            ((bool?)data["accepted"] != true || (string)data["operationId"] != id ||
                ((string)data["state"] != "pending" && (string)data["state"] != "succeeded")))
            return FeatureFailure(id, op, "service/invalid-action-response", "Accepted action lacks a stable operation ID or explicit state.",
                "Inspect the original command and current Mod state before any repeated write.", writeOutcome: "unknown");
        data["serviceId"] = service.Id; data["serviceInstanceId"] = service.InstanceId;
        data["serviceModuleVersionId"] = service.ModuleVersionId;
        data["controlPath"] = op == "feature_action" ? "mod-service" : "read-only";
        if (!ok) return FeatureFailure(id, op, (string)result["errorCode"] ?? "service/rejected",
            (string)result["message"] ?? "Owning Mod rejected the request.", (string)data["nextAction"] ?? "Inspect the owning Mod rejection before retrying.", data, "rejected");
        return BuildResponseJson(id, op, true, (string)result["message"] ?? "owning Mod response", data.ToString(Formatting.None));
    }

    private static bool TryDescribeFeatureService(FeatureServiceRegistry.Service service, out JObject descriptor, out string error)
    {
        try { descriptor = JObject.Parse(service.DescriptorJson); }
        catch (JsonReaderException parseError) {
            descriptor = null;
            error = "Invalid service descriptor JSON: " + parseError.Message;
            return false;
        }
        if (!JToken.DeepEquals(descriptor["protocolVersion"], new JValue(1)) ||
            !JToken.DeepEquals(descriptor["controlPath"], new JValue("mod-service")) ||
            descriptor["actions"] is not JArray actions || actions.Count > 32) {
            error = "Expected protocolVersion 1, controlPath mod-service, and an actions array with at most 32 entries.";
            return false;
        }
        var actionIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var action in actions) {
            if (action is not JObject row || row["id"]?.Type != JTokenType.String ||
                string.IsNullOrWhiteSpace((string)row["id"]) || !actionIds.Add((string)row["id"]) ||
                row["requiresWrite"]?.Type != JTokenType.Boolean || row["destructive"]?.Type != JTokenType.Boolean ||
                row.TryGetValue("supportsDryRun", out var supportsDryRun) && supportsDryRun.Type != JTokenType.Boolean) {
                error = "Expected unique action IDs, boolean requiresWrite and destructive flags, and a boolean supportsDryRun when present.";
                return false;
            }
        }
        descriptor["serviceId"] = service.Id; descriptor["serviceInstanceId"] = service.InstanceId;
        descriptor["assembly"] = service.Assembly; descriptor["moduleVersionId"] = service.ModuleVersionId;
        error = null;
        return true;
    }

    private static string FeatureFailure(string id, string op, string code, string message, string nextAction, JObject data = null, string writeOutcome = "not-dispatched")
    {
        data ??= new JObject();
        if (writeOutcome == "unknown") data["state"] = "unknown";
        return BuildResponseJson(id, op, false, message, data.ToString(Formatting.None),
            new BridgeCommandException(code, "mod-service", message, nextAction, false, writeOutcome));
    }
}
