namespace Shapez2Automation.Cli;

internal sealed partial class AutomationCli
{
    private BridgeRequest BuildPortFlowObservationRequest(OptionBag options)
    {
        string action = options.RequireString("action");
        if (action is not ("start" or "status" or "stop")) throw new CliException("port-flow-observation action must be start, status or stop", 2);
        if (action is "start" or "stop") RequireWrite(options, "port-flow-observation");
        string token = options.GetString("token", "");
        if (action == "start" && string.IsNullOrWhiteSpace(token)) token = Guid.NewGuid().ToString("N");
        if (string.IsNullOrWhiteSpace(token)) throw new CliException("port-flow-observation requires --token except on start", 2);
        return new BridgeRequest("port_flow_observation", ("action", action), ("token", token),
            ("islandIds", action == "start" ? options.RequireString("island-ids") : null),
            ("durationMs", action == "start" ? options.GetInt("duration-ms", 120000) : null),
            ("allowWrite", action is "start" or "stop" ? "true" : null));
    }
}
