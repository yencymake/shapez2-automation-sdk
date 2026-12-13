namespace Shapez2Automation.Cli;

internal sealed partial class AutomationCli
{
    private static readonly Dictionary<string, HashSet<string>> CommandOptionCatalog = new(StringComparer.OrdinalIgnoreCase)
    {
        ["version"] = [], ["about"] = [], ["state"] = [], ["launch-status"] = [], ["next-step"] = [], ["doctor"] = [], ["ping"] = [], ["status"] = [], ["runtime-conditions-snapshot"] = ["policy"], ["definition-status"] = [], ["menu-status"] = [], ["viewport-snapshot"] = [], ["player-action-history-snapshot"] = [], ["placement-observation-read"] = [], ["copy-selection"] = ["allow-write"], ["undo-player-action"] = ["allow-write"], ["save-game"] = ["allow-write"], ["stop-blueprint"] = ["allow-write"],
        ["capabilities"] = ["category", "stability", "summary", "limit"],
        ["feature-services"] = [],
        ["feature-action"] = ["service-id", "expected-service-instance-id", "action", "island-ids", "dry-run", "allow-write", "confirm-action"],
        ["feature-operation-status"] = ["service-id", "expected-service-instance-id", "operation-id"],
        ["feature-io-snapshot"] = ["service-id", "expected-service-instance-id", "island-ids"],
        ["latest-failure"] = ["limit"],
        ["failure-bundle"] = ["label", "limit", "output-dir"],
        ["smoke"] = ["allow-write", "include-fixture", "x", "y", "z"],
        ["cleanup-bridge-files"] = ["max-age-hours", "confirm-cleanup"],
        ["island-origin-lookup"] = ["origins"], ["building-definition-status"] = ["filter", "limit"],
        ["building-runtime-snapshot"] = ["definition-filter", "island-id", "limit"], ["building-configuration"] = ["building-id"],
        ["set-building-configuration"] = ["building-id", "property", "value", "value-json", "expected-value", "expected-value-json", "dry-run", "allow-write"],
        ["generator-quota"] = ["building-id", "action", "quantity", "unit", "dry-run", "allow-write"],
        ["building-acceptance-scope"] = ["action", "island-ids", "token", "confirm-probe", "allow-write"],
        ["generator-quota-probe"] = ["item-building-id", "second-item-building-id", "fluid-building-id", "confirm-probe", "allow-write"],
        ["edit-building"] = ["action", "building-id", "expected-edit-token", "island-id", "definition", "x", "y", "z", "rotation", "dry-run", "allow-write", "confirm-edit", "acceptance-token"],
        ["coordinate-overlay"] = ["enable", "disable", "max-labels"],
        ["open-test-save"] = ["allow-write"], ["list-islands"] = ["limit", "offset"], ["port-flow-snapshot"] = ["id", "include-internal-fluid-ports"],
        ["port-flow-observation"] = ["action", "token", "island-ids", "duration-ms", "allow-write"],
        ["notch-port-pair-probe"] = ["id"], ["platform-equivalence-snapshot"] = ["ids", "labels", "exclude-internal-fluid-ports"],
        ["graphics-settings-snapshot"] = ["observe-only"], ["graphics-settings-minimal"] = ["token", "allow-write"],
        ["graphics-settings-set"] = ["token", "option", "value", "allow-write"], ["graphics-settings-restore"] = ["token", "allow-write"],
        ["ui-snapshot"] = ["limit", "filter", "include-inactive"], ["placement-observation-start"] = ["allow-write"], ["placement-observation-stop"] = ["allow-write"],
        ["ui-button-status"] = ["text", "button-path", "expected-instance-id"], ["screen-hit-probe"] = ["x", "y", "include-nonselectable"],
        ["focus-island"] = ["id", "view-preset", "zoom", "native-zoom", "angle", "rotation-degrees"], ["focus-position"] = ["x", "y", "z", "zoom", "angle", "rotation-degrees"],
        ["focus-chunk"] = ["x", "y", "z", "zoom", "angle", "rotation-degrees"], ["capture-screenshot"] = ["path", "super-size"],
        ["focus-island-screenshot"] = ["id", "path", "view-preset", "zoom", "native-zoom", "angle", "rotation-degrees", "super-size"],
        ["click-ui-button"] = ["text", "button-path", "expected-instance-id", "allow-write"], ["paste-selection"] = ["token", "allow-write"],
        ["confirm-blueprint-placement-at-coordinate"] = ["x", "y", "z", "rotation", "allow-write"],
        ["select-island"] = ["id", "allow-write"], ["select-islands"] = ["island-ids", "allow-write"], ["island-batch-snapshot"] = ["island-ids", "coordinate-space"],
        ["delete-islands"] = ["island-ids", "plan-token", "expected-count", "expected-fingerprint", "expected-bridge-instance-id", "expected-savegame-uuid", "dry-run", "allow-write", "confirm-delete", "wait-complete", "completion-timeout-ms"], ["create-fixture-batch"] = ["file", "dry-run", "allow-write", "confirm-create", "wait-ready", "completion-timeout-ms"],
        ["fixture-batch-status"] = ["operation-id"], ["island-operation-status"] = ["plan-token"], ["ui-buttons"] = ["filter", "include-inactive", "limit"],
        ["place-fixture-island"] = ["dry-run", "allow-write", "expected-savegame-uuid", "x", "y", "z", "limit", "platform-definition", "rotation", "building", "building-resource-item"],
        ["set-research-level-fixture"] = ["research-id", "level", "confirm-research-fixture", "allow-write"],
        ["delete-island"] = ["id", "allow-write"], ["delete-building-action"] = ["id", "confirm-delete-building", "allow-write"],
        ["start-island-blueprint-preview"] = ["id", "allow-write"], ["start-blueprint-file-preview"] = ["path", "allow-write"],
    };

    private static void ValidateCommandOptions(string command, OptionBag options)
    {
        HashSet<string>? allowed;
        if (WorkflowOptions.TryGetValue(command, out string[]? workflowOptions)) allowed = workflowOptions.ToHashSet(StringComparer.OrdinalIgnoreCase);
        else if (ModsOptions.TryGetValue(command, out string[]? modsOptions)) allowed = modsOptions.ToHashSet(StringComparer.OrdinalIgnoreCase);
        else if (!CommandOptionCatalog.TryGetValue(command, out allowed)) return;
        foreach (string option in options.Names)
            if (option != "strict-exit-code" && !(option == "acceptance-token" && IsBridgeCommand(command)) && !allowed.Contains(option))
                throw new CliException($"Unknown option for {command}: --{option}", 2);
    }

    private static bool IsBridgeCommand(string command) =>
        CommandOptionCatalog.ContainsKey(command) && command is not ("version" or "about" or "state" or "launch-status" or "next-step" or "failure-bundle" or "smoke");

    private static void PrintCommandUsage(string command)
    {
        HashSet<string>? options;
        if (WorkflowOptions.TryGetValue(command, out string[]? workflowOptions)) options = workflowOptions.ToHashSet(StringComparer.OrdinalIgnoreCase);
        else if (ModsOptions.TryGetValue(command, out string[]? modsOptions)) options = modsOptions.ToHashSet(StringComparer.OrdinalIgnoreCase);
        else if (!CommandOptionCatalog.TryGetValue(command, out options))
        {
            PrintUsage();
            return;
        }
        HashSet<string> flags = ["allow-write", "confirm-cleanup", "confirm-create", "confirm-delete", "confirm-delete-building", "confirm-edit", "confirm-probe", "confirm-research-fixture", "confirm-place", "dry-run", "enable", "disable", "exclude-internal-fluid-ports", "include-fixture", "include-inactive", "include-internal-fluid-ports", "include-nonselectable", "observe-only", "wait-complete", "wait-ready", "launch", "handoff", "skip-main-menu"];
        string[] specs = options.OrderBy(name => name, StringComparer.Ordinal)
            .Select(name => flags.Contains(name) ? $"[--{name}]" : $"[--{name} VALUE]").ToArray();
        Console.WriteLine($"usage: shapez2-automation {command} {string.Join(' ', specs)}\n  Global: --root PATH --timeout SECONDS --strict-exit-code --help");
        if (command == "session-prepare")
        {
            Console.WriteLine("  --launch-mode Background|Foreground (default: Background on Windows, Foreground elsewhere; legacy alias: Steam)");
            Console.WriteLine("  --game-arg VALUE (repeatable; with --launch, forwarded verbatim to the game in order and recorded in session.json; Background launch only)");
            Console.WriteLine("  --skip-main-menu (test-only opt-in; with --launch in Background mode, passes --spz2-direct-load-test-save so the bridge skips the main menu and loads the configured test save directly without affecting normal play)");
        }
    }
}
