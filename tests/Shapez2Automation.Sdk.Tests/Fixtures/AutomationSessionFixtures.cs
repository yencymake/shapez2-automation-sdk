using System.Diagnostics;
using System.Text.Json.Nodes;
using Shapez2Automation;

namespace Shapez2Automation.Sdk.Tests;

internal static class AutomationSessionFixtures
{
    private static JsonObject Capabilities() => new() { ["commands"] = new JsonArray(
        new JsonObject { ["op"] = "ping", ["requiresWrite"] = false, ["parameters"] = new JsonArray("timeoutProbe") },
        new JsonObject { ["op"] = "placement_observation_start", ["requiresWrite"] = true, ["parameters"] = new JsonArray() },
        new JsonObject { ["op"] = "placement_observation_stop", ["requiresWrite"] = true, ["parameters"] = new JsonArray() },
        new JsonObject { ["op"] = "port_flow_observation", ["requiresWrite"] = true, ["parameters"] = new JsonArray("action", "token", "islandIds") },
        new JsonObject { ["op"] = "feature_action", ["requiresWrite"] = true, ["destructive"] = true,
            ["parameters"] = new JsonArray("serviceId", "expectedServiceInstanceId", "action", "islandIds", "confirmAction", "dryRun") },
        new JsonObject { ["op"] = "feature_operation_status", ["requiresWrite"] = false,
            ["parameters"] = new JsonArray("serviceId", "expectedServiceInstanceId", "operationId") },
        new JsonObject { ["op"] = "delete_islands", ["requiresWrite"] = true, ["destructive"] = true,
            ["parameters"] = new JsonArray("islandIds", "dryRun", "planToken", "expectedCount", "expectedFingerprint", "expectedBridgeInstanceId", "expectedSavegameUuid", "confirmDelete") },
        new JsonObject { ["op"] = "select_islands", ["requiresWrite"] = true, ["parameters"] = new JsonArray("islandIds") },
        new JsonObject { ["op"] = "create_fixture_batch", ["requiresWrite"] = true, ["destructive"] = true, ["parameters"] = new JsonArray("fixturesJson", "confirmCreate") }) };

    internal static int Verify(string repo)
    {
        PhaseBudgetFixtures.Verify();
        string scope = Path.Combine(repo, "artifacts", "session-fixtures", Guid.NewGuid().ToString("N"));
        bool passed = false;
        try
        {
        int exitWaitAssertions = OwnedGameExitWaitFixtures.Verify(typeof(LoggedProcess).Assembly.Location, Path.Combine(scope, "exit-wait"));
        string bridge = Path.Combine(scope, "bridge"), run = Path.Combine(scope, "run"), cli = Shapez2AutomationPaths.ResolveBuiltAssembly(Path.Combine(repo, "src", "Shapez2Automation.Cli"), "shapez2-automation.dll");
        string toolingAssembly = typeof(LoggedProcess).Assembly.Location;
        string probeAssembly = Path.Combine(Path.GetDirectoryName(toolingAssembly)!, "Shapez2AutomationSessionProbeFixture.dll");
        if (!File.Exists(probeAssembly)) throw new FileNotFoundException("generic prebuilt session probe fixture required", probeAssembly);
        Directory.CreateDirectory(Path.Combine(bridge, "inbox")); Directory.CreateDirectory(Path.Combine(bridge, "outbox")); Directory.CreateDirectory(run);
        if (!File.Exists(cli)) throw new FileNotFoundException("built CLI required", cli);
        int handled = 0, assertions = 0, inventoryFailuresRemaining = 0, createdOperations = 0, failedCreateRemaining = 0, deletionOperations = 0, omitRuntimeConditionsRemaining = 0;
        string activePortFlowToken = "";
        bool blueprintPlaced = false;
        int featureWrites = 0, featureStatusPolls = 0, delayFeatureActionRemaining = 0;
        var operations = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var operationStates = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var observerTokens = new System.Collections.Concurrent.ConcurrentQueue<string>();
        int observerStatusHadWriteAuthority = 0;
        var creationPolls = new System.Collections.Concurrent.ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        var deletionPolls = new System.Collections.Concurrent.ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        var featurePolls = new System.Collections.Concurrent.ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        void Require(bool value, string reason) { assertions++; if (!value) throw new InvalidOperationException(reason); }
        var ownerPublished=typeof(AutomationSessionClient).Assembly.GetType("Shapez2Automation.AutomationSession")!
            .GetMethod("ProbeOwnerPublished",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!;
        bool Published(JsonObject row)=>(bool)ownerPublished.Invoke(null,new object[]{row})!;
        Require(!Published(new JsonObject{["wrapper_pid"]=123}),"Collector preparation is not probe identity");
        Require(!Published(new JsonObject{["owner_pid"]=null})&&!Published(new JsonObject{["owner_pid"]=0}),"Missing or zero probe PID published running");
        Require(Published(new JsonObject{["owner_pid"]=123}),"Actual probe PID must permit identity binding");
        var cleanupWindow=typeof(AutomationSessionClient).Assembly.GetType("Shapez2Automation.AutomationSession")!
            .GetMethod("ValidateFailedRunnerCleanupWindow",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!;
        var launchStart=DateTimeOffset.Parse("2026-11-05T00:00:00Z");
        var failedLaunch=new JsonObject{["schemaVersion"]=1,["mode"]="session-ready",["phase"]="cleanup",["terminalState"]="running",
            ["gameProcessId"]=123,["startedUtc"]=launchStart.ToString("O"),["updatedUtc"]=launchStart.AddSeconds(60).ToString("O")};
        bool CleanupAllowed(JsonObject row,int pid,DateTimeOffset at)
        {try{cleanupWindow.Invoke(null,new object[]{row,pid,at});return true;}catch(System.Reflection.TargetInvocationException e)when(e.InnerException is InvalidOperationException){return false;}}
        Require(CleanupAllowed(failedLaunch,123,launchStart.AddSeconds(1)),"Cleanup must recognize the exact failed launch process window");
        Require(!CleanupAllowed(failedLaunch,124,launchStart.AddSeconds(1))&&!CleanupAllowed(failedLaunch,123,launchStart.AddSeconds(-1))&&
            !CleanupAllowed(failedLaunch,123,launchStart.AddSeconds(61)),"Cleanup must reject different, preexisting and reused game processes");
        var notCleanup=(JsonObject)failedLaunch.DeepClone();notCleanup["phase"]="waiting-main-menu";
        Require(!CleanupAllowed(notCleanup,123,launchStart.AddSeconds(1)),"An incomplete launch has no cleanup witness");
        using var stop = new CancellationTokenSource();
        var identityStart = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string arg in new[] { toolingAssembly, "process-child", Path.Combine(scope, "identity-child.done"), "60000", "0" }) identityStart.ArgumentList.Add(arg);
        using Process identityProcess = Process.Start(identityStart) ?? throw new InvalidOperationException("session fixture identity process failed to start");
        Task server = Task.Run(async () => {
            while (!stop.IsCancellationRequested) {
                foreach (string path in Directory.EnumerateFiles(Path.Combine(bridge, "inbox"), "*.cmd")) {
                    try {
                        string[] lines = File.ReadAllLines(path);
                        var fields = lines.Where(line => line.Contains('=')).Select(line => line.Split('=', 2)).ToDictionary(pair => pair[0], pair => pair[1]);
                        string op = fields["op"], id = fields["id"];
                        operations.Enqueue(op + ":" + fields.GetValueOrDefault("action", ""));
                        if (op == "port_flow_observation") {
                            observerTokens.Enqueue(fields.GetValueOrDefault("action", "") + ":" + fields.GetValueOrDefault("token", ""));
                            if (fields.GetValueOrDefault("action") == "status" && fields.ContainsKey("allowWrite")) Interlocked.Exchange(ref observerStatusHadWriteAuthority, 1);
                        }
                        if (op == "ping" && fields.GetValueOrDefault("timeoutProbe") == "true") await Task.Delay(1400, stop.Token);
                        if (op == "feature_action" && fields.GetValueOrDefault("action") == "unknown-recovery" && Interlocked.Exchange(ref delayFeatureActionRemaining, 0) != 0)
                            await Task.Delay(1400, stop.Token);
                        bool ok = true;
                        JsonObject data;
                        if (op == "port_flow_observation") {
                            string token=fields.GetValueOrDefault("token","");
                            string action=fields.GetValueOrDefault("action","");
                            if(action=="start")activePortFlowToken=token;
                            else if(token!=activePortFlowToken)ok=false;
                            data=new JsonObject{["state"]=!ok?"unknown":action=="stop"?"stopped":"active",["token"]=token,["attachedHookCount"]=ok&&action=="stop"?0:1};
                        } else if (op == "confirm_blueprint_placement_at_coordinate") {
                            blueprintPlaced=true;data=new JsonObject{["state"]="succeeded"};
                        } else if (op == "feature_action") {
                            Interlocked.Increment(ref featureWrites);
                            data = new JsonObject { ["accepted"] = true, ["operationId"] = id, ["state"] = "pending",
                                ["serviceId"] = fields.GetValueOrDefault("serviceId"), ["serviceInstanceId"] = fields.GetValueOrDefault("expectedServiceInstanceId") };
                        } else if (op == "feature_operation_status") {
                            string operationId = fields.GetValueOrDefault("operationId") ?? "";
                            int poll = featurePolls.AddOrUpdate(operationId, 1, (_, count) => count + 1);
                            Interlocked.Increment(ref featureStatusPolls);
                            data = new JsonObject { ["operationId"] = fields.GetValueOrDefault("operationId"),
                                ["state"] = poll == 1 ? "pending" : "succeeded",
                                ["serviceId"] = fields.GetValueOrDefault("serviceId"), ["serviceInstanceId"] = fields.GetValueOrDefault("expectedServiceInstanceId") };
                        } else if (op == "create_fixture_batch") {
                            int index = Interlocked.Increment(ref createdOperations);
                            bool fail = Interlocked.Exchange(ref failedCreateRemaining, 0) > 0;
                            string operationId = fail ? "fixture-creation-failure" : "fixture-creation-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
                            data = new JsonObject { ["state"] = "pending", ["accepted"] = true, ["operationId"] = operationId, ["createdIslandIds"] = new JsonArray() };
                        } else if (op == "fixture_batch_status") {
                            string operationId = fields.GetValueOrDefault("operationId") ?? throw new InvalidOperationException("fixture status omitted operationId");
                            int poll = creationPolls.AddOrUpdate(operationId, 1, (_, count) => count + 1);
                            bool failed = operationId == "fixture-creation-failure";
                            string state = poll == 1 ? "pending" : failed ? "failed" : "succeeded";
                            uint resourceId = failed ? 77u : uint.Parse(operationId[(operationId.LastIndexOf('-') + 1)..], System.Globalization.CultureInfo.InvariantCulture) + 70u;
                            ok = state != "failed";
                            data = new JsonObject { ["state"] = state, ["operationId"] = operationId,["nativePlacementFinished"] = state != "pending", ["createdIslandIds"] = poll == 1 ? new JsonArray() : new JsonArray(resourceId) };
                            operationStates.Enqueue(op + ":" + state); operations.Enqueue(op + ":" + state);
                        } else if (op == "delete_islands" && fields.GetValueOrDefault("dryRun") == "true") {
                            int index = Interlocked.Increment(ref deletionOperations);
                            data = new JsonObject { ["planToken"] = "fixture-plan-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + (fields.GetValueOrDefault("islandIds") == "72" ? "-fail" : fields.GetValueOrDefault("islandIds") == "73"?"-immediate":""), ["expectedFingerprint"] = "fixture-hash", ["bridgeInstanceId"] = "fixture-instance", ["savegameInternalUuid"] = "fixture-save" };
                        } else if (op == "island_operation_status") {
                            string planToken = fields.GetValueOrDefault("planToken") ?? throw new InvalidOperationException("delete status omitted planToken");
                            int poll = deletionPolls.AddOrUpdate(planToken, 1, (_, count) => count + 1);
                            string state = poll == 1 ? "pending" : planToken.EndsWith("-fail", StringComparison.Ordinal) ? "failed" : "succeeded";
                            data = new JsonObject { ["state"] = state }; operationStates.Enqueue(op + ":" + state); operations.Enqueue(op + ":" + state);
                        } else {
                            data = op switch {
                                "status" => new JsonObject { ["targetTestSaveLoaded"] = true, ["writeCommandsAllowed"] = true, ["bridgeProcessId"] = identityProcess.Id,
                                    ["bridgeInstanceId"] = "fixture-instance", ["savegameInternalUuid"] = "fixture-save",
                                    ["runtimeConditions"] = new JsonObject { ["observationStatus"] = "observed", ["applicationFocused"] = false,
                                        ["window"] = new JsonObject { ["observable"] = false, ["reason"] = "headless-fixture" },
                                        ["performance"] = new JsonObject { ["status"] = "not-evaluated", ["reason"] = "explicit-policy-not-selected" } } },
                                "capabilities" => Capabilities(),
                                "ping" => new JsonObject { ["state"] = "succeeded", ["fixture"] = true },
                                "placement_observation_start" or "placement_observation_stop" => new JsonObject { ["state"] = "succeeded" },
                                "blueprint_inspect" => new JsonObject { ["islandCount"] = 1, ["buildingCount"] = 0 },
                                "blueprint_start_preview" or "stop_blueprint" => new JsonObject { ["state"] = "succeeded" },
                                "list_islands" => new JsonObject { ["total"] = blueprintPlaced?1:0, ["items"] = blueprintPlaced?new JsonArray(new JsonObject{["id"]=91u}):new JsonArray() },
                                "island_batch_snapshot" => new JsonObject { ["items"] = new JsonArray(new JsonObject{["id"]=91u,["buildings"]=new JsonArray()}) },
                                "island_resource_status" => new JsonObject { ["missingIslandIds"] = new JsonArray() },
                                "select_islands" => new JsonObject { ["state"] = "succeeded" },
                                "delete_islands" => new JsonObject { ["state"] = fields.GetValueOrDefault("planToken","").EndsWith("-immediate",StringComparison.Ordinal)?"succeeded":"pending", ["planToken"] = fields.GetValueOrDefault("planToken") },
                                _ => throw new InvalidOperationException("unexpected session fixture operation: " + op)
                            };
                        if (op == "status" && Interlocked.Exchange(ref omitRuntimeConditionsRemaining, 0) != 0)
                            data.Remove("runtimeConditions");
                            if (op == "delete_islands") operationStates.Enqueue(op + ":" + data["state"]!.GetValue<string>());
                        }
                        if (op == "island_resource_status" && Volatile.Read(ref inventoryFailuresRemaining) > 0 && Interlocked.Decrement(ref inventoryFailuresRemaining) >= 0) ok = false;
                        AtomicFilePublication.WriteTextAtomic(Path.Combine(bridge, "outbox", id + ".json"), new JsonObject { ["id"] = id, ["ok"] = ok, ["data"] = data }.ToJsonString());
                        File.Move(path, Path.Combine(bridge, "processed-" + Path.GetFileName(path)), true); Interlocked.Increment(ref handled);
                    } catch (IOException) { }
                }
                await Task.Delay(20, stop.Token);
            }
        }, stop.Token);
        try {
            string script = Path.Combine(scope, "matrix.json");
            File.WriteAllText(script, "{\"matrix\":{\"variant\":[1,2]},\"steps\":[{\"name\":\"probe\",\"op\":\"ping\",\"parameters\":{},\"assert\":[{\"path\":\"data.fixture\",\"equals\":true}]},{\"name\":\"create\",\"op\":\"create_fixture_batch\",\"parameters\":{\"fixturesJson\":{\"fixtures\":[]},\"confirmCreate\":true}}]}");
            JsonObject prepared = Invoke("session-prepare", "--run-dir", run);
            Require(prepared["ok"]?.GetValue<bool>() == true, "attach prepare failed: " + prepared.ToJsonString());
            JsonObject preparedManifest = JsonNode.Parse(File.ReadAllText(Path.Combine(run, "session.json")))!.AsObject();
            Require(preparedManifest["runtimeConditions"]?["observationStatus"]?.GetValue<string>() == "observed" &&
                preparedManifest["observedStatus"]?["runtimeConditions"]?["window"]?["reason"]?.GetValue<string>() == "headless-fixture",
                "prepare must persist the raw status runtime sample without making a second status request");
            string launchWarningRun = Path.Combine(scope, "launch-warning");
            Directory.CreateDirectory(launchWarningRun);
            var pendingLaunch = (JsonObject)preparedManifest.DeepClone();
            pendingLaunch["runDirectory"] = launchWarningRun;
            pendingLaunch["state"] = "launch-pending";
            pendingLaunch["ownsGame"] = true;
            pendingLaunch["bridgeInstanceId"] = null;
            pendingLaunch["collectorPid"] = identityProcess.Id;
            pendingLaunch["collectorStartedUtc"] = identityProcess.StartTime.ToUniversalTime().ToString("O");
            string launchWarningManifest = Path.Combine(launchWarningRun, "session.json");
            File.WriteAllText(launchWarningManifest, pendingLaunch.ToJsonString());
            var warning = new JsonObject { ["code"] = "background-window-protection-unavailable", ["message"] = "Window was already visible." };
            var runnerStatus = new JsonObject {
                ["schemaVersion"] = 1, ["mode"] = "session-ready", ["terminalState"] = "succeeded",
                ["runnerPid"] = identityProcess.Id, ["gameProcessId"] = identityProcess.Id,
                ["startedUtc"] = identityProcess.StartTime.ToUniversalTime().ToString("O"), ["warnings"] = new JsonArray(warning)
            };
            File.WriteAllText(Path.Combine(launchWarningRun, "runner-status.json"), runnerStatus.ToJsonString());
            JsonObject warnedStatus = Invoke("--strict-exit-code", "session-status", "--run-dir", launchWarningRun);
            Require(warnedStatus["ok"]?.GetValue<bool>() == true && warnedStatus["data"]?["state"]?.GetValue<string>() == "ready" &&
                JsonNode.DeepEquals(warnedStatus["data"]?["launchWarnings"]?[0], warning) &&
                JsonNode.DeepEquals(JsonNode.Parse(File.ReadAllText(launchWarningManifest))?["launchWarnings"]?[0], warning),
                "the recovered ready session must return and persist the Runner window warning");
            var publicClient = AutomationSessionClient.Open(run, bridge, TimeSpan.FromSeconds(5));
            JsonObject publicPing = publicClient.SendAsync("ping", new Dictionary<string,string>(), TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();
            Require(publicPing["ok"]?.GetValue<bool>() == true &&
                JsonNode.Parse(File.ReadAllText(Path.Combine(run, "session.json")))!["commands"]!.AsArray().OfType<JsonObject>().Any(row => row["id"]?.GetValue<string>() == publicPing["id"]?.GetValue<string>() && row["state"]?.GetValue<string>() == "responded"),
                "public in-process client must return the bridge response and durably journal its actual command id");
            int pingCountBeforeInvalid = operations.Count(value => value.StartsWith("ping:", StringComparison.Ordinal));
            bool newlineRejected=false;
            try { publicClient.SendAsync("ping",new Dictionary<string,string>{{"timeoutProbe","bad\nline"}},TimeSpan.FromSeconds(2)).GetAwaiter().GetResult(); }
            catch(ArgumentException){newlineRejected=true;}
            bool unsupportedRejected=false;
            try { publicClient.SendAsync("not_a_catalogued_operation",new Dictionary<string,string>(),TimeSpan.FromSeconds(2)).GetAwaiter().GetResult(); }
            catch(ArgumentException){unsupportedRejected=true;}
            JsonObject validationManifest=JsonNode.Parse(File.ReadAllText(Path.Combine(run,"session.json")))!.AsObject();
            Require(newlineRejected&&unsupportedRejected&&operations.Count(value=>value.StartsWith("ping:",StringComparison.Ordinal))==pingCountBeforeInvalid&&
                !validationManifest["commands"]!.AsArray().OfType<JsonObject>().Any(row=>row["op"]?.GetValue<string>()=="ping"&&row["parameters"]?["timeoutProbe"]?.GetValue<string>()=="bad\nline")&&
                !validationManifest["commands"]!.AsArray().OfType<JsonObject>().Any(row=>row["op"]?.GetValue<string>()=="not_a_catalogued_operation"&&row["state"]?.GetValue<string>()=="unknown"),
                "unsupported operations and newline transport fields must fail before publication and must not leave unknown journal owners");
            string longBudgetRun=Path.Combine(scope,"long-budget-run");
            JsonObject longBudgetPrepared=InvokeTimed(900,"session-prepare","--run-dir",longBudgetRun);
            Require(longBudgetPrepared["ok"]?.GetValue<bool>()==true&&longBudgetPrepared["data"]?["state"]?.GetValue<string>()=="ready"&&
                JsonNode.Parse(File.ReadAllText(Path.Combine(longBudgetRun,"session.json")))!["commands"]!.AsArray().OfType<JsonObject>().Any(row=>row["op"]?.GetValue<string>()=="status"&&row["state"]?.GetValue<string>()=="responded"),
                "a 900-second session budget must cap each bridge RPC to its supported maximum and complete a prompt fake-bridge prepare");
            Require(Invoke("session-close","--run-dir",longBudgetRun,"--allow-write")["ok"]?.GetValue<bool>()==true,"long-budget fake session did not close");
            bool unauthorizedWriteRejected = false;
            try { publicClient.SendAsync("placement_observation_start", new Dictionary<string,string>(), TimeSpan.FromSeconds(2)).GetAwaiter().GetResult(); }
            catch (InvalidOperationException) { unauthorizedWriteRejected = true; }
            Require(unauthorizedWriteRejected, "public client must reject a write before dispatch when caller authority is absent");
            JsonObject probeRun = Invoke("session-run", "--run-dir", run, "--probe", probeAssembly, "--allow-write");
            JsonObject probeManifest = JsonNode.Parse(File.ReadAllText(Path.Combine(run, "session.json")))!.AsObject();
            Require(probeRun["ok"]?.GetValue<bool>() == true && probeManifest["probeState"]?.GetValue<string>() == "succeeded" &&
                probeManifest["probeOwnerPid"]?.GetValue<int>() > 0 && probeManifest["probeOwnerStartedUtc"] != null &&
                File.Exists(Path.Combine(run, "session-probe.stdout.log.process.json")) &&
                probeManifest["resources"]!.AsArray().Any(row => row?["releasedBy"]?.GetValue<string>() == "observed-delete-command") &&
                probeManifest["resources"]!.AsArray().Any(row => row?["released"]?.GetValue<bool>() == false) &&
                probeManifest["restorations"]!.AsArray().Any(row => row?["op"]?.GetValue<string>() == "placement_observation_stop" && row?["released"]?.GetValue<bool>() == false),
                "prebuilt probe must use canonical collector, bind its exact process identity and persist stdout/process manifest: " + probeRun.ToJsonString());
            JsonObject[] leases=probeManifest["restorations"]!.AsArray().OfType<JsonObject>().Where(row=>row["op"]?.GetValue<string>()=="port_flow_observation").ToArray();
            Require(leases.Length==2&&leases.All(row=>row["released"]?.GetValue<bool>()==true),"two explicit observation leases release only their matching tokens before another lease starts");
            Require(probeManifest["resources"]!.AsArray().Any(row=>row?["islandId"]?.GetValue<uint>()==73&&row?["released"]?.GetValue<bool>()==true),"immediately completed native deletion releases the exact owned resource without a status replay");
            JsonObject placementResource=probeManifest["resources"]!.AsArray().OfType<JsonObject>().Single(row=>row["islandId"]?.GetValue<uint>()==91);
            Require(probeManifest["commands"]!.AsArray().Any(row=>row?["id"]?.GetValue<string>()==placementResource["commandId"]?.GetValue<string>()&&row?["op"]?.GetValue<string>()=="confirm_blueprint_placement_at_coordinate"),"typed blueprint client preserves returned JSON and records exact native placement provenance");
            Require(probeManifest["restorations"]!.AsArray().Any(row=>row?["op"]?.GetValue<string>()=="stop_blueprint"&&row?["released"]?.GetValue<bool>()==true),"typed blueprint preview uses the shared restoration lifecycle");
            string legacyStatusRun = Path.Combine(scope, "legacy-status-run");
            Interlocked.Exchange(ref omitRuntimeConditionsRemaining, 1);
            JsonObject legacyPrepared = Invoke("session-prepare", "--run-dir", legacyStatusRun);
            JsonObject legacyManifest = JsonNode.Parse(File.ReadAllText(Path.Combine(legacyStatusRun, "session.json")))!.AsObject();
            Require(legacyPrepared["ok"]?.GetValue<bool>() == true && legacyManifest["runtimeConditions"]?["observationStatus"]?.GetValue<string>() == "unsupported" &&
                legacyManifest["runtimeConditions"]?["reason"]?.GetValue<string>() == "bridge-status-does-not-include-runtimeConditions",
                "old bridge status must be explicitly unsupported without inferred focus/window defaults");
            JsonObject result = Invoke("session-run", "--run-dir", run, "--file", script, "--allow-write");
            Require(result["ok"]?.GetValue<bool>() == true && result["data"]?["cases"]?.AsArray().Count == 2, "matrix script did not run both cases: " + result.ToJsonString());
            string[] lifecycle = operations.ToArray();
            int firstCreate = Array.FindIndex(lifecycle, value => value.StartsWith("create_fixture_batch:", StringComparison.Ordinal));
            int secondCreate = Array.FindIndex(lifecycle, firstCreate + 1, value => value.StartsWith("create_fixture_batch:", StringComparison.Ordinal));
            int firstDeleteComplete = Array.FindIndex(lifecycle, firstCreate + 1, value => value == "island_operation_status:succeeded");
            Require(firstCreate >= 0 && secondCreate > firstDeleteComplete && firstDeleteComplete > firstCreate &&
                lifecycle.Skip(firstCreate).Take(secondCreate - firstCreate).Contains("fixture_batch_status:pending") &&
                lifecycle.Skip(firstCreate).Take(secondCreate - firstCreate).Contains("fixture_batch_status:succeeded") &&
                lifecycle.Skip(firstCreate).Take(secondCreate - firstCreate).Contains("island_operation_status:pending"),
                "async creation and deletion did not observe pending then terminal before the next matrix case: " + string.Join(',', lifecycle));
            JsonObject runManifest = JsonNode.Parse(File.ReadAllText(Path.Combine(run, "session.json")))!.AsObject();
            Require(runManifest["resources"]!.AsArray().All(row => row?["released"]?.GetValue<bool>() == true), "first/second matrix case resources were not automatically cleaned");
            string publicFeatureRun = Path.Combine(scope, "public-feature-run");
            Require(Invoke("session-prepare", "--run-dir", publicFeatureRun)["ok"]?.GetValue<bool>() == true, "public client feature session attach failed");
            var authorizedClient = AutomationSessionClient.Open(publicFeatureRun, bridge, TimeSpan.FromSeconds(10), allowWrite: true);
            int beforePublicFeature = Volatile.Read(ref featureWrites);
            foreach(string protectedField in new[]{"allowWrite","expectedBridgeInstanceId","expectedSavegameUuid"}) {
                bool rejected=false;
                try { authorizedClient.SendAsync("feature_action",new Dictionary<string,string>{["serviceId"]="fixture.optional",["expectedServiceInstanceId"]="instance-7",["action"]="client-convert",["islandIds"]="10",["confirmAction"]="true",[protectedField]="caller-override"},TimeSpan.FromSeconds(2)).GetAwaiter().GetResult(); }
                catch(ArgumentException){rejected=true;}
                Require(rejected&&Volatile.Read(ref featureWrites)==beforePublicFeature,"public client rejects caller overrides of session authority before dispatch: "+protectedField);
            }
            JsonObject publicFeature = authorizedClient.SendAsync("feature_action", new Dictionary<string,string> {
                ["serviceId"] = "fixture.optional", ["expectedServiceInstanceId"] = "instance-7", ["action"] = "client-convert", ["islandIds"] = "10", ["confirmAction"] = "true"
            }, TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            string publicFeatureId = publicFeature["id"]!.GetValue<string>();
            JsonObject observedPublicFeature = authorizedClient.ObserveOperationAsync(publicFeatureId, TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            Require(publicFeature["ok"]?.GetValue<bool>() == true && publicFeature["data"]?["state"]?.GetValue<string>() == "pending" &&
                observedPublicFeature["data"]?["commandId"]?.GetValue<string>() == publicFeatureId && observedPublicFeature["data"]?["state"]?.GetValue<string>() == "succeeded" &&
                Volatile.Read(ref featureWrites) == beforePublicFeature + 1,
                "public client must observe pending async work by original command ID without replaying its producer");
            Require(Invoke("session-close", "--run-dir", publicFeatureRun, "--allow-write")["ok"]?.GetValue<bool>() == true, "public client operation session did not close after terminal observation");
            string featureRun = Path.Combine(scope, "feature-run");
            Require(Invoke("session-prepare", "--run-dir", featureRun)["ok"]?.GetValue<bool>() == true, "feature service session attach failed");
            string featureScript = Path.Combine(scope, "feature-action.json");
            File.WriteAllText(featureScript, "{\"steps\":[{\"name\":\"convert\",\"op\":\"feature_action\",\"parameters\":{\"serviceId\":\"fixture.optional\",\"expectedServiceInstanceId\":\"instance-7\",\"action\":\"convert\",\"islandIds\":\"10\",\"confirmAction\":true}}]}");
            int writesBeforeFeature = Volatile.Read(ref featureWrites), statusBeforeFeature = Volatile.Read(ref featureStatusPolls);
            JsonObject featureResult = Invoke("session-run", "--run-dir", featureRun, "--file", featureScript, "--allow-write");
            Require(featureResult["ok"]?.GetValue<bool>() == true && Volatile.Read(ref featureWrites) == writesBeforeFeature + 1 &&
                Volatile.Read(ref featureStatusPolls) > statusBeforeFeature, "feature action must dispatch once and observe its original operation through pending then terminal status: " + featureResult.ToJsonString());
            JsonObject featureManifest = JsonNode.Parse(File.ReadAllText(Path.Combine(featureRun, "session.json")))!.AsObject();
            JsonObject featureOwner = featureManifest["commands"]!.AsArray().OfType<JsonObject>().Single(row => row["op"]?.GetValue<string>() == "feature_action");
            Require(featureOwner["completionState"]?.GetValue<string>() == "succeeded" && featureOwner["response"]?["data"]?["operationId"]?.GetValue<string>() == featureOwner["id"]?.GetValue<string>() &&
                featureManifest["commands"]!.AsArray().OfType<JsonObject>().Where(row => row["op"]?.GetValue<string>() == "feature_operation_status")
                    .Any(row => row["response"]?["data"]?["state"]?.GetValue<string>() == "pending"),
                "feature operation owner journal must retain stable identity and a returned pending observation");
            Require(Invoke("session-close", "--run-dir", featureRun, "--allow-write")["ok"]?.GetValue<bool>() == true,
                "completed feature action session did not close normally");
            string unknownFeatureRun = Path.Combine(scope, "unknown-feature-run");
            Require(Invoke("session-prepare", "--run-dir", unknownFeatureRun)["ok"]?.GetValue<bool>() == true, "unknown feature session attach failed");
            File.WriteAllText(featureScript, "{\"steps\":[{\"name\":\"convert\",\"op\":\"feature_action\",\"parameters\":{\"serviceId\":\"fixture.optional\",\"expectedServiceInstanceId\":\"instance-7\",\"action\":\"unknown-recovery\",\"islandIds\":\"10\",\"confirmAction\":true}}]}");
            Interlocked.Exchange(ref delayFeatureActionRemaining, 1);
            int writesBeforeUnknown = Volatile.Read(ref featureWrites);
            JsonObject unknownAction = InvokeTimed(1, "session-run", "--run-dir", unknownFeatureRun, "--file", featureScript, "--allow-write");
            Require(unknownAction["ok"]?.GetValue<bool>() == false, "delayed feature write did not retain its unknown transport outcome");
            JsonObject unknownManifest = JsonNode.Parse(File.ReadAllText(Path.Combine(unknownFeatureRun, "session.json")))!.AsObject();
            JsonObject unknownOwner = unknownManifest["commands"]!.AsArray().OfType<JsonObject>().Single(row => row["op"]?.GetValue<string>() == "feature_action");
            string unknownId = unknownOwner["id"]!.GetValue<string>();
            string unknownResponsePath = Path.Combine(bridge, "outbox", unknownId + ".json");
            if (!File.Exists(unknownResponsePath)) {
                using var watcher = new FileSystemWatcher(Path.GetDirectoryName(unknownResponsePath)!, Path.GetFileName(unknownResponsePath)) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite };
                var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                watcher.Created += (_, _) => arrived.TrySetResult(); watcher.Changed += (_, _) => arrived.TrySetResult(); watcher.Renamed += (_, _) => arrived.TrySetResult(); watcher.EnableRaisingEvents = true;
                Require(File.Exists(unknownResponsePath) || arrived.Task.Wait(TimeSpan.FromSeconds(5)), "delayed original feature response did not arrive for unknown recovery");
            }
            JsonObject recoveredFeature = Invoke("session-close", "--run-dir", unknownFeatureRun, "--allow-write");
            JsonObject recoveredFeatureManifest = JsonNode.Parse(File.ReadAllText(Path.Combine(unknownFeatureRun, "session.json")))!.AsObject();
            JsonObject recoveredFeatureOwner = recoveredFeatureManifest["commands"]!.AsArray().OfType<JsonObject>().Single(row => row["op"]?.GetValue<string>() == "feature_action");
            Require(recoveredFeature["ok"]?.GetValue<bool>() == true && recoveredFeature["data"]?["state"]?.GetValue<string>() == "closed" &&
                recoveredFeatureOwner["completionState"]?.GetValue<string>() == "succeeded" && Volatile.Read(ref featureWrites) == writesBeforeUnknown + 1 &&
                recoveredFeatureManifest["commands"]!.AsArray().OfType<JsonObject>().Count(row => row["op"]?.GetValue<string>() == "feature_action") == 1,
                "unknown feature write must recover by observing the original operation without repeating the action: " + recoveredFeature.ToJsonString());
            JsonObject[] statusQueries = runManifest["commands"]!.AsArray().OfType<JsonObject>().Where(row => row["op"]?.GetValue<string>() is "fixture_batch_status" or "island_operation_status").ToArray();
            JsonObject pendingObservation = statusQueries.First(row => row["op"]?.GetValue<string>() == "fixture_batch_status" && row["response"]?["data"]?["state"]?.GetValue<string>() == "pending");
            Require(pendingObservation["state"]?.GetValue<string>() == "responded" && pendingObservation["completionState"] == null,
                "returned pending status observation was incorrectly journaled as unresolved operation ownership");
            Require(statusQueries.Any(row => row["op"]?.GetValue<string>() == "fixture_batch_status" && row["response"]?["data"]?["state"]?.GetValue<string>() == "pending") &&
                statusQueries.Any(row => row["op"]?.GetValue<string>() == "island_operation_status" && row["response"]?["data"]?["state"]?.GetValue<string>() == "pending"),
                "create and delete status transports did not each return a real pending observation");
            File.WriteAllText(script, "{\"steps\":[{\"name\":\"bad\",\"op\":\"ping\",\"assert\":[{\"path\":\"data.fixture\"}]}]}");
            int before = Volatile.Read(ref handled);
            JsonObject invalid = Invoke("session-run", "--run-dir", run, "--file", script);
            Require(invalid["ok"]?.GetValue<bool>() == false && Volatile.Read(ref handled) == before, "malformed assertion was not rejected before transport");
            foreach (string malformed in new[] {
                "{\"steps\":[null]}",
                "{\"steps\":[{\"name\":\"x\",\"op\":\"ping\",\"parameters\":[]}]}",
                "{\"steps\":[{\"name\":\"x\",\"op\":\"ping\"}],\"cleanup\":[null]}"
            }) {
                File.WriteAllText(script, malformed);
                int beforeMalformed = Volatile.Read(ref handled);
                JsonObject rejected = Invoke("session-run", "--run-dir", run, "--file", script);
                Require(rejected["ok"]?.GetValue<bool>() == false && Volatile.Read(ref handled) == beforeMalformed, "malformed script member was not rejected before transport: " + malformed);
            }
            File.WriteAllText(script, "{\"steps\":[{\"name\":\"assertion\",\"op\":\"ping\",\"assert\":[{\"path\":\"data.fixture\",\"equals\":false}]}]}");
            JsonObject assertionFailure = Invoke("session-run", "--run-dir", run, "--file", script);
            Require(assertionFailure["ok"]?.GetValue<bool>() == false && assertionFailure["message"]?.GetValue<string>()?.Contains("assertion failed", StringComparison.OrdinalIgnoreCase) == true,
                "script assertion failure did not remain the primary result: " + assertionFailure.ToJsonString());
            pendingObservation["completionState"] = "pending"; // legacy manifest written by the old query/operation conflation.
            File.WriteAllText(Path.Combine(run, "session.json"), runManifest.ToJsonString());
            JsonObject normalClose = Invoke("session-close", "--run-dir", run, "--allow-write");
            Require(normalClose["ok"]?.GetValue<bool>() == true && normalClose["data"]?["state"]?.GetValue<string>() == "closed",
                "legacy pending completionState on a returned read-only query blocked normal close: " + normalClose.ToJsonString());
            JsonObject closedAudit = Invoke("session-audit", "--run-dir", run);
            Require(closedAudit["ok"]?.GetValue<bool>() == true && closedAudit["data"]?["unknownCommandCount"]?.GetValue<int>() == 0,
                "legacy query observation remained counted as an unresolved command: " + closedAudit.ToJsonString());
            string partialScript = Path.Combine(scope, "partial.json");
            File.WriteAllText(partialScript, "{\"steps\":[{\"name\":\"watch\",\"op\":\"placement_observation_start\",\"parameters\":{}},{\"name\":\"portFlow\",\"op\":\"port_flow_observation\",\"parameters\":{\"action\":\"start\",\"islandIds\":\"10\"}},{\"name\":\"portFlowStatus\",\"op\":\"port_flow_observation\",\"parameters\":{\"action\":\"status\",\"token\":\"${steps.portFlow.data.token}\"}},{\"name\":\"create\",\"op\":\"create_fixture_batch\",\"parameters\":{\"fixturesJson\":{\"fixtures\":[]},\"confirmCreate\":true}}]}");
            string partialRun = Path.Combine(scope, "partial-run");
            Require(Invoke("session-prepare", "--run-dir", partialRun)["ok"]?.GetValue<bool>() == true, "partial creation session attach failed");
            Interlocked.Exchange(ref inventoryFailuresRemaining, 1);
            Interlocked.Exchange(ref failedCreateRemaining, 1);
            JsonObject failedRun = Invoke("session-run", "--run-dir", partialRun, "--file", partialScript, "--allow-write");
            Require(failedRun["ok"]?.GetValue<bool>() == false && failedRun["message"]?.GetValue<string>()?.Contains("rejected", StringComparison.OrdinalIgnoreCase) == true,
                "partial creation did not preserve the primary rejection: " + failedRun.ToJsonString());
            string[] operationResults = operationStates.ToArray();
            Require(Array.IndexOf(operationResults, "fixture_batch_status:pending") >= 0 && Array.IndexOf(operationResults, "fixture_batch_status:failed") >= 0,
                "terminal creation failure was not preceded by a returned pending observation: " + string.Join(',', operationResults));
            JsonObject manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(partialRun, "session.json")))!.AsObject();
            Require(manifest["resources"]!.AsArray().Any(row => row?["islandId"]?.GetValue<uint>() == 77), "partial ID returned only by asynchronous fixture status was not journaled for recovery");
            string[] operationOrder = operations.ToArray();
            int stopIndex = Array.FindLastIndex(operationOrder, value => value.StartsWith("placement_observation_stop:", StringComparison.Ordinal));
            int observerStartIndex = Array.FindLastIndex(operationOrder, value => value.StartsWith("port_flow_observation:start", StringComparison.Ordinal));
            int observerStopIndex = Array.FindLastIndex(operationOrder, value => value.StartsWith("port_flow_observation:stop", StringComparison.Ordinal));
            int firstInventory = stopIndex >= 0 ? Array.FindIndex(operationOrder, stopIndex + 1, value => value.StartsWith("island_resource_status:", StringComparison.Ordinal)) : -1;
            Require(stopIndex >= 0 && firstInventory > stopIndex, "fixture cleanup began before the transient hook was stopped");
            string[] tokenLifecycle = observerTokens.ToArray();
            string startedToken = tokenLifecycle.LastOrDefault(value => value.StartsWith("start:", StringComparison.Ordinal))?.Substring("start:".Length) ?? "";
            string stoppedToken = tokenLifecycle.LastOrDefault(value => value.StartsWith("stop:", StringComparison.Ordinal))?.Substring("stop:".Length) ?? "";
            Require(observerStartIndex >= 0 && observerStopIndex > observerStartIndex && firstInventory > observerStopIndex && startedToken.Length > 0 && startedToken == stoppedToken,
                "session restoration stopped the exact generated port-flow token before fixture resources were queried: " + string.Join(',', tokenLifecycle));
            Require(observerStatusHadWriteAuthority == 0 && tokenLifecycle.Contains("status:" + startedToken),
                "observer status is read-only and observes the exact token created by its start step");
            // Simulate a crash after durable acceptance but before completion/resource journaling.
            manifest["commands"]!.AsArray().OfType<JsonObject>().Single(row => row["op"]?.GetValue<string>() == "create_fixture_batch")["completionState"] = "pending";
            manifest["resources"] = new JsonArray();
            File.WriteAllText(Path.Combine(partialRun, "session.json"), manifest.ToJsonString());
            JsonObject recovered = Invoke("session-close", "--run-dir", partialRun, "--allow-write");
            Require(recovered["ok"]?.GetValue<bool>() == true && recovered["data"]?["state"]?.GetValue<string>() == "closed", "partial resource cleanup did not recover on close: " + recovered.ToJsonString());
            JsonObject afterRecovery = JsonNode.Parse(File.ReadAllText(Path.Combine(partialRun, "session.json")))!.AsObject();
            Require(afterRecovery["resources"]!.AsArray().Any(row => row?["islandId"]?.GetValue<uint>() == 77 && row["released"]?.GetValue<bool>() == true), "failed asynchronous operation was not reconciled and its late resource cleaned after crash");
            JsonObject repeated = Invoke("session-close", "--run-dir", partialRun, "--allow-write");
            Require(repeated["ok"]?.GetValue<bool>() == true, "repeated close was not idempotent: " + repeated.ToJsonString());
            string timeoutRun = Path.Combine(scope, "timeout-run");
            Require(Invoke("session-prepare", "--run-dir", timeoutRun)["ok"]?.GetValue<bool>() == true, "timeout session attach failed");
            File.WriteAllText(script, "{\"steps\":[{\"name\":\"late\",\"op\":\"ping\",\"parameters\":{\"timeoutProbe\":true}}]}");
            JsonObject timedOut = InvokeTimed(1, "session-run", "--run-dir", timeoutRun, "--file", script);
            Require(timedOut["ok"]?.GetValue<bool>() == false, "one-second workflow deadline did not surface pending/unknown transport");
            JsonObject timeoutManifest = JsonNode.Parse(File.ReadAllText(Path.Combine(timeoutRun, "session.json")))!.AsObject();
            string lateId = timeoutManifest["commands"]!.AsArray().OfType<JsonObject>().Last(row => row["op"]?.GetValue<string>() == "ping")["id"]!.GetValue<string>();
            string lateResponse = Path.Combine(bridge, "outbox", lateId + ".json");
            using (var watcher = new FileSystemWatcher(Path.GetDirectoryName(lateResponse)!, Path.GetFileName(lateResponse)) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite }) {
                var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                watcher.Created += (_, _) => arrived.TrySetResult(); watcher.Changed += (_, _) => arrived.TrySetResult(); watcher.Renamed += (_, _) => arrived.TrySetResult(); watcher.EnableRaisingEvents = true;
                Require(File.Exists(lateResponse) || arrived.Task.Wait(TimeSpan.FromSeconds(4)), "late command response was not published by fake bridge");
            }
            JsonObject reconciled = Invoke("session-close", "--run-dir", timeoutRun, "--allow-write");
            Require(reconciled["ok"]?.GetValue<bool>() == true && reconciled["data"]?["commands"]?.AsArray().All(row => row?["state"]?.GetValue<string>() != "unknown") == true,
                "late response was not reconciled before close: " + reconciled.ToJsonString());
            string handoffRun = Path.Combine(scope, "handoff-run");
            JsonObject handoffPrepared = Invoke("session-prepare", "--run-dir", handoffRun);
            Require(handoffPrepared["ok"]?.GetValue<bool>() == true, "second attach prepare failed");
            JsonObject closed = Invoke("session-close", "--run-dir", handoffRun, "--allow-write", "--handoff");
            Require(closed["ok"]?.GetValue<bool>() == true && closed["data"]?["state"]?.GetValue<string>() == "handed-off", "attached handoff failed: " + closed.ToJsonString());
            Require(handled >= 6, "session fixture did not exercise transport calls");
            Console.WriteLine($"PASS session/script CLI transport fixtures: {assertions} assertions, {handled} commands; owned-exit-wait={exitWaitAssertions} assertions");
            passed = true;
            return 0;

            JsonObject Invoke(params string[] arguments)
                => InvokeTimed(15, arguments);

            JsonObject InvokeTimed(int seconds, params string[] arguments)
            {
                var start = new ProcessStartInfo("dotnet") { WorkingDirectory = repo, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
                foreach (string argument in new[] { cli, "--root", bridge, "--timeout", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture) }.Concat(arguments)) start.ArgumentList.Add(argument);
                using Process child = Process.Start(start) ?? throw new InvalidOperationException("CLI fixture process did not start");
                string stdout = child.StandardOutput.ReadToEnd(), stderr = child.StandardError.ReadToEnd();
                if (!child.WaitForExit(20000)) { child.Kill(true); throw new TimeoutException("CLI fixture process exceeded deadline"); }
                string output = stdout.Trim();
                JsonObject response = JsonNode.Parse(output) as JsonObject ?? throw new InvalidDataException("CLI fixture returned no JSON; stdout=" + stdout + " stderr=" + stderr);
                return response;
            }

        }
        finally {
            stop.Cancel(); try { server.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
            if (!identityProcess.HasExited) { identityProcess.Kill(true); identityProcess.WaitForExit(5000); }
        }
        }
        finally
        {
            if (passed && Directory.Exists(scope)) Directory.Delete(scope, recursive: true);
        }
    }
}
