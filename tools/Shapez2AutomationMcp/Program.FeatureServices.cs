using System.Text.Json.Nodes;
using Shapez2Automation;

internal static partial class Program
{
    private static JsonNode ExecuteFeatureService(string name, JsonObject arguments)
    {
        if (name == "shapez2_automation_feature_services")
            return RunSdk(arguments, allowWrite: false, (sdk, ct) => sdk.Features.DiscoverAsync(ct: ct));

        string serviceId = RequireNonEmptyString(arguments, "serviceId");
        string expectedInstanceId = RequireNonEmptyString(arguments, "expectedServiceInstanceId");

        return name switch
        {
            "shapez2_automation_feature_operation_status" => RunSdk(arguments, allowWrite: false, (sdk, ct) =>
                sdk.Features.OperationStatusAsync(serviceId, expectedInstanceId, RequireNonEmptyString(arguments, "operationId"), ct: ct)),

            "shapez2_automation_feature_io_snapshot" => ExecuteFeatureIoSnapshot(arguments, serviceId, expectedInstanceId),

            "shapez2_automation_feature_action" => ExecuteFeatureAction(arguments, serviceId, expectedInstanceId),

            _ => new JsonObject { ["ok"] = false, ["error"] = "unknown_tool", ["message"] = $"unknown feature tool: {name}" },
        };
    }

    private static JsonNode ExecuteFeatureIoSnapshot(JsonObject arguments, string serviceId, string expectedInstanceId)
    {
        long[] islandIds = ParseIdList(RequireNonEmptyString(arguments, "islandIds"));
        return RunSdk(arguments, allowWrite: false, (sdk, ct) =>
            sdk.Features.IoSnapshotAsync(serviceId, expectedInstanceId, islandIds, ct: ct));
    }

    private static JsonNode ExecuteFeatureAction(JsonObject arguments, string serviceId, string expectedInstanceId)
    {
        string action = RequireNonEmptyString(arguments, "action");
        long[] islandIds = ParseIdList(RequireNonEmptyString(arguments, "islandIds"));
        bool dryRun = arguments["dryRun"]?.GetValue<bool>() == true;
        bool allowWrite = arguments["allowWrite"]?.GetValue<bool>() == true;
        bool confirmAction = arguments["confirmAction"]?.GetValue<bool>() == true;

        if (!dryRun && !allowWrite)
            return new JsonObject { ["ok"] = false, ["error"] = "write_not_authorized", ["message"] = "feature_action requires allowWrite=true unless dryRun=true." };

        return RunSdk(arguments, allowWrite: !dryRun && allowWrite, (sdk, ct) =>
            sdk.Features.InvokeActionAsync(serviceId, expectedInstanceId, action, islandIds, dryRun, confirmAction, ct: ct));
    }
}
