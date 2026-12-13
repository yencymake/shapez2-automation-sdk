using System.Text.Json;

namespace Shapez2Automation.Cli;

internal sealed partial class AutomationCli
{
    private BridgeRequest BuildGeneratorQuotaRequest(OptionBag options)
    {
        string action = options.RequireString("action");
        if (action != "set" && action != "status" && action != "clear") throw new CliException("quota action must be set, status or clear", 2);
        bool dryRun = options.Has("dry-run");
        if (action != "status" && !dryRun) RequireWrite(options, "generator-quota");
        return new BridgeRequest("generator_quota", ("buildingId", options.RequireInt("building-id")), ("action", action),
            ("quantity", action == "set" ? options.RequireString("quantity") : null),
            ("unit", action == "set" ? options.RequireString("unit") : null),
            ("dryRun", dryRun ? "true" : "false"), ("allowWrite", options.Has("allow-write") ? "true" : null));
    }

    private BridgeRequest BuildEditBuildingRequest(OptionBag options)
    {
        bool dryRun = options.Has("dry-run");
        if (!dryRun) {
            RequireWrite(options, "edit-building");
            if (!options.Has("confirm-edit")) throw new CliException("edit-building requires --confirm-edit", 2);
        }
        return new BridgeRequest("edit_building", ("action", options.RequireString("action")),
            ("buildingId", options.GetNullableInt("building-id")), ("expectedEditToken", options.Has("expected-edit-token") ? options.GetString("expected-edit-token", "") : null),
            ("islandId", options.GetNullableUInt("island-id")), ("definition", options.Has("definition") ? options.GetString("definition", "") : null),
            ("x", options.GetNullableInt("x")), ("y", options.GetNullableInt("y")), ("z", options.GetNullableInt("z")),
            ("rotation", options.GetNullableInt("rotation")), ("dryRun", dryRun ? "true" : "false"),
            ("allowWrite", options.Has("allow-write") ? "true" : null), ("confirmEdit", options.Has("confirm-edit") ? "true" : null));
    }

    private BridgeRequest BuildBuildingConfigurationRequest(OptionBag options)
    {
        bool dryRun = options.Has("dry-run");
        if (!dryRun) RequireWrite(options, "set-building-configuration");
        string Value(string name) {
            if (options.Has(name + "-json")) {
                if (options.Has(name)) throw new CliException($"choose --{name} or --{name}-json", 2);
                using var json = JsonDocument.Parse(options.RequireString(name + "-json"));
                if (json.RootElement.ValueKind != JsonValueKind.String) throw new CliException($"--{name}-json must contain a JSON string", 2);
                return json.RootElement.GetString()!;
            }
            var values = options.GetValues(name);
            if (values.Count != 1) throw new CliException($"--{name} requires exactly one value (empty string is allowed)", 2);
            return values[0];
        }
        return new BridgeRequest("set_building_configuration",
            ("buildingId", options.RequireInt("building-id")),
            ("property", options.RequireString("property")),
            ("valueJson", JsonSerializer.Serialize(Value("value"))),
            ("expectedValueJson", JsonSerializer.Serialize(Value("expected-value"))),
            ("dryRun", dryRun ? "true" : "false"),
            ("allowWrite", options.Has("allow-write") ? "true" : null));
    }
}
