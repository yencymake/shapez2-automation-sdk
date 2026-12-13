using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Shapez2Automation.Contracts;

internal static class FeatureServiceContractFixtures
{
    internal static int Verify(string output, string candidate)
    {
        Directory.CreateDirectory(output);
        using var world = new OfflineBuildingWorld(output);
        using var bridge = new NativeBridgeHost(world, Path.Combine(output, "bridge"), candidate, beginAcceptanceScope: false);
        string expectedSaveUuid = world.SavegameInternalUuid;
        var checks = new JArray();
        void Require(bool value, string reason) { if (!value) throw new InvalidOperationException(reason); checks.Add(reason); }
        JObject Send(string op, Dictionary<string, string> fields, bool ok = true) => bridge.SendUnscoped(op, fields, ok);
        JObject Descriptor() => new() { ["protocolVersion"] = 1, ["controlPath"] = "mod-service", ["actions"] = new JArray(
            new JObject { ["id"] = "convert", ["requiresWrite"] = true, ["destructive"] = true, ["supportsDryRun"] = false }) };
        const string serviceId = "fixture.optional-service";
        int invocations = 0, writes = 0;
        string actionReply = "pending";
        string originalOperationId = null;
        string Handler(string json) {
            invocations++;
            JObject request = JObject.Parse(json);
            Require((int)request["gameProcessId"] == Environment.ProcessId && (string)request["savegameInternalUuid"] == expectedSaveUuid,
                "provider receives the real process and native save identity");
            switch ((string)request["kind"]) {
                case "action":
                    writes++;
                    originalOperationId = (string)request["operationId"];
                    if (actionReply == "throw") throw new InvalidOperationException("fixture exact provider error");
                    if (actionReply == "reject") return new JObject { ["ok"] = false, ["errorCode"] = "service/fixture-native-rejected", ["message"] = "original native rejection",
                        ["data"] = new JObject { ["nextAction"] = "inspect exact rejection", ["nativeReason"] = "fixture-reason" } }.ToString(Formatting.None);
                    return new JObject { ["ok"] = true, ["data"] = new JObject { ["accepted"] = true, ["operationId"] = originalOperationId, ["state"] = "pending" } }.ToString(Formatting.None);
                case "operation-status":
                    return new JObject { ["ok"] = true, ["data"] = new JObject { ["operationId"] = request["operationId"].DeepClone(), ["state"] = "succeeded" } }.ToString(Formatting.None);
                case "io-snapshot":
                    return new JObject { ["ok"] = true, ["data"] = new JObject { ["complete"] = true, ["endpoints"] = new JArray() } }.ToString(Formatting.None);
                default: throw new InvalidOperationException("unexpected test request kind");
            }
        }
        Require(!Send("feature_services", new())["data"]["services"].Any(row => (string)row["serviceId"] == serviceId), "bridge discovery works with no optional provider installed");
        const string malformedJsonId = "fixture.malformed-json";
        const string malformedActionId = "fixture.malformed-action";
        int invalidInvocations = 0;
        string InvalidHandler(string _) { invalidInvocations++; return "{}"; }
        var malformedAction = Descriptor();
        malformedAction["actions"][0]["supportsDryRun"] = "true";
        using var malformedJsonLease = FeatureServiceRegistry.Register(malformedJsonId, "{", InvalidHandler);
        using var malformedActionLease = FeatureServiceRegistry.Register(malformedActionId, malformedAction.ToString(Formatting.None), InvalidHandler);
        using (var lease = FeatureServiceRegistry.Register(serviceId, Descriptor().ToString(Formatting.None), Handler)) {
            var discovery = (JObject)Send("feature_services", new())["data"];
            JObject catalog = (JObject)discovery["services"].Single(row => (string)row["serviceId"] == serviceId);
            var invalidServices = (JArray)discovery["invalidServices"];
            Require((int)discovery["count"] == 1 && invalidServices.Count == 2 &&
                invalidServices.All(row => (string)row["errorCode"] == "service/invalid-descriptor" && !string.IsNullOrWhiteSpace((string)row["message"])) &&
                invalidServices.Select(row => (string)row["serviceId"]).ToHashSet().SetEquals(new[] { malformedJsonId, malformedActionId }),
                "malformed JSON and schema-invalid descriptors are reported per service alongside healthy providers");
            string instance = (string)catalog["serviceInstanceId"];
            Require(!string.IsNullOrWhiteSpace(instance) && (string)catalog["moduleVersionId"] == typeof(FeatureServiceContractFixtures).Module.ModuleVersionId.ToString("D"),
                "linked-source provider in another assembly retains actual callback module identity");
            Dictionary<string, string> Fields() => new() { ["serviceId"] = serviceId, ["expectedServiceInstanceId"] = instance,
                ["action"] = "convert", ["islandIds"] = OfflineBuildingWorld.Number(world.FirstIsland.Id).ToString(), ["allowWrite"] = "true", ["confirmAction"] = "true" };
            foreach (JObject invalid in invalidServices) {
                var invalidFields = Fields();
                invalidFields["serviceId"] = (string)invalid["serviceId"];
                invalidFields["expectedServiceInstanceId"] = (string)invalid["serviceInstanceId"];
                Require((string)Send("feature_action", invalidFields, false)["errorCode"] == "service/invalid-descriptor" && invalidInvocations == 0,
                    "targeting an invalid service rejects before invoking its callback");
            }
            var wrong = Fields(); wrong["expectedServiceInstanceId"] = "stale";
            Require((string)Send("feature_action", wrong, false)["errorCode"] == "service/instance-mismatch" && invocations == 0, "stale registration rejects before provider invocation");
            var unconfirmed = Fields(); unconfirmed.Remove("confirmAction");
            Require((string)Send("feature_action", unconfirmed, false)["errorCode"] == "service/confirmation-required" && invocations == 0, "destructive confirmation is enforced before delegation");
            var dry = Fields(); dry["dryRun"] = "true";
            Require((string)Send("feature_action", dry, false)["errorCode"] == "service/preflight-unsupported" && invocations == 0, "unsupported preflight never dispatches a Mod action");
            var noWrite = Fields(); noWrite.Remove("allowWrite");
            Send("feature_action", noWrite, false);
            Require(invocations == 0, "fixed-save bridge write gate precedes provider invocation");
            JObject accepted = Send("feature_action", Fields());
            Require((string)accepted["data"]["state"] == "pending" && (string)accepted["data"]["operationId"] == (string)accepted["id"] && writes == 1,
                "one action delegates once and returns stable pending ownership");
            JObject terminal = Send("feature_operation_status", new() { ["serviceId"] = serviceId, ["expectedServiceInstanceId"] = instance, ["operationId"] = originalOperationId });
            Require((string)terminal["data"]["state"] == "succeeded" && writes == 1, "read-only completion observes the original operation without repeating the action");
            Send("feature_io_snapshot", new() { ["serviceId"] = serviceId, ["expectedServiceInstanceId"] = instance, ["islandIds"] = OfflineBuildingWorld.Number(world.FirstIsland.Id).ToString() });
            Require(writes == 1, "optional logical I/O delegates only a read request");
            actionReply = "reject";
            JObject rejection = Send("feature_action", Fields(), false);
            Require((string)rejection["errorCode"] == "service/fixture-native-rejected" && (string)rejection["data"]["nativeReason"] == "fixture-reason",
                "Mod rejection code and original native reason are preserved");
            actionReply = "throw";
            Require((string)Send("feature_action", Fields(), false)["errorCode"] == "service/invocation-outcome-unknown", "callback failure preserves unknown write outcome rather than inviting a retry");
            bool duplicateRejected = false;
            try { using var duplicate = FeatureServiceRegistry.Register(serviceId, Descriptor().ToString(Formatting.None), Handler); }
            catch (InvalidOperationException) { duplicateRejected = true; }
            Require(duplicateRejected && FeatureServiceRegistry.Resolve(serviceId).InstanceId == instance, "duplicate registration cannot replace an active owner");
        }
        malformedJsonLease.Dispose();
        malformedActionLease.Dispose();
        Require(Send("feature_services", new())["data"]["invalidServices"] == null, "disposing invalid registrations clears their discovery diagnostics");
        Require(!Send("feature_services", new())["data"]["services"].Any(row => (string)row["serviceId"] == serviceId), "disposing the exact registration releases callbacks and discovery references");

        // Verify zero-dependency Provider SDK host end-to-end through the real bridge DLL.
        const string sdkServiceId = "fixture.provider-sdk-service";
        int sdkExecutions = 0, sdkPreflights = 0;
        var sdkHost = FeatureServiceHost.Create(sdkServiceId)
            .AddAction("transform", requiresWrite: true, destructive: true,
                execute: req => {
                    sdkExecutions++;
                    return FeatureInvocationResponse.Accepted(req.OperationId, "pending", "queued via provider SDK");
                },
                preflight: req => {
                    sdkPreflights++;
                    return FeatureInvocationResponse.OkData("{\"valid\":true,\"targetCount\":" + req.IslandIds.Length + "}", "preflight ok");
                },
                summary: "Transform islands via Provider SDK")
            .OnOperationStatus(req => FeatureInvocationResponse.OperationStatus(req.OperationId, "succeeded"))
            .OnIoSnapshot(req => FeatureInvocationResponse.IoSnapshot(true, "[{\"key\":\"in-0\",\"islandCount\":" + req.IslandIds.Length + "}]"));
        using (var sdkLease = sdkHost.Register())
        {
            var sdkDiscovery = (JObject)Send("feature_services", new())["data"];
            JObject sdkCatalog = (JObject)sdkDiscovery["services"].Single(row => (string)row["serviceId"] == sdkServiceId);
            string sdkInstance = (string)sdkCatalog["serviceInstanceId"];
            string islandArg = OfflineBuildingWorld.Number(world.FirstIsland.Id).ToString();

            JObject preflightResp = Send("feature_action", new() {
                ["serviceId"] = sdkServiceId, ["expectedServiceInstanceId"] = sdkInstance,
                ["action"] = "transform", ["islandIds"] = islandArg, ["dryRun"] = "true",
                ["allowWrite"] = "true", ["confirmAction"] = "true"
            });
            Require((bool)preflightResp["data"]["valid"] && (int)preflightResp["data"]["targetCount"] == 1 && sdkPreflights == 1 && sdkExecutions == 0,
                "Provider SDK routes dryRun to preflight without executing write action");

            JObject execResp = Send("feature_action", new() {
                ["serviceId"] = sdkServiceId, ["expectedServiceInstanceId"] = sdkInstance,
                ["action"] = "transform", ["islandIds"] = islandArg,
                ["allowWrite"] = "true", ["confirmAction"] = "true"
            });
            string sdkOpId = (string)execResp["data"]["operationId"];
            Require((string)execResp["data"]["state"] == "pending" && sdkExecutions == 1,
                "Provider SDK executes action and returns compliant accepted envelope");

            // Idempotency check on host directly with same operationId vs conflicting target
            string replayJson = sdkHost.HandleRequestJson(new JObject {
                ["protocolVersion"] = 1, ["kind"] = "action", ["action"] = "transform", ["operationId"] = sdkOpId,
                ["savegameInternalUuid"] = expectedSaveUuid, ["islandIds"] = new JArray(long.Parse(islandArg))
            }.ToString(Formatting.None));
            Require((bool)JObject.Parse(replayJson)["ok"] && sdkExecutions == 1,
                "Provider SDK replays initial response idempotently for identical operationId");
            string conflictJson = sdkHost.HandleRequestJson(new JObject {
                ["protocolVersion"] = 1, ["kind"] = "action", ["action"] = "transform", ["operationId"] = sdkOpId,
                ["savegameInternalUuid"] = expectedSaveUuid, ["islandIds"] = new JArray(long.Parse(islandArg) + 999)
            }.ToString(Formatting.None));
            Require((string)JObject.Parse(conflictJson)["errorCode"] == "service/operation-id-conflict" && sdkExecutions == 1,
                "Provider SDK rejects conflicting target under an existing operationId");

            JObject sdkStatus = Send("feature_operation_status", new() {
                ["serviceId"] = sdkServiceId, ["expectedServiceInstanceId"] = sdkInstance, ["operationId"] = sdkOpId
            });
            Require((string)sdkStatus["data"]["state"] == "succeeded", "Provider SDK serves operation-status");

            JObject sdkIo = Send("feature_io_snapshot", new() {
                ["serviceId"] = sdkServiceId, ["expectedServiceInstanceId"] = sdkInstance, ["islandIds"] = islandArg
            });
            Require((bool)sdkIo["data"]["complete"] && ((JArray)sdkIo["data"]["endpoints"]).Count == 1,
                "Provider SDK serves logical io-snapshot");
        }
        Require(!Send("feature_services", new())["data"]["services"].Any(row => (string)row["serviceId"] == sdkServiceId),
            "disposing Provider SDK lease cleanly unregisters service");

        // Verify FeatureJsonObject, FeatureIoSnapshotBuilder, TryGet*, UseBuiltInOperationStatus, exception ledger, and bounded eviction.
        const string enhancedSdkServiceId = "fixture.provider-sdk-enhanced";
        int enhancedExecutions = 0;
        bool shouldThrowInAction = false;
        FeatureServiceHost enhancedHost = null;
        enhancedHost = FeatureServiceHost.Create(enhancedSdkServiceId, maxTrackedOperations: 2)
            .AddAction("build", requiresWrite: true, destructive: true,
                execute: req => {
                    enhancedExecutions++;
                    if (shouldThrowInAction) throw new InvalidOperationException("simulated provider crash");
                    bool hasKind = req.TryGetString("kind", out string parsedKind);
                    bool hasProto = req.TryGetLong("protocolVersion", out long parsedProto);
                    bool hasAllow = req.TryGetBool("allowWrite", out bool parsedAllow);
                    Require(hasKind && parsedKind == "action" && hasProto && parsedProto == 1 && hasAllow && parsedAllow,
                        "FeatureInvocationRequest.TryGet* reads typed request fields");
                    return FeatureInvocationResponse.Accepted(req.OperationId, "pending", "queued",
                        new FeatureJsonObject().Set("customNote", "line1\n\"quoted\"").Set("count", req.IslandIds.Length));
                },
                preflight: req => FeatureInvocationResponse.OkData(
                    new FeatureJsonObject().Set("valid", true).SetLongArray("targets", req.IslandIds),
                    "preflight ok"),
                summary: "Build with enhanced host")
            .UseBuiltInOperationStatus()
            .OnIoSnapshot(req => new FeatureIoSnapshotBuilder()
                .AddEndpoint(new FeatureIoEndpoint(
                    key: "port-in-0",
                    medium: "item",
                    role: "input",
                    islandId: req.IslandIds[0],
                    x: 1, y: 2, z: 0,
                    readStatus: "confirmed",
                    extra: new FeatureJsonObject().Set("note", "ok")))
                .Build(complete: true, extra: new FeatureJsonObject().Set("endpointTotal", 1)));
        using (var enhancedLease = enhancedHost.Register())
        {
            var enhancedDiscovery = (JObject)Send("feature_services", new())["data"];
            JObject enhancedCatalog = (JObject)enhancedDiscovery["services"].Single(row => (string)row["serviceId"] == enhancedSdkServiceId);
            string enhancedInstance = (string)enhancedCatalog["serviceInstanceId"];
            string islandArg = OfflineBuildingWorld.Number(world.FirstIsland.Id).ToString();

            JObject preflightTyped = Send("feature_action", new() {
                ["serviceId"] = enhancedSdkServiceId, ["expectedServiceInstanceId"] = enhancedInstance,
                ["action"] = "build", ["islandIds"] = islandArg, ["dryRun"] = "true",
                ["allowWrite"] = "true", ["confirmAction"] = "true"
            });
            Require((bool)preflightTyped["data"]["valid"] && ((JArray)preflightTyped["data"]["targets"]).Count == 1,
                "FeatureJsonObject serializes preflight data cleanly");

            JObject ioTyped = Send("feature_io_snapshot", new() {
                ["serviceId"] = enhancedSdkServiceId, ["expectedServiceInstanceId"] = enhancedInstance, ["islandIds"] = islandArg
            });
            Require((bool)ioTyped["data"]["complete"] && (int)ioTyped["data"]["endpointTotal"] == 1 &&
                (string)ioTyped["data"]["endpoints"][0]["key"] == "port-in-0" &&
                (string)ioTyped["data"]["endpoints"][0]["readStatus"] == "confirmed" &&
                (string)ioTyped["data"]["endpoints"][0]["note"] == "ok",
                "FeatureIoSnapshotBuilder and FeatureIoEndpoint emit compliant JSON");

            // Operation 1: pending -> MarkOperationSucceeded
            JObject op1Resp = Send("feature_action", new() {
                ["serviceId"] = enhancedSdkServiceId, ["expectedServiceInstanceId"] = enhancedInstance,
                ["action"] = "build", ["islandIds"] = islandArg, ["allowWrite"] = "true", ["confirmAction"] = "true"
            });
            string op1Id = (string)op1Resp["data"]["operationId"];
            Require((string)op1Resp["data"]["customNote"] == "line1\n\"quoted\"",
                "FeatureJsonObject safely escapes special characters");
            JObject op1Pending = Send("feature_operation_status", new() {
                ["serviceId"] = enhancedSdkServiceId, ["expectedServiceInstanceId"] = enhancedInstance, ["operationId"] = op1Id
            });
            Require((string)op1Pending["data"]["state"] == "pending", "Built-in ledger initially reports pending");

            enhancedHost.MarkOperationSucceeded(op1Id, "done", new FeatureJsonObject().Set("completedCount", 1));
            JObject op1Done = Send("feature_operation_status", new() {
                ["serviceId"] = enhancedSdkServiceId, ["expectedServiceInstanceId"] = enhancedInstance, ["operationId"] = op1Id
            });
            Require((string)op1Done["data"]["state"] == "succeeded" && (int)op1Done["data"]["completedCount"] == 1,
                "MarkOperationSucceeded updates built-in ledger status");

            // Cross-savegame query must be rejected
            string wrongSaveStatus = enhancedHost.HandleRequestJson(new JObject {
                ["protocolVersion"] = 1, ["kind"] = "operation-status", ["operationId"] = op1Id,
                ["savegameInternalUuid"] = "different-save-uuid"
            }.ToString(Formatting.None));
            Require((string)JObject.Parse(wrongSaveStatus)["errorCode"] == "service/savegame-mismatch",
                "Built-in operation-status rejects mismatched savegameInternalUuid");

            // Unknown operationId query must be rejected
            JObject missingOpStatus = Send("feature_operation_status", new() {
                ["serviceId"] = enhancedSdkServiceId, ["expectedServiceInstanceId"] = enhancedInstance, ["operationId"] = "non-existent-op"
            }, ok: false);
            Require((string)missingOpStatus["errorCode"] == "service/operation-not-found",
                "Built-in operation-status rejects unknown operationId");

            // Operation 2: action throws -> bridge gets service/invocation-outcome-unknown; ledger records unknown and blocks replay
            shouldThrowInAction = true;
            int execBeforeCrash = enhancedExecutions;
            JObject crashedResp = Send("feature_action", new() {
                ["serviceId"] = enhancedSdkServiceId, ["expectedServiceInstanceId"] = enhancedInstance,
                ["action"] = "build", ["islandIds"] = islandArg, ["allowWrite"] = "true", ["confirmAction"] = "true"
            }, ok: false);
            string crashedOpId = (string)crashedResp["id"];
            Require((string)crashedResp["errorCode"] == "service/invocation-outcome-unknown" && enhancedExecutions == execBeforeCrash + 1,
                "Unhandled action exception preserves bridge service/invocation-outcome-unknown");

            JObject crashedStatus = Send("feature_operation_status", new() {
                ["serviceId"] = enhancedSdkServiceId, ["expectedServiceInstanceId"] = enhancedInstance, ["operationId"] = crashedOpId
            });
            Require((string)crashedStatus["data"]["state"] == "unknown",
                "Built-in ledger records unknown state after unhandled exception");

            string crashReplay = enhancedHost.HandleRequestJson(new JObject {
                ["protocolVersion"] = 1, ["kind"] = "action", ["action"] = "build", ["operationId"] = crashedOpId,
                ["savegameInternalUuid"] = expectedSaveUuid, ["islandIds"] = new JArray(long.Parse(islandArg))
            }.ToString(Formatting.None));
            Require((string)JObject.Parse(crashReplay)["errorCode"] == "service/invocation-outcome-unknown" && enhancedExecutions == execBeforeCrash + 1,
                "Replay of crashed operationId never re-executes action callback");

            // Operation 3: bounded FIFO eviction (maxTrackedOperations = 2 -> op1Id evicted, crashedOpId + op3Id retained)
            shouldThrowInAction = false;
            JObject op3Resp = Send("feature_action", new() {
                ["serviceId"] = enhancedSdkServiceId, ["expectedServiceInstanceId"] = enhancedInstance,
                ["action"] = "build", ["islandIds"] = islandArg, ["allowWrite"] = "true", ["confirmAction"] = "true"
            });
            string op3Id = (string)op3Resp["data"]["operationId"];
            enhancedHost.MarkOperationFailed(op3Id, "service/custom-fail", "failed later");
            JObject op3Status = Send("feature_operation_status", new() {
                ["serviceId"] = enhancedSdkServiceId, ["expectedServiceInstanceId"] = enhancedInstance, ["operationId"] = op3Id
            });
            Require((string)op3Status["data"]["state"] == "failed" && (string)op3Status["data"]["errorCode"] == "service/custom-fail",
                "MarkOperationFailed updates built-in ledger status");
            JObject evictedOp1 = Send("feature_operation_status", new() {
                ["serviceId"] = enhancedSdkServiceId, ["expectedServiceInstanceId"] = enhancedInstance, ["operationId"] = op1Id
            }, ok: false);
            Require((string)evictedOp1["errorCode"] == "service/operation-not-found",
                "Bounded operation ledger evicts oldest entry when maxTrackedOperations is exceeded");

            // Strict GetLongArray validation: reject malformed islandIds instead of silently skipping elements
            foreach (string malformedIslandRequest in new[]
            {
                "{\"kind\":\"action\",\"islandIds\":[101,\"bad\"]}",
                "{\"kind\":\"action\",\"islandIds\":[101,102.5]}",
                "{\"kind\":\"action\",\"islandIds\":[101,null]}",
                "{\"kind\":\"action\",\"islandIds\":\"101\"}",
            })
            {
                bool rejected = false;
                try { FeatureInvocationRequest.Parse(malformedIslandRequest); }
                catch (FormatException) { rejected = true; }
                Require(rejected, "FeatureInvocationRequest.Parse rejects non-integer islandIds: " + malformedIslandRequest);
            }
            Require(FeatureInvocationRequest.Parse("{\"kind\":\"operation-status\"}").IslandIds.Length == 0 &&
                FeatureInvocationRequest.Parse("{\"kind\":\"operation-status\",\"islandIds\":null}").IslandIds.Length == 0,
                "FeatureInvocationRequest.Parse permits omitted or null islandIds on non-target queries");

            // Strict JSON validation for trailing content, scalar type mismatches, overflow, and malformed numbers
            foreach (string malformedRequest in new[]
            {
                "{\"kind\":\"action\"} trailing",
                "{\"kind\":123}",
                "{\"kind\":\"action\",\"allowWrite\":\"true\"}",
                "{\"kind\":\"action\",\"protocolVersion\":\"1\"}",
                "{\"kind\":\"action\",\"confirmAction\":1}",
                "{\"kind\":\"action\",\"operationId\":99}",
                "{\"kind\":\"action\",\"protocolVersion\":-}",
                "{\"kind\":\"action\",\"protocolVersion\":1.}",
                "{\"kind\":\"action\",\"protocolVersion\":99999999999999999999}",
                "{\"kind\":\"action\",\"protocolVersion\":5000000000}",
            })
            {
                bool rejected = false;
                try { FeatureInvocationRequest.Parse(malformedRequest); }
                catch (FormatException) { rejected = true; }
                Require(rejected, "FeatureInvocationRequest.Parse fails closed on malformed request: " + malformedRequest);
            }
            FeatureInvocationRequest nullScalars = FeatureInvocationRequest.Parse("{\"kind\":\"action\",\"operationId\":null,\"allowWrite\":null}");
            Require(nullScalars.OperationId == string.Empty && !nullScalars.AllowWrite,
                "FeatureInvocationRequest.Parse treats explicit null optional scalars as absent defaults");
        }

        Require(world.Model.BuildingCount == 0, "generic service fixture changes no game model resources");
        File.WriteAllText(Path.Combine(output, "feature-service-contract-proof.json"), new JObject { ["checks"] = checks,
            ["layer"] = "offline-real-bridge-and-cross-assembly-provider", ["gameplayClaimed"] = false }.ToString());
        Console.WriteLine("PASS optional feature service contract: " + checks.Count + " assertions");
        return 0;
    }
}
