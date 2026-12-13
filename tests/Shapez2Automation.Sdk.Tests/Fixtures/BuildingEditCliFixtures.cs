using System.Text.Json;
using System.Text.Json.Nodes;

namespace Shapez2Automation.Sdk.Tests;

internal static class BuildingEditCliFixtures
{
    internal static void Verify(string root)
    {
        string run = Path.Combine(root, "artifacts", "building-edit-cli", Guid.NewGuid().ToString("N"));
        bool passed = false;
        try
        {
        string cli = Shapez2Automation.Shapez2AutomationPaths.ResolveBuiltAssembly(Path.Combine(root, "src", "Shapez2Automation.Cli"), "shapez2-automation.dll");
        if (!File.Exists(cli)) throw new FileNotFoundException("built CLI required", cli);
        int assertions = 0;
        void Require(bool value, string reason) { assertions++; if (!value) throw new InvalidOperationException(reason); }
        void Request(string name, string[] args, Action<Dictionary<string, string>> inspect, string? expectedBackendError = null)
        {
            string scope = Path.Combine(run, name), inbox = Path.Combine(scope, "inbox"), outbox = Path.Combine(scope, "outbox");
            Directory.CreateDirectory(inbox); Directory.CreateDirectory(outbox);
            var arrived = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var watcher = new FileSystemWatcher(inbox, "*.cmd") { NotifyFilter = NotifyFilters.FileName };
            watcher.Created += (_, e) => arrived.TrySetResult(e.FullPath);
            watcher.Renamed += (_, e) => arrived.TrySetResult(e.FullPath);
            watcher.EnableRaisingEvents = true;
            string log = Path.Combine(scope, "cli.log");
            var owner = Task.Run(() => LoggedProcess.Run(root, log, 15, "dotnet", new[] { cli, "--root", scope, "--timeout", "5", "--strict-exit-code" }.Concat(args)));
            try {
                if (!arrived.Task.Wait(TimeSpan.FromSeconds(10))) throw new InvalidOperationException("CLI did not publish command: " + log);
                using var commandStream = AtomicFilePublication.OpenReadShared(arrived.Task.Result);
                using var commandReader = new StreamReader(commandStream);
                string[] lines = commandReader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
                var values = lines.Select(line => line.Split('=', 2)).ToDictionary(parts => parts[0], parts => parts[1]);
                inspect(values);
                bool accepted = true;
                string? backendError = null;
                if (values["op"] == "edit_building") {
                    try { BuildingEditInput.ValidateGeometry(values); }
                    catch (ArgumentException error) { accepted = false; backendError = error.Message; }
                }
                if (expectedBackendError == null && !accepted) throw new InvalidOperationException("backend rejected CLI edit payload: " + backendError);
                if (expectedBackendError != null && (accepted || backendError?.Contains(expectedBackendError, StringComparison.OrdinalIgnoreCase) != true))
                    throw new InvalidOperationException($"expected backend edit rejection containing '{expectedBackendError}', got '{backendError ?? "accepted"}'");
                var reply = new JsonObject { ["id"] = values["id"], ["ok"] = accepted,
                    ["message"] = backendError ?? "accepted by shared building edit contract", ["data"] = new JsonObject { ["transportFixture"] = true } };
                AtomicFilePublication.WriteTextAtomic(Path.Combine(outbox, values["id"] + ".json"), reply.ToJsonString());
            }
            finally {
                if (!owner.Wait(TimeSpan.FromSeconds(20))) throw new InvalidOperationException("CLI owner did not terminate: " + log);
            }
            Require(expectedBackendError == null ? owner.Result == 0 : owner.Result != 0, "CLI transport fixture exit did not match backend validation: " + log);
        }
        string label = "  中文\nop=delete_island\nvalue=extra  ";
        Request("configuration-empty-and-newline", new[] { "set-building-configuration", "--building-id", "7", "--property", "text", "--value", label, "--expected-value", "", "--dry-run" }, fields => {
            Require(fields["op"] == "set_building_configuration", "multiline value injected a command");
            Require(JsonSerializer.Deserialize<string>(fields["valueJson"]) == label && JsonSerializer.Deserialize<string>(fields["expectedValueJson"]) == "", "JSON string transport lost exact text");
            Require(fields["dryRun"] == "true" && !fields.ContainsKey("allowWrite"), "dry-run write authority drift");
        });
        Request("quota-status", new[] { "generator-quota", "--building-id", "7", "--action", "status" }, fields => Require(fields["op"] == "generator_quota" && !fields.ContainsKey("allowWrite"), "quota status needs no write"));
        Request("configuration-option-like-text", new[] { "set-building-configuration", "--building-id", "7", "--property", "text", "--value-json", JsonSerializer.Serialize("--dry-run"), "--expected-value-json", JsonSerializer.Serialize("--allow-write"), "--dry-run" }, fields => Require(JsonSerializer.Deserialize<string>(fields["valueJson"]) == "--dry-run" && JsonSerializer.Deserialize<string>(fields["expectedValueJson"]) == "--allow-write", "option-like label text was parsed as command flags"));
        Request("quota-set", new[] { "generator-quota", "--building-id", "7", "--action", "set", "--quantity", "1.25", "--unit", "liters", "--allow-write" }, fields => Require(fields["quantity"] == "1.25" && fields["unit"] == "liters" && fields["allowWrite"] == "true", "quota request drift"));
        Request("edit-add-dry-run", new[] { "edit-building", "--action", "add", "--island-id", "9", "--definition", "native-definition", "--x", "0", "--y", "1", "--z", "0", "--dry-run" }, fields => Require(fields["op"] == "edit_building" && fields["islandId"] == "9" && !fields.ContainsKey("buildingId") && !fields.ContainsKey("expectedEditToken"), "add request drift"));
        Request("edit-move", new[] { "edit-building", "--action", "move", "--building-id", "7", "--expected-edit-token", "revision", "--island-id", "9", "--x", "1", "--y", "2", "--z", "3", "--dry-run" }, fields => Require(!fields.ContainsKey("definition") && !fields.ContainsKey("rotation"), "move emitted absent optional fields"));
        Request("edit-rotate", new[] { "edit-building", "--action", "rotate", "--building-id", "7", "--expected-edit-token", "revision", "--rotation", "1", "--dry-run" }, fields => Require(!fields.ContainsKey("definition") && !fields.ContainsKey("x") && !fields.ContainsKey("islandId"), "rotate emitted absent optional fields"));
        Request("edit-replace", new[] { "edit-building", "--action", "replace", "--building-id", "7", "--expected-edit-token", "revision", "--definition", "native-definition", "--allow-write", "--confirm-edit", "--acceptance-token", "fixture-scope" }, fields => Require(fields["allowWrite"] == "true" && fields["confirmEdit"] == "true" && fields["expectedEditToken"] == "revision" && fields["acceptanceToken"] == "fixture-scope", "edit authority or explicit fixture token drift"));
        Request("edit-delete", new[] { "edit-building", "--action", "delete", "--building-id", "7", "--expected-edit-token", "revision", "--dry-run" }, fields => Require(!fields.ContainsKey("definition") && !fields.ContainsKey("rotation") && !fields.ContainsKey("x"), "delete emitted absent optional fields"));
        Request("edit-invalid-missing-token", new[] { "edit-building", "--action", "rotate", "--building-id", "7", "--rotation", "1", "--dry-run" }, _ => { }, "expectedEditToken-is-required");
        Request("edit-invalid-empty-token", new[] { "edit-building", "--action", "delete", "--building-id", "7", "--expected-edit-token", "", "--dry-run" }, fields => Require(fields.ContainsKey("expectedEditToken") && fields["expectedEditToken"] == "", "explicit empty token must remain present"), "expectedEditToken-is-required");
        Request("edit-invalid-extraneous-definition", new[] { "edit-building", "--action", "move", "--building-id", "7", "--expected-edit-token", "revision", "--definition", "extra", "--x", "1", "--y", "2", "--z", "3", "--dry-run" }, _ => { }, "definition-is-only-valid");
        Request("delete-batch-preflight", new[] { "delete-islands", "--island-ids", "1,2,3", "--dry-run" }, fields => Require(fields["op"] == "delete_islands" && fields["dryRun"] == "true" && !fields.ContainsKey("allowWrite"), "batch preflight requested write authority"));
        Request("delete-batch", new[] { "delete-islands", "--island-ids", "1,2,3", "--plan-token", "plan", "--expected-count", "3", "--expected-fingerprint", "hash", "--expected-bridge-instance-id", "bridge", "--expected-savegame-uuid", "save", "--allow-write", "--confirm-delete" }, fields => Require(fields["op"] == "delete_islands" && fields["confirmDelete"] == "true" && fields["expectedCount"] == "3" && fields["expectedBridgeInstanceId"] == "bridge" && fields["expectedSavegameUuid"] == "save", "batch authority fields lost"));
        Request("native-icon-button", new[] { "click-ui-button", "--button-path", "HUD/Mass/Delete", "--expected-instance-id", "17", "--allow-write" }, fields => Require(fields["buttonPath"] == "HUD/Mass/Delete" && fields["expectedInstanceId"] == "17" && !fields.ContainsKey("text"), "icon button used text matching"));
        Request("batch-snapshot-local", new[] { "island-batch-snapshot", "--island-ids", "1,2", "--coordinate-space", "island-local" }, fields => Require(fields["coordinateSpace"] == "island-local" && !fields.ContainsKey("allowWrite"), "snapshot coordinate space drift"));
        Request("runtime-conditions-snapshot", new[] { "runtime-conditions-snapshot", "--policy", "visible-unfocused" }, fields =>
            Require(fields["op"] == "runtime_conditions_snapshot" && fields["policy"] == "visible-unfocused" && !fields.ContainsKey("allowWrite"), "runtime condition snapshot must be a read-only policy-bound wire request"));
        Request("port-flow-snapshot", new[] { "port-flow-snapshot", "--id", "42" }, fields => {
            Require(fields["op"] == "port_flow_snapshot" && fields["islandId"] == "42", "port-flow snapshot island id was not mapped to islandId");
            Require(Guid.TryParseExact(fields["id"], "N", out Guid requestId) && requestId.ToString("N") != "42", "port-flow request id is not a distinct transport GUID");
        });
        Request("feature-services", new[] { "feature-services" }, fields =>
            Require(fields["op"] == "feature_services" && !fields.ContainsKey("serviceId") && !fields.ContainsKey("expectedServiceInstanceId"), "feature discovery wire request must not require a service binding"));
        Request("feature-action", new[] { "feature-action", "--service-id", "fixture.optional", "--expected-service-instance-id", "instance-7", "--action", "convert", "--island-ids", "3,4", "--allow-write", "--confirm-action" }, fields =>
            Require(fields["op"] == "feature_action" && fields["serviceId"] == "fixture.optional" && fields["expectedServiceInstanceId"] == "instance-7" &&
                fields["action"] == "convert" && fields["islandIds"] == "3,4" && fields["allowWrite"] == "true" && fields["confirmAction"] == "true" &&
                fields["dryRun"] == "false", "confirmed feature action binding or authority wire fields drifted"));
        Request("feature-operation-status", new[] { "feature-operation-status", "--service-id", "fixture.optional", "--expected-service-instance-id", "instance-7", "--operation-id", "original-op" }, fields =>
            Require(fields["op"] == "feature_operation_status" && fields["serviceId"] == "fixture.optional" && fields["expectedServiceInstanceId"] == "instance-7" &&
                fields["operationId"] == "original-op" && !fields.ContainsKey("allowWrite"), "feature operation status must observe the exact binding read-only"));
        Request("feature-io-snapshot", new[] { "feature-io-snapshot", "--service-id", "fixture.optional", "--expected-service-instance-id", "instance-7", "--island-ids", "3,4" }, fields =>
            Require(fields["op"] == "feature_io_snapshot" && fields["serviceId"] == "fixture.optional" && fields["expectedServiceInstanceId"] == "instance-7" &&
                fields["islandIds"] == "3,4" && !fields.ContainsKey("allowWrite"), "feature I/O snapshot must preserve binding and remain read-only"));
        Request("batch-create-preflight", new[] { "create-fixture-batch", "--file", Path.Combine(root, "samples", "fixture-batch.json"), "--dry-run" }, fields => Require(JsonNode.Parse(fields["fixturesJson"])!["fixtures"]!.AsArray().Count == 2 && !fields.ContainsKey("allowWrite"), "fixture batch file transport drift"));
        foreach (var test in new[] {
            new[] { "delete-islands", "--island-ids", "1,2", "--allow-write" },
            new[] { "create-fixture-batch", "--file", Path.Combine(root, "samples", "fixture-batch.json"), "--allow-write" },
            new[] { "click-ui-button", "--button-path", "HUD/Delete", "--text", "Delete", "--allow-write" },
            new[] { "edit-building", "--action", "delete", "--building-id", "7", "--allow-write" },
            new[] { "generator-quota", "--building-id", "7", "--action", "clear" },
            new[] { "set-building-configuration", "--building-id", "7", "--property", "text", "--value", "x", "--expected-value", "" }
        }) {
            string scope = Path.Combine(run, "rejection-" + assertions);
            Directory.CreateDirectory(scope);
            Require(LoggedProcess.Run(root, Path.Combine(scope, "cli.log"), 15, "dotnet", new[] { cli, "--root", scope }.Concat(test)) != 0 && !Directory.Exists(Path.Combine(scope, "inbox")), "missing authority created a command");
        }
        Console.WriteLine($"PASS real CLI building-edit/port-flow transport: {assertions} assertions");
        passed = true;
        }
        finally
        {
            if (passed && Directory.Exists(run)) Directory.Delete(run, recursive: true);
        }
    }
}
