using System.Text.Json;
using System.Text.Json.Nodes;
using Shapez2Automation;

namespace Shapez2Automation.Cli;

internal sealed partial class AutomationCli
{
    /// <summary>Offline mod-state commands; they read and move folders in the data directory and never use the bridge.</summary>
    internal static IReadOnlyDictionary<string, string[]> ModsOptions { get; } = new Dictionary<string, string[]>
    {
        ["mods-list"] = ["data-dir", "workshop-dir"],
        ["mods-snapshot"] = ["data-dir", "workshop-dir", "file"],
        ["mods-restore"] = ["data-dir", "workshop-dir", "file", "allow-write"],
        ["mods-enable"] = ["data-dir", "workshop-dir", "mod", "allow-write"],
        ["mods-disable"] = ["data-dir", "workshop-dir", "mod", "allow-write"],
        ["mods-locate-state"] = ["data-dir", "action", "file"],
    };

    private static JsonObject RunModsCommand(string command, OptionBag options)
    {
        try
        {
            string? dataDir = options.Has("data-dir") ? options.RequireString("data-dir") : null;
            if (command == "mods-locate-state")
            {
                string directory = GameModLocations.Resolve(dataDir).PersistentDataDirectory;
                string file = options.RequireString("file");
                return options.RequireString("action") switch
                {
                    "capture" => WorkflowTransport.Envelope(true, command, "succeeded", "data directory captured; change the mod state in the game menu once, quit, then run --action compare", ModStateProbe.Capture(directory, file)),
                    "compare" => WorkflowTransport.Envelope(true, command, "succeeded", "data directory compared with the capture", ModStateProbe.Compare(directory, file)),
                    _ => throw new ArgumentException("--action must be capture or compare"),
                };
            }

            var catalog = new GameModCatalog(GameModLocations.Resolve(dataDir, options.GetValues("workshop-dir")));
            bool allowWrite = options.Has("allow-write");
            switch (command)
            {
                case "mods-list":
                    ModListResult listing = catalog.List();
                    return WorkflowTransport.Envelope(true, command, "succeeded", $"{listing.Mods.Count} mods listed", listing.ToJson());
                case "mods-snapshot":
                    return WorkflowTransport.Envelope(true, command, "succeeded", "mod states recorded", catalog.CreateSnapshot(options.RequireString("file")).ToJson());
                case "mods-restore":
                    ModRestoreResult restore = catalog.Restore(options.RequireString("file"), allowWrite);
                    return WorkflowTransport.Envelope(restore.FullyRestored, command, restore.FullyRestored ? "succeeded" : "failed",
                        restore.FullyRestored ? "recorded local mods are in their snapshot state" : "some recorded mods could not be restored; see items",
                        restore.ToJson(), restore.FullyRestored ? null : ModFailure("restore-incomplete", "unknown"));
                default:
                    bool enable = command == "mods-enable";
                    ModToggleResult toggle = catalog.SetEnabled(options.RequireString("mod"), enable, allowWrite);
                    return WorkflowTransport.Envelope(true, command, "succeeded", toggle.Changed ? $"{toggle.Mod.Id} is now {toggle.CurrentState.ToString().ToLowerInvariant()}" : $"{toggle.Mod.Id} was already {toggle.CurrentState.ToString().ToLowerInvariant()}", toggle.ToJson());
            }
        }
        catch (ModOperationException error)
        {
            return WorkflowTransport.Envelope(false, command, "rejected", error.Message, new JsonObject(), ModFailure(error.Code, error.Code == "verification-failed" ? "unknown" : "not-modified"));
        }
        catch (Exception error) when (error is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            return WorkflowTransport.Envelope(false, command, "failed", error.Message, new JsonObject { ["exceptionType"] = error.GetType().Name }, ModFailure("mods_operation_failed", "unknown"));
        }
    }

    private static JsonObject ModFailure(string reasonCode, string writeOutcome) => new()
    {
        ["reasonCode"] = reasonCode,
        ["category"] = "mods",
        ["nextAction"] = "Correct the reported condition (for example close the game or free the destination) and rerun; inspect the mod folders if writeOutcome is unknown.",
        ["retryable"] = false,
        ["writeOutcome"] = writeOutcome,
    };
}
