using System.Globalization;
using System.Text.Json.Nodes;
using Shapez2Automation;

internal static class SessionClientLiveProbe
{
    private const int FixtureX = 22040, FixtureY = 22000;

    internal static int Run(string[] args)
    {
        string runDirectory = Value(args, "--session-run-dir");
        string bridgeRoot = Value(args, "--bridge-root");
        int gamePid = int.Parse(Value(args, "--game-pid"), CultureInfo.InvariantCulture);
        string artifacts = Path.GetFullPath(Value(args, "--artifacts-dir"));
        bool allowWrite = args.Contains("--allow-write", StringComparer.Ordinal);
        string proofPath = Path.Combine(Path.GetFullPath(runDirectory), "session-client-live-proof.json");
        var proof = new JsonObject { ["passed"] = false, ["probe"] = "generic-public-session-client", ["gamePid"] = gamePid,
            ["writeAuthorityExplicit"] = allowWrite, ["checkedIslandIds"] = new JsonArray(), ["leases"] = new JsonArray() };
        try {
            if (!allowWrite) throw new InvalidOperationException("session SDK probe requires inherited explicit --allow-write authority");
            JsonObject session = ReadJson(Path.Combine(runDirectory, "session.json"));
            if (session["probeGamePid"]?.GetValue<int>() != gamePid) throw new InvalidOperationException("probe PID does not match prepared session");
            DateTime deadline = DateTime.Parse(session["probeObservationDeadlineUtc"]?.GetValue<string>() ?? throw new InvalidDataException("session probe deadline is missing"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            TimeSpan budget = deadline - DateTime.UtcNow;
            if (budget <= TimeSpan.Zero) throw new TimeoutException("session probe's original total observation budget has expired");
            using var budgetCts = new CancellationTokenSource(budget);
            AutomationSessionClient client = AutomationSessionClient.Open(runDirectory, bridgeRoot, budget, allowWrite);
            Shapez2AutomationSdk sdk = client.AsSdk(budget);
            JsonObject Capabilities() => sdk.Meta.CapabilitiesAsync(budget, budgetCts.Token).GetAwaiter().GetResult().Raw;
            JsonObject Send(string operation, Dictionary<string, string> parameters) => client.SendAsync(operation, parameters, budget, budgetCts.Token).GetAwaiter().GetResult();
            JsonObject RequireOk(JsonObject response, string step) => response["ok"]?.GetValue<bool>() == true ? response : throw new InvalidOperationException(step + " failed: " + response.ToJsonString());
            JsonObject Data(JsonObject response, string step) => (JsonObject)(RequireOk(response, step)["data"] ?? throw new InvalidDataException(step + " returned no data"));

            JsonObject status = Data(sdk.Meta.StatusAsync(budget, budgetCts.Token).GetAwaiter().GetResult().Raw, "session-bound status");
            if (status["bridgeProcessId"]?.GetValue<int>() != gamePid || status["targetTestSaveLoaded"]?.GetValue<bool>() != true || status["writeCommandsAllowed"]?.GetValue<bool>() != true ||
                string.IsNullOrWhiteSpace(status["bridgeInstanceId"]?.GetValue<string>()) || string.IsNullOrWhiteSpace(status["savegameInternalUuid"]?.GetValue<string>()))
                throw new InvalidOperationException("live bridge PID, bridge instance, exact test save or both write gates did not match");
            proof["bridgeInstanceId"] = status["bridgeInstanceId"]!.DeepClone(); proof["savegameInternalUuid"] = status["savegameInternalUuid"]!.DeepClone();
            JsonObject capabilities = Data(Capabilities(), "capabilities");
            int capabilityCount = capabilities["commands"]?.AsArray().Count ?? 0;
            if (capabilityCount != 74) throw new InvalidOperationException("expected 74 live production capabilities after legacy command pruning, got " + capabilityCount);
            proof["liveCapabilityCount"] = capabilityCount;
            foreach (string excluded in new[] { "confirm_blueprint_placement", "press_shortcut", "press_key", "type_text", "click_screen", "delete_island_action", "generator_quota", "generator_quota_probe" })
                if (capabilities["commands"]?.AsArray().OfType<JsonObject>().Any(row => row["op"]?.GetValue<string>() == excluded) == true)
                    throw new InvalidOperationException("removed or test-only command leaked into live production capabilities: " + excluded);
            string[] requiredOps = { "create_fixture_batch", "fixture_batch_status", "blueprint_export", "island_batch_snapshot", "port_flow_observation", "port_flow_snapshot" };
            foreach (string operation in requiredOps)
                if (capabilities["commands"]?.AsArray().OfType<JsonObject>().Any(row => row["op"]?.GetValue<string>() == operation) != true)
                    throw new InvalidOperationException("required generic bridge command is not declared: " + operation);

            // Exercise typed domain SDK facades live in-game (read-only checks before fixture creation).
            _ = sdk.Meta.PingAsync(budget, budgetCts.Token).GetAwaiter().GetResult().EnsureSuccess();
            _ = sdk.Meta.DoctorAsync(budget, budgetCts.Token).GetAwaiter().GetResult().EnsureSuccess();
            _ = sdk.Meta.RuntimeConditionsSnapshotAsync(null, budget, budgetCts.Token).GetAwaiter().GetResult().EnsureSuccess();
            _ = sdk.Islands.ListAsync(limit: 10, offset: 0, budget, budgetCts.Token).GetAwaiter().GetResult().EnsureSuccess();
            _ = sdk.Viewport.SnapshotAsync(budget, budgetCts.Token).GetAwaiter().GetResult().EnsureSuccess();
            _ = sdk.Graphics.SnapshotAsync(capture: false, budget, budgetCts.Token).GetAwaiter().GetResult().EnsureSuccess();
            _ = sdk.Features.DiscoverAsync(budget, budgetCts.Token).GetAwaiter().GetResult().EnsureSuccess();
            proof["typedSdkReadDomainsVerified"] = new JsonArray("Meta", "Islands", "Viewport", "Graphics", "Features");

            var fixture = new JsonObject {
                ["fixtures"] = new JsonArray(new JsonObject { ["platformDefinition"] = "Foundation_1x1", ["x"] = FixtureX, ["y"] = FixtureY, ["z"] = 0, ["rotation"] = 0,
                    ["buildings"] = new JsonArray(
                        new JsonObject { ["definition"] = "SandboxItemProducerDefaultInternalVariant", ["x"] = 4, ["y"] = 4, ["z"] = 0, ["rotation"] = 0, ["resourceItemCode"] = "CrRgSbWy" },
                        new JsonObject { ["definition"] = "BeltDefaultForwardInternalVariant", ["x"] = 5, ["y"] = 4, ["z"] = 0, ["rotation"] = 0 },
                        new JsonObject { ["definition"] = "TrashDefaultInternalVariant", ["x"] = 6, ["y"] = 4, ["z"] = 0, ["rotation"] = 0 }) })
            };
            JsonObject create = RequireOk(Send("create_fixture_batch", new() { ["fixturesJson"] = fixture.ToJsonString(), ["confirmCreate"] = "true" }), "fixture create");
            string originalId = create["id"]?.GetValue<string>() ?? throw new InvalidDataException("create command returned no original request ID");
            JsonObject createdData = (JsonObject)(create["data"] ?? throw new InvalidDataException("create response returned no data"));
            if (createdData["state"]?.GetValue<string>() is "pending" or "accepted") {
                JsonObject observed = RequireOk(client.ObserveOperationAsync(originalId, budget, budgetCts.Token).GetAwaiter().GetResult(), "observe original create command");
                createdData = (JsonObject)(observed["data"]?["completionResponse"]?["data"] ?? observed["data"]?["originalResponse"]?["data"] ?? throw new InvalidDataException("original create command has no terminal response"));
            }
            uint originalIsland = SingleCreatedId(createdData);
            proof["createCommandId"] = originalId; proof["checkedIslandIds"]!.AsArray().Add(originalIsland);

            JsonObject initialSnapshot = Data(sdk.Islands.BatchSnapshotAsync([originalIsland], "island-local", budget, budgetCts.Token).GetAwaiter().GetResult().Raw, "source snapshot");
            IslandBatchSnapshot sourceSnapshot = IslandBatchSnapshotContract.ParseSingle(initialSnapshot, originalIsland, expectedBuildingCount: 3);
            JsonObject lookup = Data(sdk.Islands.LookupByOriginsAsync([new ChunkCoordinate(FixtureX, FixtureY, 0)], budget, budgetCts.Token).GetAwaiter().GetResult().Raw, "origin lookup");
            if ((lookup["origins"]?[0]?["matchCount"]?.GetValue<int>() ?? 0) != 1 ||
                lookup["origins"]?[0]?["matches"]?[0]?["id"]?.GetValue<uint>() != originalIsland)
                throw new InvalidOperationException("typed origin lookup did not find unique created fixture island: " + lookup.ToJsonString());
            JsonObject exported = Data(sdk.Blueprints.ExportAsync([originalIsland], budget, budgetCts.Token).GetAwaiter().GetResult().Raw, "native blueprint export");
            string blueprint = exported["code"]?.GetValue<string>() ?? throw new InvalidDataException("native blueprint export returned no code");
            _ = sdk.Blueprints.InspectAsync(code: blueprint, timeout: budget, ct: budgetCts.Token).GetAwaiter().GetResult().EnsureSuccess();
            JsonObject placed = RequireOk(client.PlaceBlueprintAsync(new BlueprintPlacementRequest(null, blueprint, FixtureX + 4, FixtureY, 0), budget, budgetCts.Token).GetAwaiter().GetResult(), "typed native blueprint placement");
            uint cloneIsland = SingleCreatedId((JsonObject)(placed["data"] ?? throw new InvalidDataException("typed placement returned no creation data")));
            proof["checkedIslandIds"]!.AsArray().Add(cloneIsland); proof["placeCommandResponseId"] = placed["id"]?.DeepClone();
            JsonObject cloneSnapshot = Data(sdk.Islands.BatchSnapshotAsync([cloneIsland], "island-local", budget, budgetCts.Token).GetAwaiter().GetResult().Raw, "clone snapshot");
            IslandBatchSnapshot clone = IslandBatchSnapshotContract.ParseSingle(cloneSnapshot, cloneIsland, expectedBuildingCount: 3);
            IslandBatchSnapshotContract.RequireEquivalent(sourceSnapshot, clone);
            proof["sourceLocalLayoutSha256"] = sourceSnapshot.LocalLayoutSha256;
            proof["cloneLocalLayoutSha256"] = clone.LocalLayoutSha256;
            proof["sourceAndCloneNormalizedLayoutsEqual"] = true;

            string firstToken = Guid.NewGuid().ToString("D");
            JsonObject started = Data(sdk.Diagnostics.PortFlowObservationAsync("start", firstToken, [originalIsland], 120000, budget, budgetCts.Token).GetAwaiter().GetResult().Raw, "first observer start");
            RecordLease(started, firstToken, requireActive: true);
            JsonObject flow = Data(sdk.Diagnostics.PortFlowSnapshotAsync(originalIsland, false, budget, budgetCts.Token).GetAwaiter().GetResult().Raw, "port-flow snapshot");
            proof["portFlowSnapshot"] = CaptureObservedCountFacts(flow);
            JsonObject stopped = Data(sdk.Diagnostics.PortFlowObservationAsync("stop", firstToken, timeout: budget, ct: budgetCts.Token).GetAwaiter().GetResult().Raw, "first observer stop");
            RecordLease(stopped, firstToken, requireActive: false);
            string retainedToken = Guid.NewGuid().ToString("D");
            JsonObject retained = Data(sdk.Diagnostics.PortFlowObservationAsync("start", retainedToken, [originalIsland], 120000, budget, budgetCts.Token).GetAwaiter().GetResult().Raw, "retained observer start");
            RecordLease(retained, retainedToken, requireActive: true);
            proof["typedSdkWriteDomainsVerified"] = new JsonArray("Blueprints", "Diagnostics");
            proof["retainedLeaseForSessionClose"] = retainedToken;
            proof["ownedResourceCountForSessionClose"] = 2;
            proof["passed"] = true;
        }
        catch (Exception error) { proof["error"] = error.ToString(); }
        Directory.CreateDirectory(artifacts);
        File.WriteAllText(proofPath, proof.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("session-client-live-proof=" + proofPath);
        Console.WriteLine(proof.ToJsonString());
        return proof["passed"]?.GetValue<bool>() == true ? 0 : 1;

        void RecordLease(JsonObject response, string token, bool requireActive)
        {
            string state = response["state"]?.GetValue<string>();
            int? attached = response["attachedHookCount"]?.GetValue<int>();
            if (requireActive ? state != "active" || attached is null or <= 0 : state != "stopped" || attached != 0)
                throw new InvalidDataException("observer lifecycle did not report the exact requested state/hooks: " + response.ToJsonString());
            proof["leases"]!.AsArray().Add(new JsonObject { ["token"] = token, ["state"] = state, ["attachedHookCount"] = attached });
        }
    }

    private static JsonObject CaptureObservedCountFacts(JsonObject snapshot)
    {
        var lanes = new JsonArray();
        foreach (JsonObject port in snapshot["ports"]?.AsArray().OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>())
            foreach (JsonObject lane in port["lanes"]?.AsArray().OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>())
                lanes.Add(new JsonObject { ["probeAttached"] = lane["probeAttached"]?.DeepClone(), ["acceptedTotal"] = lane["acceptedTotal"]?.DeepClone(),
                    ["countStatus"] = lane["countStatus"]?.DeepClone(), ["acceptedPerSimulationSecondStatus"] = lane["acceptedPerSimulationSecondStatus"]?.DeepClone() });
        return new JsonObject { ["capturedSimulationTicks"] = snapshot["capturedSimulationTicks"]?.DeepClone(), ["observedLaneCount"] = lanes.Count,
            ["unavailableReason"] = lanes.Count == 0 ? "snapshot reported no item lanes for this island" : null,
            ["lanes"] = lanes, ["rawSnapshot"] = snapshot.DeepClone(), ["positiveCountRequired"] = false };
    }

    private static uint SingleCreatedId(JsonObject responseData)
    {
        JsonArray ids = responseData["createdIslandIds"] as JsonArray ?? throw new InvalidDataException("native creation response did not report createdIslandIds");
        if (ids.Count != 1 || !uint.TryParse(ids[0]?.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out uint id) || id == 0)
            throw new InvalidDataException("native creation response did not contain exactly one valid island ID: " + ids.ToJsonString());
        return id;
    }

    private static string Value(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : throw new ArgumentException("missing " + name);
    }

    private static JsonObject ReadJson(string path) => JsonNode.Parse(File.ReadAllText(path))?.AsObject() ?? throw new InvalidDataException("invalid JSON: " + path);
}
