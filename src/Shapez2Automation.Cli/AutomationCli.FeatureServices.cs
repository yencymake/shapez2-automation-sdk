namespace Shapez2Automation.Cli;

internal sealed partial class AutomationCli
{
    private BridgeRequest BuildFeatureServiceRequest(string command, OptionBag options)
    {
        if (command == "feature-services") return new BridgeRequest("feature_services");
        string service = options.RequireString("service-id");
        string instance = options.RequireString("expected-service-instance-id");
        if (command == "feature-operation-status") return new BridgeRequest("feature_operation_status",
            ("serviceId", service), ("expectedServiceInstanceId", instance), ("operationId", options.RequireString("operation-id")));
        string ids = options.RequireString("island-ids");
        if (command == "feature-io-snapshot") return new BridgeRequest("feature_io_snapshot",
            ("serviceId", service), ("expectedServiceInstanceId", instance), ("islandIds", ids));
        RequireWrite(options, command);
        if (!options.Has("confirm-action")) throw new CliException("feature-action requires --confirm-action", 2);
        return new BridgeRequest("feature_action", ("serviceId", service), ("expectedServiceInstanceId", instance),
            ("islandIds", ids), ("action", options.RequireString("action")), ("allowWrite", "true"), ("confirmAction", "true"),
            ("dryRun", options.Has("dry-run") ? "true" : "false"));
    }
}
