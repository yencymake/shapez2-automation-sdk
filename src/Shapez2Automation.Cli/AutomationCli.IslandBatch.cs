using System.Text.Json;

namespace Shapez2Automation.Cli;

internal sealed partial class AutomationCli
{
    private BridgeRequest BuildFixtureBatchRequest(OptionBag options)
    {
        bool dryRun = options.Has("dry-run");
        if (!dryRun) {
            RequireWrite(options, "create-fixture-batch");
            if (!options.Has("confirm-create")) throw new CliException("create-fixture-batch requires --confirm-create", 2);
        }
        using var json = JsonDocument.Parse(File.ReadAllText(options.RequireString("file")));
        return new BridgeRequest("create_fixture_batch", ("fixturesJson", JsonSerializer.Serialize(json.RootElement)),
            ("dryRun", dryRun ? "true" : "false"), ("confirmCreate", options.Has("confirm-create") ? "true" : null),
            ("allowWrite", options.Has("allow-write") ? "true" : null), ("completionTimeoutMs", options.GetNullableInt("completion-timeout-ms")));
    }

    private BridgeRequest BuildDeleteIslandsRequest(OptionBag options)
    {
        bool dryRun = options.Has("dry-run");
        if (!dryRun) {
            RequireWrite(options, "delete-islands");
            if (!options.Has("confirm-delete")) throw new CliException("delete-islands requires --confirm-delete", 2);
        }
        return new BridgeRequest("delete_islands", ("islandIds", options.RequireString("island-ids")),
            ("dryRun", dryRun ? "true" : "false"), ("planToken", dryRun ? null : options.RequireString("plan-token")),
            ("expectedCount", dryRun ? null : options.RequireInt("expected-count")),
            ("expectedFingerprint", dryRun ? null : options.RequireString("expected-fingerprint")),
            ("expectedBridgeInstanceId", dryRun ? null : options.RequireString("expected-bridge-instance-id")),
            ("expectedSavegameUuid", dryRun ? null : options.RequireString("expected-savegame-uuid")),
            ("completionTimeoutMs", options.GetNullableInt("completion-timeout-ms")),
            ("allowWrite", options.Has("allow-write") ? "true" : null), ("confirmDelete", options.Has("confirm-delete") ? "true" : null));
    }

    private BridgeRequest BuildUiButtonRequest(OptionBag options, bool write)
    {
        bool path = options.Has("button-path");
        if (path && options.Has("text")) throw new CliException("choose --button-path or --text", 2);
        if (!path && options.Has("expected-instance-id")) throw new CliException("--expected-instance-id requires --button-path", 2);
        if (write) RequireWrite(options, "click-ui-button");
        return new BridgeRequest(write ? "click_ui_button" : "ui_button_status",
            ("text", path ? null : options.RequireString("text")), ("buttonPath", path ? options.RequireString("button-path") : null),
            ("expectedInstanceId", options.GetNullableInt("expected-instance-id")), ("allowWrite", write ? "true" : null));
    }
}
