using Newtonsoft.Json.Linq;

internal static class NativeFailureContractScenario
{
    internal static int Verify(OfflineBuildingWorld world, string output, string bridgeDll)
    {
        int assertions = 0;
        void Require(bool value, string message) { assertions++; if (!value) throw new InvalidOperationException(message); }
        void Typed(JObject response, string code, string outcome)
        {
            Require((string)response["errorCode"] == code, "expected typed error code " + code + ": " + response);
            JObject failure = (JObject)response["failure"];
            Require((string)failure["reasonCode"] == code && !string.IsNullOrWhiteSpace((string)failure["category"]) &&
                !string.IsNullOrWhiteSpace((string)failure["nextAction"]) && (string)failure["writeOutcome"] == outcome,
                "typed error omitted stable recovery fields for " + code);
        }

        string missingProfileRoot = Path.Combine(output, "missing-profile-bridge");
        using (var missingProfile = new NativeBridgeHost(world, missingProfileRoot, bridgeDll, beginAcceptanceScope: false, createTestSaveProfile: false))
        {
            JObject denied = missingProfile.SendUnscoped("select_island", new() { ["islandId"] = OfflineBuildingWorld.Number(world.FirstIsland.Id).ToString(System.Globalization.CultureInfo.InvariantCulture), ["allowWrite"] = "true" }, false);
            Typed(denied, "test_save_profile_required", "not-dispatched");
        }

        using (var host = new NativeBridgeHost(world, Path.Combine(output, "typed-errors-bridge"), bridgeDll, beginAcceptanceScope: false))
        {
            Typed(host.SendUnscoped("select_island", new() { ["islandId"] = OfflineBuildingWorld.Number(world.FirstIsland.Id).ToString(System.Globalization.CultureInfo.InvariantCulture) }, false), "write_not_authorized", "not-dispatched");
            Typed(host.SendUnscoped("ping", new() { ["unexpectedParameter"] = "value" }, false), "invalid_parameter", "not-dispatched");
            Typed(host.SendUnscoped("list_islands", new() { ["limit"] = "NaN" }, false), "invalid_parameter", "not-dispatched");
            Typed(host.SendUnscoped("port_flow_snapshot", new() { ["islandId"] = "NaN" }, false), "invalid_parameter", "not-dispatched");
            Typed(host.SendUnscoped("building_configuration", new() { ["buildingId"] = "4294967296" }, false), "invalid_parameter", "not-dispatched");
            Typed(host.SendUnscoped("future_unknown_operation", new(), false), "unknown_operation", "not-dispatched");
            Typed(host.SendUnscoped("ping", new() { ["expectedBridgeProcessId"] = "0" }, false), "bridge_process_changed", "not-dispatched");
            Typed(host.SendUnscoped("ping", new() { ["expectedBridgeInstanceId"] = "stale" }, false), "bridge_instance_changed", "not-dispatched");
            Typed(host.SendUnscoped("ping", new() { ["expectedSavegameUuid"] = "stale" }, false), "savegame_changed", "not-dispatched");
        }
        Console.WriteLine($"PASS native typed command failures: {assertions} assertions; all denied commands were rejected before native dispatch");
        return assertions;
    }
}
