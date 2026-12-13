using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Shapez2Automation;

namespace Shapez2Automation.Sdk.Tests;

internal static class ClientSdkFixtures
{
    internal static int Verify(string? repoRoot = null)
    {
        int assertions = 0;
        void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("ClientSdkFixtures: " + message);
            assertions++;
        }

        // 1. Path discovery helpers (explicit -> env -> default)
        string? savedRootEnv = Environment.GetEnvironmentVariable(Shapez2AutomationPaths.BridgeRootEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(Shapez2AutomationPaths.BridgeRootEnvironmentVariable, null);
            string defaultResolved = Shapez2AutomationPaths.ResolveDefaultBridgeRoot();
            string expectedSuffix = OperatingSystem.IsWindows()
                ? Path.Combine("AppData", "LocalLow", "tobspr Games", "shapez 2", Shapez2AutomationPaths.BridgeDirectoryName)
                : OperatingSystem.IsMacOS()
                    ? Path.Combine("Library", "Application Support", "tobspr Games", "shapez 2", Shapez2AutomationPaths.BridgeDirectoryName)
                    : Path.Combine(".config", "unity3d", "tobspr Games", "shapez 2", Shapez2AutomationPaths.BridgeDirectoryName);
            StringComparison pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            Require(defaultResolved.EndsWith(expectedSuffix, pathComparison),
                "ResolveDefaultBridgeRoot resolves OS-default Shapez 2 bridge path when no override is set");

            string envOverride = Path.Combine(Path.GetTempPath(), "spz2-env-override");
            Environment.SetEnvironmentVariable(Shapez2AutomationPaths.BridgeRootEnvironmentVariable, envOverride);
            Require(string.Equals(Shapez2AutomationPaths.ResolveDefaultBridgeRoot(), Path.GetFullPath(envOverride), StringComparison.OrdinalIgnoreCase),
                "ResolveDefaultBridgeRoot honors SHAPEZ2_AUTOMATION_ROOT");

            string explicitOverride = Path.Combine(Path.GetTempPath(), "spz2-explicit-override");
            Require(string.Equals(Shapez2AutomationPaths.ResolveDefaultBridgeRoot(explicitOverride), Path.GetFullPath(explicitOverride), StringComparison.OrdinalIgnoreCase),
                "ResolveDefaultBridgeRoot prefers explicit root over environment variable");

            var defaultClient = AutomationBridgeClient.CreateDefault(explicitOverride);
            Require(string.Equals(defaultClient.Root, Path.GetFullPath(explicitOverride), StringComparison.OrdinalIgnoreCase),
                "AutomationBridgeClient.CreateDefault uses resolved root");

            string? savedPersistentEnv = Environment.GetEnvironmentVariable(GameInstallationPaths.PersistentEnvironmentVariable);
            string? savedGamePathEnv = Environment.GetEnvironmentVariable(GameInstallationPaths.GamePathEnvironmentVariable);
            string? savedShifterEnv = Environment.GetEnvironmentVariable(GameInstallationPaths.ShifterEnvironmentVariable);
            string? savedWorkshopEnv = Environment.GetEnvironmentVariable(GameInstallationPaths.WorkshopContentEnvironmentVariable);
            try
            {
                string customPersistent = Path.Combine(Path.GetTempPath(), "spz2-persistent-override");
                Environment.SetEnvironmentVariable(GameInstallationPaths.PersistentEnvironmentVariable, customPersistent);
                Require(string.Equals(GameInstallationPaths.ResolveDefaultPersistentDataDirectory(), Path.GetFullPath(customPersistent), StringComparison.OrdinalIgnoreCase),
                    "GameInstallationPaths.ResolveDefaultPersistentDataDirectory honors SPZ2_PERSISTENT");
                Require(string.Equals(GameInstallationPaths.ResolveDefaultPersistentDataDirectory(explicitOverride), Path.GetFullPath(explicitOverride), StringComparison.OrdinalIgnoreCase),
                    "GameInstallationPaths.ResolveDefaultPersistentDataDirectory prefers explicit path");

                string customManaged = Path.Combine(Path.GetTempPath(), "spz2-managed-override");
                Environment.SetEnvironmentVariable(GameInstallationPaths.GamePathEnvironmentVariable, customManaged);
                Require(string.Equals(GameInstallationPaths.FindGameManagedDirectory(), Path.GetFullPath(customManaged), StringComparison.OrdinalIgnoreCase),
                    "GameInstallationPaths.FindGameManagedDirectory honors SPZ2_PATH");

                string customShifter = Path.Combine(Path.GetTempPath(), "spz2-shifter.dll");
                Environment.SetEnvironmentVariable(GameInstallationPaths.ShifterEnvironmentVariable, customShifter);
                Require(string.Equals(GameInstallationPaths.FindShapezShifterDll(), Path.GetFullPath(customShifter), StringComparison.OrdinalIgnoreCase),
                    "GameInstallationPaths.FindShapezShifterDll honors SPZ2_SHIFTER");

                string customWorkshop = Path.Combine(Path.GetTempPath(), "spz2-workshop-override");
                Environment.SetEnvironmentVariable(GameInstallationPaths.WorkshopContentEnvironmentVariable, customWorkshop);
                Require(GameInstallationPaths.FindWorkshopContentDirectories().SequenceEqual([Path.GetFullPath(customWorkshop)], StringComparer.OrdinalIgnoreCase),
                    "GameInstallationPaths.FindWorkshopContentDirectories honors SPZ2_WORKSHOP_CONTENT");
            }
            finally
            {
                Environment.SetEnvironmentVariable(GameInstallationPaths.PersistentEnvironmentVariable, savedPersistentEnv);
                Environment.SetEnvironmentVariable(GameInstallationPaths.GamePathEnvironmentVariable, savedGamePathEnv);
                Environment.SetEnvironmentVariable(GameInstallationPaths.ShifterEnvironmentVariable, savedShifterEnv);
                Environment.SetEnvironmentVariable(GameInstallationPaths.WorkshopContentEnvironmentVariable, savedWorkshopEnv);
            }

            if (!string.IsNullOrWhiteSpace(repoRoot))
            {
                string? savedSdkRootEnv = Environment.GetEnvironmentVariable(Shapez2AutomationPaths.SdkRepoRootEnvironmentVariable);
                try
                {
                    Environment.SetEnvironmentVariable(Shapez2AutomationPaths.SdkRepoRootEnvironmentVariable, null);
                    string? discoveredRoot = Shapez2AutomationPaths.TryResolveSdkRepoRoot();
                    Require(discoveredRoot != null && string.Equals(Path.GetFullPath(discoveredRoot), Path.GetFullPath(repoRoot), StringComparison.OrdinalIgnoreCase),
                        "TryResolveSdkRepoRoot discovers checkout root via ancestor traversal");

                    string sdkEnvDir = Path.Combine(Path.GetTempPath(), "spz2-sdk-root-env");
                    Environment.SetEnvironmentVariable(Shapez2AutomationPaths.SdkRepoRootEnvironmentVariable, sdkEnvDir);
                    Require(string.Equals(Shapez2AutomationPaths.ResolveSdkRepoRoot(), Path.GetFullPath(sdkEnvDir), StringComparison.OrdinalIgnoreCase),
                        "ResolveSdkRepoRoot honors SHAPEZ2_AUTOMATION_SDK_ROOT");
                    Require(string.Equals(Shapez2AutomationPaths.ResolveSdkRepoRoot(repoRoot), Path.GetFullPath(repoRoot), StringComparison.OrdinalIgnoreCase),
                        "ResolveSdkRepoRoot prefers explicit argument over environment variable");
                }
                finally
                {
                    Environment.SetEnvironmentVariable(Shapez2AutomationPaths.SdkRepoRootEnvironmentVariable, savedSdkRootEnv);
                }
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(Shapez2AutomationPaths.BridgeRootEnvironmentVariable, savedRootEnv);
        }

        string tempRoot = Path.Combine(Path.GetTempPath(), "shapez2-sdk-fixture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            // 1b. ResolveBuiltAssembly prefers Release/Debug by newest timestamp
            string mockProjectDir = Path.Combine(tempRoot, "mock-project");
            string mockDebugDll = Path.Combine(mockProjectDir, "bin", "Debug", "net9.0", "Mock.dll");
            string mockReleaseDll = Path.Combine(mockProjectDir, "bin", "Release", "net9.0", "Mock.dll");
            Require(string.Equals(Shapez2AutomationPaths.ResolveBuiltAssembly(mockProjectDir, "Mock.dll"), mockDebugDll, StringComparison.OrdinalIgnoreCase),
                "ResolveBuiltAssembly defaults to Debug path when neither exists");
            Directory.CreateDirectory(Path.GetDirectoryName(mockReleaseDll)!);
            File.WriteAllText(mockReleaseDll, "rel");
            Require(string.Equals(Shapez2AutomationPaths.ResolveBuiltAssembly(mockProjectDir, "Mock.dll"), mockReleaseDll, StringComparison.OrdinalIgnoreCase),
                "ResolveBuiltAssembly picks Release when only Release exists");
            Directory.CreateDirectory(Path.GetDirectoryName(mockDebugDll)!);
            File.WriteAllText(mockDebugDll, "dbg");
            File.SetLastWriteTimeUtc(mockReleaseDll, DateTime.UtcNow.AddMinutes(-5));
            File.SetLastWriteTimeUtc(mockDebugDll, DateTime.UtcNow);
            Require(string.Equals(Shapez2AutomationPaths.ResolveBuiltAssembly(mockProjectDir, "Mock.dll"), mockDebugDll, StringComparison.OrdinalIgnoreCase),
                "ResolveBuiltAssembly picks newer Debug build over older Release build");
            File.SetLastWriteTimeUtc(mockReleaseDll, DateTime.UtcNow.AddMinutes(5));
            Require(string.Equals(Shapez2AutomationPaths.ResolveBuiltAssembly(mockProjectDir, "Mock.dll"), mockReleaseDll, StringComparison.OrdinalIgnoreCase),
                "ResolveBuiltAssembly picks newer Release build over older Debug build");

            // 2. State snapshot reading, local health evaluation & session binding derivation
            string healthRoot = Path.Combine(tempRoot, "game-data", Shapez2AutomationPaths.BridgeDirectoryName);
            Directory.CreateDirectory(healthRoot);
            var bridgeClient = new AutomationBridgeClient(healthRoot);
            Require(bridgeClient.TryReadState() == null, "TryReadState returns null when state.json is absent");
            BridgeLocalHealthSnapshot offlineHealth = bridgeClient.EvaluateLocalHealth();
            Require(offlineHealth.Status == BridgeLocalHealthStatus.Offline && !offlineHealth.StateFilePresent,
                "EvaluateLocalHealth reports Offline when state.json is missing");

            DateTimeOffset fixedNow = DateTimeOffset.FromUnixTimeMilliseconds(2_000_000_000L);
            AtomicFilePublication.WriteTextAtomic(
                Path.Combine(healthRoot, "state.json"),
                new JsonObject
                {
                    ["protocolVersion"] = 1,
                    ["bridge"] = "Shapez2AutomationBridge",
                    ["buildProfile"] = "production",
                    ["phase"] = "target-session-ready",
                    ["bridgeInstanceId"] = "inst-42",
                    ["bridgeProcessId"] = Environment.ProcessId,
                    ["bridgeStartedUnixMs"] = fixedNow.ToUnixTimeMilliseconds() - 10_000L,
                    ["heartbeatUnixMs"] = fixedNow.ToUnixTimeMilliseconds() - 1000L,
                    ["root"] = healthRoot,
                    ["requiredTestSaveName"] = "fixed-test-save",
                    ["savegameName"] = "fixed-test-save",
                    ["savegameInternalUuid"] = "save-uuid-9",
                    ["sessionReady"] = true,
                    ["mainMenuReady"] = false,
                    ["islandCount"] = 12,
                    ["buildingCount"] = 34,
                    ["selectedIslandCount"] = 2,
                    ["targetTestSaveLoaded"] = true,
                    ["writeCommandsAllowed"] = true,
                }.ToJsonString());

            BridgeStateSnapshot? state = bridgeClient.TryReadState();
            Require(state != null && state.TargetTestSaveLoaded && state.WriteCommandsAllowed && state.BridgeInstanceId == "inst-42" &&
                state.RequiredTestSaveName == "fixed-test-save" && state.SessionReady && !state.MainMenuReady &&
                state.IslandCount == 12 && state.BuildingCount == 34 && state.SelectedIslandCount == 2,
                "TryReadState parses full state.json metadata");
            BridgeSessionBinding binding = state!.ToSessionBinding();
            Require(binding.ExpectedBridgeProcessId == Environment.ProcessId && binding.ExpectedBridgeInstanceId == "inst-42" && binding.ExpectedSavegameUuid == "save-uuid-9",
                "ToSessionBinding preserves exact process/instance/save identity");

            BridgeLocalHealthSnapshot readyHealth = bridgeClient.EvaluateLocalHealth(TimeSpan.FromSeconds(5), fixedNow);
            Require(readyHealth.Status == BridgeLocalHealthStatus.TargetSessionReady && readyHealth.Fresh && readyHealth.ProcessRunning == true && !readyHealth.RestartRequiredAfterBuild,
                "EvaluateLocalHealth detects fresh TargetSessionReady session");

            BridgeLocalHealthSnapshot staleHealth = bridgeClient.EvaluateLocalHealth(TimeSpan.FromSeconds(5), fixedNow.AddSeconds(15));
            Require(staleHealth.Status == BridgeLocalHealthStatus.Stale && !staleHealth.Fresh,
                "EvaluateLocalHealth flags expired heartbeat as Stale");

            string installedDll = Path.Combine(tempRoot, "game-data", "mods", Shapez2AutomationPaths.BridgeDirectoryName, "Shapez2AutomationBridge.dll");
            Directory.CreateDirectory(Path.GetDirectoryName(installedDll)!);
            File.WriteAllText(installedDll, "dll");
            File.SetLastWriteTimeUtc(installedDll, fixedNow.UtcDateTime.AddSeconds(5));
            BridgeLocalHealthSnapshot restartHealth = bridgeClient.EvaluateLocalHealth(TimeSpan.FromSeconds(5), fixedNow);
            Require(restartHealth.RestartRequiredAfterBuild,
                "EvaluateLocalHealth detects newer bridge DLL requiring game restart");

            AtomicFilePublication.WriteTextAtomic(
                Path.Combine(healthRoot, "state.json"),
                new JsonObject
                {
                    ["phase"] = "mod-loaded",
                    ["bridgeProcessId"] = Environment.ProcessId,
                    ["heartbeatUnixMs"] = fixedNow.ToUnixTimeMilliseconds() - 30_000L,
                }.ToJsonString());
            BridgeLocalHealthSnapshot waitingMenu = bridgeClient.EvaluateLocalHealth(TimeSpan.FromSeconds(5), fixedNow);
            Require(waitingMenu.Status == BridgeLocalHealthStatus.ModLoadedWaitingForMenu && waitingMenu.StatusCode == "mod-loaded-waiting-for-menu",
                "EvaluateLocalHealth maps active mod-loaded process to ModLoadedWaitingForMenu");

            Directory.CreateDirectory(Path.Combine(tempRoot, "outbox"));
            var directClient = new AutomationBridgeClient(tempRoot);

            // 3. Transport delayed response + fallback polling check
            string delayedId = "delayed-cmd-" + Guid.NewGuid().ToString("N");
            Task writerTask = Task.Run(async () =>
            {
                await Task.Delay(350);
                AtomicFilePublication.WriteTextAtomic(
                    Path.Combine(tempRoot, "outbox", delayedId + ".json"),
                    new JsonObject
                    {
                        ["protocolVersion"] = 1,
                        ["id"] = delayedId,
                        ["op"] = "ping",
                        ["ok"] = true,
                        ["errorCode"] = string.Empty,
                        ["message"] = "pong",
                        ["data"] = new JsonObject(),
                    }.ToJsonString());
            });
            BridgeResponse delayedResp = directClient.SendEnvelopeAsync(
                "ping",
                new Dictionary<string, string> { ["id"] = delayedId },
                TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            writerTask.GetAwaiter().GetResult();
            Require(delayedResp.Ok && delayedResp.Id == delayedId && delayedResp.Message == "pong",
                "AutomationBridgeClient reliably receives delayed response");

            // 4. Domain SDK facade routing, binding injection, write-gate enforcement & telemetry
            var fake = new RecordingSender();
            var telemetryEvents = new List<BridgeCommandTelemetry>();
            var readOnlySdk = new Shapez2AutomationSdk(fake, TimeSpan.FromSeconds(5), binding, allowWrite: false)
                .WithTelemetry(telemetryEvents.Add);

            BridgeResponse list = readOnlySdk.Islands.ListAsync(limit: 25, offset: 5).GetAwaiter().GetResult();
            Require(list.Ok && fake.LastOperation == "list_islands" &&
                fake.LastValues["limit"] == "25" && fake.LastValues["offset"] == "5" &&
                fake.LastValues["expectedBridgeInstanceId"] == "inst-42" &&
                fake.LastValues["expectedSavegameUuid"] == "save-uuid-9",
                "Islands.ListAsync forwards pagination and session binding");
            Require(telemetryEvents.Count == 1 && telemetryEvents[0].Operation == "list_islands" && telemetryEvents[0].Ok == true && telemetryEvents[0].Exception == null,
                "Telemetry records successful command completion");

            BridgeResponse lookup = readOnlySdk.Islands.LookupByOriginsAsync([new ChunkCoordinate(2, 0, 0), new ChunkCoordinate(4, -1, 0)]).GetAwaiter().GetResult();
            Require(lookup.Ok && fake.LastOperation == "island_origin_lookup" && fake.LastValues["origins"] == "2,0,0;4,-1,0",
                "Islands.LookupByOriginsAsync encodes chunk origins accurately");

            bool writeDenied = false;
            try { readOnlySdk.Blueprints.CopySelectionAsync().GetAwaiter().GetResult(); }
            catch (InvalidOperationException) { writeDenied = true; }
            Require(writeDenied && fake.LastOperation == "island_origin_lookup",
                "Read-only SDK rejects write commands locally before dispatch");

            bool uiWriteDenied = false;
            try { readOnlySdk.Ui.ClickButtonAsync(buttonPath: "Canvas/Ok").GetAwaiter().GetResult(); }
            catch (InvalidOperationException) { uiWriteDenied = true; }
            Require(uiWriteDenied, "Read-only SDK rejects Ui.ClickButtonAsync locally");

            bool observerWriteDenied = false;
            try { readOnlySdk.Diagnostics.PlacementObservationStartAsync().GetAwaiter().GetResult(); }
            catch (InvalidOperationException) { observerWriteDenied = true; }
            Require(observerWriteDenied, "Read-only SDK enforces write authorization on placement_observation_start");

            var writeSdk = readOnlySdk.WithWriteAuthorization(true);
            BridgeResponse copy = writeSdk.Blueprints.CopySelectionAsync().GetAwaiter().GetResult();
            Require(copy.Ok && fake.LastOperation == "copy_selection" && fake.LastValues["allowWrite"] == "true",
                "Write-authorized SDK attaches allowWrite=true");

            BridgeResponse feature = writeSdk.Features.InvokeActionAsync("mod.svc", "inst-1", "convert", [10, 12], dryRun: false, confirmAction: true).GetAwaiter().GetResult();
            Require(feature.Ok && fake.LastOperation == "feature_action" &&
                fake.LastValues["serviceId"] == "mod.svc" && fake.LastValues["islandIds"] == "10,12" && fake.LastValues["confirmAction"] == "true",
                "Features.InvokeActionAsync formats provider action parameters");

            // 5. Structured failure parsing and EnsureSuccess() + telemetry on rejection
            fake.EnqueueResponse(new JsonObject
            {
                ["protocolVersion"] = 1,
                ["id"] = "cmd-err",
                ["op"] = "edit_building",
                ["ok"] = false,
                ["errorCode"] = "write_gate_closed",
                ["message"] = "fixed test save not loaded",
                ["data"] = new JsonObject(),
                ["failure"] = new JsonObject
                {
                    ["reasonCode"] = "write_gate_closed",
                    ["category"] = "safety-gate",
                    ["nextAction"] = "Load the configured fixed test save.",
                    ["retryable"] = false,
                    ["writeOutcome"] = "not-written",
                },
            });
            BridgeResponse failed = writeSdk.Buildings.EditAsync(new BuildingEditRequest("move", BuildingId: 7, DryRun: false, ConfirmEdit: true)).GetAwaiter().GetResult();
            Require(!failed.Ok && failed.ErrorCode == "write_gate_closed" && failed.Failure?.Retryable == false && failed.Failure?.WriteOutcome == "not-written",
                "BridgeResponse parses structured failure metadata");
            Require(telemetryEvents.Last().Ok == false && telemetryEvents.Last().ErrorCode == "write_gate_closed",
                "Telemetry captures rejected response errorCode");
            bool threw = false;
            try { failed.EnsureSuccess(); }
            catch (BridgeRejectedException ex) when (ex.ErrorCode == "write_gate_closed" && ex.Failure?.Category == "safety-gate") { threw = true; }
            Require(threw, "EnsureSuccess throws BridgeRejectedException with structured failure");

            // 6. Typed models, ListAllAsync pagination, builders, UiSdk & missing domains
            fake.EnqueueResponse(OkEnvelope("capabilities", new JsonObject
            {
                ["protocolVersion"] = 1,
                ["commands"] = new JsonArray(
                    new JsonObject
                    {
                        ["op"] = "ping",
                        ["cli"] = "ping",
                        ["phase"] = "session",
                        ["category"] = "meta",
                        ["stability"] = "stable",
                        ["controlPath"] = "read-only",
                        ["requiresWrite"] = false,
                        ["destructive"] = false,
                        ["summary"] = "ping",
                        ["parameters"] = new JsonArray(),
                    }),
            }));
            CapabilityCatalog catalog = writeSdk.Meta.GetCapabilitiesAsync().GetAwaiter().GetResult().RequireData();
            Require(catalog.Commands.Count == 1 && catalog.Find("ping")?.Cli == "ping",
                "Meta.GetCapabilitiesAsync parses CapabilityCatalog");

            fake.EnqueueResponse(OkEnvelope("doctor", new JsonObject
            {
                ["phase"] = "target-session-ready",
                ["targetTestSaveLoaded"] = true,
                ["writeCommandsAllowed"] = true,
                ["recommendations"] = new JsonArray("ready to write"),
            }));
            DoctorReport doctor = writeSdk.Meta.GetDoctorAsync().GetAwaiter().GetResult().RequireData();
            Require(doctor.TargetTestSaveLoaded && doctor.WriteCommandsAllowed && doctor.RecommendedNextStep == "ready to write",
                "Meta.GetDoctorAsync parses DoctorReport");

            // ListAllAsync multi-page & duplicate detection
            fake.EnqueueResponse(OkEnvelope("list_islands", new JsonObject
            {
                ["total"] = 3,
                ["limit"] = 2,
                ["items"] = new JsonArray(
                    new JsonObject { ["id"] = 10, ["definition"] = "Foundation_1x1", ["x"] = 1, ["y"] = 2, ["z"] = 0, ["rotation"] = "South", ["buildings"] = 4 },
                    new JsonObject { ["id"] = 11, ["definition"] = "Foundation_1x1", ["x"] = 3, ["y"] = 4, ["z"] = 0, ["rotation"] = 2, ["buildings"] = 2 }),
            }));
            fake.EnqueueResponse(OkEnvelope("list_islands", new JsonObject
            {
                ["total"] = 3,
                ["limit"] = 2,
                ["items"] = new JsonArray(
                    new JsonObject { ["id"] = 12, ["definition"] = "Foundation_2x2", ["x"] = 5, ["y"] = 6, ["z"] = 1, ["rotation"] = "North", ["buildings"] = 0 }),
            }));
            IReadOnlyList<IslandSummary> allIslands = writeSdk.Islands.ListAllAsync(pageSize: 2).GetAwaiter().GetResult();
            Require(allIslands.Count == 3 && allIslands[0].Rotation == 1 && allIslands[1].Id == 11 && allIslands[2].Origin == new ChunkCoordinate(5, 6, 1),
                "Islands.ListAllAsync automatically pages through all islands");

            fake.EnqueueResponse(OkEnvelope("list_islands", new JsonObject
            {
                ["total"] = 2,
                ["limit"] = 1,
                ["items"] = new JsonArray(new JsonObject { ["id"] = 10, ["definition"] = "Foundation_1x1", ["x"] = 0, ["y"] = 0, ["z"] = 0, ["rotation"] = 0, ["buildings"] = 0 }),
            }));
            fake.EnqueueResponse(OkEnvelope("list_islands", new JsonObject
            {
                ["total"] = 2,
                ["limit"] = 1,
                ["items"] = new JsonArray(new JsonObject { ["id"] = 10, ["definition"] = "Foundation_1x1", ["x"] = 0, ["y"] = 0, ["z"] = 0, ["rotation"] = 0, ["buildings"] = 0 }),
            }));
            bool dupDetected = false;
            try { writeSdk.Islands.ListAllAsync(pageSize: 1).GetAwaiter().GetResult(); }
            catch (InvalidOperationException) { dupDetected = true; }
            Require(dupDetected, "Islands.ListAllAsync fails closed on duplicate island IDs across pages");

            // Request builders + validation
            bool emptyBatchRejected = false;
            try { _ = new FixtureBatchBuilder().ToJsonString(); }
            catch (InvalidOperationException) { emptyBatchRejected = true; }
            Require(emptyBatchRejected, "FixtureBatchBuilder rejects empty batch");

            var batchBuilder = new FixtureBatchBuilder()
                .AddIsland("Foundation_1x1", new ChunkCoordinate(100, 200, 0), rotation: 1, buildings: [
                    new FixtureBuildingSpec("SandboxItemProducerDefaultInternalVariant", 1, 2, 0, 0, "CuCuCuCu"),
                ], label: "producer");
            BridgeResponse createBatchDry = writeSdk.Islands.CreateFixtureBatchAsync(batchBuilder, dryRun: true).GetAwaiter().GetResult();
            Require(createBatchDry.Ok && fake.LastOperation == "create_fixture_batch" &&
                JsonNode.Parse(fake.LastValues["fixturesJson"])?["fixtures"]?[0]?["buildings"]?[0]?["resourceItemCode"]?.GetValue<string>() == "CuCuCuCu",
                "FixtureBatchBuilder serializes valid fixturesJson");

            bool emptyLayoutRejected = false;
            try { _ = new LayoutPlanBuilder().ToJsonString(); }
            catch (InvalidOperationException) { emptyLayoutRejected = true; }
            Require(emptyLayoutRejected, "LayoutPlanBuilder rejects empty plan");

            bool dupClientIdRejected = false;
            try
            {
                _ = new LayoutPlanBuilder()
                    .AddBuilding("b1", 10, "BeltDefaultForwardInternalVariant", 1, 1)
                    .RotateBuilding("b1", 20, 1);
            }
            catch (ArgumentException) { dupClientIdRejected = true; }
            Require(dupClientIdRejected, "LayoutPlanBuilder rejects duplicate clientId");

            var layoutPlan = new LayoutPlanBuilder()
                .AddBuilding("add-1", 10, "BeltDefaultForwardInternalVariant", 1, 2, 0, 1, new LayoutBuildingConfiguration("mode", "fast"))
                .MoveBuilding("move-1", 21, 2, 3, 0, 2, "tok-1")
                .RotateBuilding("rot-1", 22, 3)
                .ReplaceBuilding("rep-1", 23, "TrashDefaultInternalVariant")
                .DeleteBuilding("del-1", 24);
            BridgeResponse layoutDry = writeSdk.Buildings.ApplyLayoutAsync(layoutPlan, dryRun: true).GetAwaiter().GetResult();
            JsonArray? parsedActions = JsonNode.Parse(fake.LastValues["planJson"])?["actions"]?.AsArray();
            Require(layoutDry.Ok && fake.LastOperation == "layout_apply" && parsedActions?.Count == 5 &&
                parsedActions[0]?["configuration"]?["property"]?.GetValue<string>() == "mode",
                "LayoutPlanBuilder serializes layout-plan.schema.json compliant JSON");

            // UiSdk & Viewport & Features typed
            Require(writeSdk.Ui.SnapshotAsync(limit: 10, filter: "HUD", includeInactive: true).GetAwaiter().GetResult().Ok && fake.LastOperation == "ui_snapshot", "Ui.SnapshotAsync works");
            Require(writeSdk.Ui.ListButtonsAsync("Play", false, 5).GetAwaiter().GetResult().Ok && fake.LastOperation == "ui_buttons", "Ui.ListButtonsAsync works");
            Require(writeSdk.Ui.ButtonStatusAsync(buttonPath: "Canvas/Play", expectedInstanceId: 5).GetAwaiter().GetResult().Ok && fake.LastOperation == "ui_button_status", "Ui.ButtonStatusAsync works");
            Require(writeSdk.Ui.ClickButtonAsync(buttonPath: "Canvas/Play").GetAwaiter().GetResult().Ok && fake.LastOperation == "click_ui_button", "Ui.ClickButtonAsync works");
            Require(writeSdk.Ui.ScreenHitProbeAsync(100, 200, true).GetAwaiter().GetResult().Ok && fake.LastOperation == "screen_hit_probe", "Ui.ScreenHitProbeAsync works");

            fake.EnqueueResponse(OkEnvelope("viewport_snapshot", new JsonObject
            {
                ["centerX"] = 10.5, ["centerY"] = 20.5, ["cameraX"] = 10.5, ["cameraY"] = 20.5,
                ["z"] = 0, ["zoom"] = 120.0, ["targetZoom"] = 120.0, ["angle"] = 45.0, ["rotationDegrees"] = 90.0, ["captureWithinTolerance"] = true,
            }));
            ViewportSnapshot vp = writeSdk.Viewport.SnapshotTypedAsync().GetAwaiter().GetResult().RequireData();
            Require(vp.CaptureWithinTolerance && Math.Abs(vp.CenterX - 10.5) < 0.001, "Viewport.SnapshotTypedAsync parses ViewportSnapshot");

            fake.EnqueueResponse(OkEnvelope("feature_services", new JsonObject
            {
                ["services"] = new JsonArray(new JsonObject
                {
                    ["serviceId"] = "svc.a",
                    ["serviceInstanceId"] = "inst.a",
                    ["assembly"] = "ModA",
                    ["moduleVersionId"] = "mvid-a",
                    ["actions"] = new JsonArray(new JsonObject { ["id"] = "act", ["requiresWrite"] = true, ["destructive"] = false, ["supportsDryRun"] = true, ["summary"] = "do" }),
                }),
                ["invalidServices"] = new JsonArray(new JsonObject
                {
                    ["serviceId"] = "svc.bad",
                    ["serviceInstanceId"] = "inst.bad",
                    ["errorCode"] = "service/invalid-descriptor",
                    ["message"] = "bad descriptor",
                }),
            }));
            FeatureServiceDiscoveryResult discovery = writeSdk.Features.DiscoverTypedAsync().GetAwaiter().GetResult().RequireData();
            Require(discovery.Services.Count == 2 && discovery.FindValid("svc.a")?.Actions.Count == 1 && discovery.FindValid("svc.bad") == null,
                "Features.DiscoverTypedAsync separates valid and invalid feature services");

            // 6b. High-frequency strongly typed snapshot DTOs
            fake.EnqueueResponse(OkEnvelope("runtime_conditions_snapshot", new JsonObject
            {
                ["observationStatus"] = "observed",
                ["bridgeInstanceId"] = "inst-42",
                ["bridgeProcessId"] = 99,
                ["savegameInternalUuid"] = "save-uuid",
                ["sampledUnixMs"] = 12345L,
                ["applicationFocused"] = true,
                ["window"] = new JsonObject { ["observable"] = true, ["reason"] = "observed", ["handle"] = 100L, ["ownerProcessId"] = 99u, ["visible"] = true, ["minimized"] = false, ["foreground"] = false },
                ["frame"] = new JsonObject { ["count"] = 250, ["monotonicTimestamp"] = 5000L, ["monotonicFrequency"] = 1000L },
                ["graphicsActual"] = new JsonObject { ["vSyncCount"] = 0, ["targetFrameRate"] = 60 },
                ["simulation"] = new JsonObject { ["available"] = true, ["ticks"] = 8000L, ["ticksPerSecond"] = 60L },
                ["performance"] = new JsonObject { ["status"] = "comparable", ["policy"] = "visible-unfocused", ["wallSeconds"] = 1.5, ["frameDelta"] = 90L, ["framesPerSecond"] = 60.0, ["simulationSeconds"] = 1.5, ["simulationTicksPerWallSecond"] = 60.0 },
            }));
            RuntimeConditionsSnapshot rtSnap = writeSdk.Meta.GetRuntimeConditionsAsync("visible-unfocused").GetAwaiter().GetResult().RequireData();
            Require(rtSnap.ObservationStatus == "observed" && rtSnap.Window.Foreground == false && rtSnap.Frame.TargetFrameRate == 60 &&
                rtSnap.Simulation.Ticks == 8000L && rtSnap.Performance.Status == "comparable",
                "Meta.GetRuntimeConditionsAsync parses RuntimeConditionsSnapshot");

            fake.EnqueueResponse(OkEnvelope("island_origin_lookup", new JsonObject
            {
                ["scannedIslandCount"] = 10,
                ["scannedBuildingCount"] = 45,
                ["origins"] = new JsonArray(new JsonObject
                {
                    ["x"] = 2, ["y"] = 0, ["z"] = 0, ["matchCount"] = 1,
                    ["matches"] = new JsonArray(new JsonObject { ["id"] = 44u, ["definition"] = "Foundation_1x1", ["x"] = 2, ["y"] = 0, ["z"] = 0, ["rotation"] = "East", ["buildings"] = 3 }),
                }),
            }));
            IslandOriginLookupResult originResult = writeSdk.Islands.LookupByOriginsTypedAsync([new ChunkCoordinate(2, 0, 0)]).GetAwaiter().GetResult().RequireData();
            Require(originResult.ScannedIslandCount == 10 && originResult.Origins.Count == 1 && originResult.Origins[0].Matches[0].Id == 44u,
                "Islands.LookupByOriginsTypedAsync parses IslandOriginLookupResult");

            fake.EnqueueResponse(OkEnvelope("island_batch_snapshot", new JsonObject
            {
                ["coordinateSpace"] = "island-local",
                ["count"] = 1,
                ["fingerprint"] = "fp-1",
                ["layoutSha256"] = "sha-batch",
                ["bridgeInstanceId"] = "inst-42",
                ["savegameInternalUuid"] = "save-uuid",
                ["items"] = new JsonArray(new JsonObject
                {
                    ["island"] = new JsonObject { ["id"] = 44u, ["definition"] = "Foundation_1x1", ["x"] = 2, ["y"] = 0, ["z"] = 0, ["rotation"] = 0, ["buildings"] = 1 },
                    ["buildings"] = new JsonArray(new JsonObject { ["buildingId"] = 9001L, ["islandId"] = 44u, ["definition"] = "BeltDefaultForwardInternalVariant", ["x"] = 1, ["y"] = 2, ["z"] = 0, ["rotation"] = "North", ["rotationSpace"] = "island-local", ["editToken"] = "tok-9001" }),
                    ["layout"] = new JsonArray(new JsonObject { ["definition"] = "BeltDefaultForwardInternalVariant", ["x"] = 1, ["y"] = 2, ["z"] = 0, ["rotation"] = 3, ["configurationBase64"] = "AQ==" }),
                    ["localLayoutSha256"] = "sha-local",
                    ["configurationEncoding"] = "native-blueprint-current-version-base64",
                }),
            }));
            IslandBatchSnapshot batchSnap = writeSdk.Islands.BatchSnapshotTypedAsync([44], "island-local").GetAwaiter().GetResult().RequireData();
            Require(batchSnap.LayoutSha256 == "sha-batch" && batchSnap.Items[0].LocalLayoutSha256 == "sha-local" &&
                batchSnap.Items[0].Buildings[0].Rotation == 3 && batchSnap.Items[0].Layout[0].ConfigurationBase64 == "AQ==",
                "Islands.BatchSnapshotTypedAsync parses IslandBatchSnapshot");

            fake.EnqueueResponse(OkEnvelope("building_configuration", new JsonObject
            {
                ["buildingId"] = 9001L,
                ["definition"] = "SandboxItemProducerDefaultInternalVariant",
                ["building"] = new JsonObject { ["buildingId"] = 9001L, ["islandId"] = 44u, ["definition"] = "SandboxItemProducerDefaultInternalVariant", ["x"] = 1, ["y"] = 2, ["z"] = 0, ["rotation"] = 0, ["editToken"] = "tok-9001" },
                ["state"] = new JsonObject { ["ok"] = true },
                ["before"] = new JsonObject { ["shape"] = "CuCuCuCu" },
                ["applied"] = false,
                ["dryRun"] = true,
            }));
            BuildingConfigurationSnapshot cfgSnap = writeSdk.Buildings.GetConfigurationTypedAsync(9001L).GetAwaiter().GetResult().RequireData();
            Require(cfgSnap.BuildingId == 9001L && cfgSnap.Before["shape"]?.GetValue<string>() == "CuCuCuCu" && cfgSnap.Building.EditToken == "tok-9001",
                "Buildings.GetConfigurationTypedAsync parses BuildingConfigurationSnapshot");

            fake.EnqueueResponse(OkEnvelope("port_flow_observation", new JsonObject
            {
                ["token"] = "pf-tok",
                ["state"] = "stopped",
                ["endReason"] = "requested",
                ["startedUnixMs"] = 100L,
                ["expiresUnixMs"] = 200L,
                ["endedUnixMs"] = 150L,
                ["durationMs"] = 1000,
                ["islandIds"] = new JsonArray(44u),
                ["attachedReceiverCount"] = 1,
                ["hooksRemain"] = false,
                ["attachedHookCount"] = 0,
                ["foreignHooksPreserved"] = true,
                ["receivers"] = new JsonArray(new JsonObject
                {
                    ["buildingId"] = 9002L,
                    ["receiverIndex"] = 0,
                    ["acceptedTotal"] = 5L,
                    ["acceptedShapes"] = new JsonObject { ["CuCuCuCu"] = 5L },
                    ["foreignHookCountBefore"] = 1,
                    ["ownHookAttached"] = false,
                }),
            }));
            PortFlowObservationStatus pfObs = writeSdk.Diagnostics.PortFlowObservationTypedAsync("status", "pf-tok").GetAwaiter().GetResult().RequireData();
            Require(pfObs.State == "stopped" && pfObs.ForeignHooksPreserved && pfObs.Receivers[0].AcceptedShapes["CuCuCuCu"] == 5L,
                "Diagnostics.PortFlowObservationTypedAsync parses PortFlowObservationStatus");

            fake.EnqueueResponse(OkEnvelope("port_flow_snapshot", new JsonObject
            {
                ["capturedUnixMs"] = 999L,
                ["capturedSimulationTicks"] = 555L,
                ["includeInternalFluidPorts"] = false,
                ["island"] = new JsonObject { ["id"] = 44u, ["definition"] = "Foundation_1x1", ["x"] = 2, ["y"] = 0, ["z"] = 0, ["rotation"] = 0, ["buildings"] = 2 },
                ["connectivity"] = new JsonObject { ["connected"] = true },
                ["boundaryPortCount"] = 1,
                ["ports"] = new JsonArray(new JsonObject
                {
                    ["buildingId"] = 9002L, ["definition"] = "BeltPortReceiverInternalVariant", ["portRole"] = "input",
                    ["notchIndex"] = 0, ["isBoundaryPort"] = true, ["isFluidBoundaryPort"] = false,
                    ["tile"] = "1,2,0", ["localizedSimulationFound"] = true, ["simulation"] = "BeltSimulation",
                    ["lanes"] = new JsonArray(new JsonObject()), ["fluidLanes"] = new JsonArray(),
                }),
            }));
            PortFlowSnapshot pfSnap = writeSdk.Diagnostics.PortFlowSnapshotTypedAsync(44).GetAwaiter().GetResult().RequireData();
            Require(pfSnap.BoundaryPortCount == 1 && pfSnap.Island?.Id == 44u && pfSnap.Ports[0].PortRole == "input",
                "Diagnostics.PortFlowSnapshotTypedAsync parses PortFlowSnapshot");

            // 7. *AndWaitAsync polling workflows
            fake.DispatchedOperations.Clear();
            fake.EnqueueResponse(OkEnvelope("delete_islands", new JsonObject { ["state"] = "pending", ["planToken"] = "pt-1" }));
            fake.EnqueueResponse(OkEnvelope("island_operation_status", new JsonObject { ["state"] = "pending", ["planToken"] = "pt-1" }));
            fake.EnqueueResponse(OkEnvelope("island_operation_status", new JsonObject { ["state"] = "succeeded", ["planToken"] = "pt-1" }));
            AsyncOperationResult delWait = writeSdk.Islands.DeleteBatchAndWaitAsync([10], dryRun: false, planToken: "pt-1", expectedCount: 1, expectedFingerprint: "fp", confirmDelete: true, timeout: TimeSpan.FromSeconds(5))
                .GetAwaiter().GetResult().RequireData();
            Require(delWait.State == "succeeded" && fake.DispatchedOperations.Count(op => op == "delete_islands") == 1 && fake.DispatchedOperations.Count(op => op == "island_operation_status") == 2,
                "DeleteBatchAndWaitAsync dispatches once and polls island_operation_status until succeeded");

            fake.DispatchedOperations.Clear();
            fake.EnqueueResponse(OkEnvelope("create_fixture_batch", new JsonObject { ["state"] = "pending", ["operationId"] = "fb-1" }));
            fake.EnqueueResponse(OkEnvelope("fixture_batch_status", new JsonObject { ["state"] = "pending", ["operationId"] = "fb-1" }));
            fake.EnqueueResponse(OkEnvelope("fixture_batch_status", new JsonObject { ["state"] = "succeeded", ["operationId"] = "fb-1", ["createdIslandIds"] = new JsonArray(88u) }));
            AsyncOperationResult batchWait = writeSdk.Islands.CreateFixtureBatchAndWaitAsync(batchBuilder, dryRun: false, confirmCreate: true, timeout: TimeSpan.FromSeconds(5))
                .GetAwaiter().GetResult().RequireData();
            Require(batchWait.State == "succeeded" && batchWait.CreatedIslandIds.SequenceEqual([88u]) && fake.DispatchedOperations.Count(op => op == "create_fixture_batch") == 1,
                "CreateFixtureBatchAndWaitAsync dispatches once and polls fixture_batch_status until succeeded");

            fake.DispatchedOperations.Clear();
            fake.EnqueueResponse(OkEnvelope("feature_action", new JsonObject { ["accepted"] = true, ["state"] = "pending", ["operationId"] = "fa-1" }));
            fake.EnqueueResponse(OkEnvelope("feature_operation_status", new JsonObject { ["state"] = "succeeded", ["operationId"] = "fa-1" }));
            AsyncOperationResult featWait = writeSdk.Features.InvokeActionAndWaitAsync("svc.a", "inst.a", "act", [10], dryRun: false, confirmAction: true, timeout: TimeSpan.FromSeconds(5))
                .GetAwaiter().GetResult().RequireData();
            Require(featWait.State == "succeeded" && fake.DispatchedOperations.Count(op => op == "feature_action") == 1 && fake.DispatchedOperations.Count(op => op == "feature_operation_status") == 1,
                "InvokeActionAndWaitAsync dispatches once and polls feature_operation_status until succeeded");

            // Blueprints.PlaceAsync over direct SDK
            fake.DispatchedOperations.Clear();
            fake.EnqueueResponse(OkEnvelope("blueprint_inspect", new JsonObject { ["blueprintType"] = "IslandBlueprint", ["islandCount"] = 1, ["buildingCount"] = 2 }));
            fake.EnqueueResponse(OkEnvelope("list_islands", new JsonObject { ["total"] = 1, ["limit"] = 500, ["items"] = new JsonArray(new JsonObject { ["id"] = 5, ["definition"] = "Foundation_1x1", ["x"] = 0, ["y"] = 0, ["z"] = 0, ["rotation"] = 0, ["buildings"] = 0 }) }));
            fake.EnqueueResponse(OkEnvelope("blueprint_start_preview", new JsonObject { ["previewStarted"] = true }));
            fake.EnqueueResponse(OkEnvelope("confirm_blueprint_placement_at_coordinate", new JsonObject { ["state"] = "succeeded" }));
            fake.EnqueueResponse(OkEnvelope("list_islands", new JsonObject { ["total"] = 2, ["limit"] = 500, ["items"] = new JsonArray(
                new JsonObject { ["id"] = 5, ["definition"] = "Foundation_1x1", ["x"] = 0, ["y"] = 0, ["z"] = 0, ["rotation"] = 0, ["buildings"] = 0 },
                new JsonObject { ["id"] = 6, ["definition"] = "Foundation_1x1", ["x"] = 10, ["y"] = 10, ["z"] = 0, ["rotation"] = 0, ["buildings"] = 2 }) }));
            fake.EnqueueResponse(OkEnvelope("island_batch_snapshot", new JsonObject { ["items"] = new JsonArray(new JsonObject { ["buildings"] = new JsonArray(new JsonObject(), new JsonObject()) }) }));
            fake.EnqueueResponse(OkEnvelope("stop_blueprint", new JsonObject()));
            BlueprintPlacementResult placed = writeSdk.Blueprints.PlaceAsync(new BlueprintPlacementRequest(null, "bp-code", 10, 10, 0), confirmPlace: true, TimeSpan.FromSeconds(5))
                .GetAwaiter().GetResult().RequireData();
            Require(placed.CreatedIslandIds.SequenceEqual([6u]) && fake.DispatchedOperations.Contains("stop_blueprint"),
                "Blueprints.PlaceAsync places blueprint, verifies created island/building counts, and stops preview");

            // 8. Managed IAsyncDisposable scopes (normal exit, exception exit, and explicit stop idempotency)
            fake.DispatchedOperations.Clear();
            fake.EnqueueResponse(OkEnvelope("graphics_settings_snapshot", new JsonObject { ["snapshotToken"] = "gfx-1" }));
            fake.EnqueueResponse(OkEnvelope("graphics_settings_minimal", new JsonObject { ["snapshotToken"] = "gfx-1" }));
            fake.EnqueueResponse(OkEnvelope("graphics_settings_restore", new JsonObject { ["snapshotToken"] = "gfx-1" }));
            {
                GraphicsSettingsScope gfxScope = writeSdk.Graphics.EnterMinimalScopeAsync().GetAwaiter().GetResult();
                gfxScope.DisposeAsync().AsTask().GetAwaiter().GetResult();
                gfxScope.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            Require(fake.DispatchedOperations.Count(op => op == "graphics_settings_restore") == 1,
                "GraphicsSettingsScope restores once and DisposeAsync is idempotent");

            fake.DispatchedOperations.Clear();
            fake.EnqueueResponse(OkEnvelope("graphics_settings_snapshot", new JsonObject { ["snapshotToken"] = "gfx-2" }));
            fake.EnqueueResponse(OkEnvelope("graphics_settings_minimal", new JsonObject { ["snapshotToken"] = "gfx-2" }));
            fake.EnqueueResponse(OkEnvelope("graphics_settings_restore", new JsonObject { ["snapshotToken"] = "gfx-2" }));
            try
            {
                awaitUsingGraphicsException(writeSdk).GetAwaiter().GetResult();
            }
            catch (InvalidOperationException) { }
            Require(fake.DispatchedOperations.Count(op => op == "graphics_settings_restore") == 1,
                "GraphicsSettingsScope restores cleanly when body throws");

            fake.DispatchedOperations.Clear();
            PortFlowObservationScope flowScope = writeSdk.Diagnostics.StartPortFlowScopeAsync([10]).GetAwaiter().GetResult();
            Require(!string.IsNullOrWhiteSpace(flowScope.Token), "PortFlowObservationScope generates token");
            flowScope.StopAsync().GetAwaiter().GetResult();
            flowScope.DisposeAsync().AsTask().GetAwaiter().GetResult();
            Require(fake.DispatchedOperations.Count(op => op == "port_flow_observation") == 2,
                "PortFlowObservationScope StopAsync + DisposeAsync does not send duplicate stop");

            fake.DispatchedOperations.Clear();
            PlacementObservationScope placeObs = writeSdk.Diagnostics.StartPlacementObservationScopeAsync().GetAwaiter().GetResult();
            placeObs.DisposeAsync().AsTask().GetAwaiter().GetResult();
            Require(fake.DispatchedOperations.SequenceEqual(["placement_observation_start", "placement_observation_stop"]),
                "PlacementObservationScope auto-stops on DisposeAsync");

            fake.DispatchedOperations.Clear();
            BlueprintPreviewScope previewScope = writeSdk.Blueprints.StartPreviewScopeAsync(code: "bp").GetAwaiter().GetResult();
            previewScope.DisposeAsync().AsTask().GetAwaiter().GetResult();
            Require(fake.DispatchedOperations.SequenceEqual(["blueprint_start_preview", "stop_blueprint"]),
                "BlueprintPreviewScope stops preview on DisposeAsync");

            // 9. Production bridge command <-> Shapez2AutomationSdk 100% coverage audit
            if (!string.IsNullOrWhiteSpace(repoRoot))
            {
                string routerText = File.ReadAllText(Path.Combine(repoRoot, "src", "Shapez2AutomationBridge", "Core", "AutomationBridge.CommandRouter.cs"));
                string sdkText = File.ReadAllText(Path.Combine(repoRoot, "src", "Shapez2Automation.Sdk", "Shapez2AutomationSdk.cs"));
                string filteredRouter = Regex.Replace(routerText, @"#if\s+BRIDGE_FIXTURE_EXTENSIONS.*?#endif", string.Empty, RegexOptions.Singleline);
                var bridgeOps = Regex.Matches(filteredRouter, @"new\s+CommandDescriptor\(\s*""([^""]+)""")
                    .Select(m => m.Groups[1].Value)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                Require(bridgeOps.Length == 71, $"Expected 71 production CommandDescriptor entries, found {bridgeOps.Length}");
                var sdkOps = Regex.Matches(sdkText, @"\bSendAsync\(\s*""([^""]+)""")
                    .Select(m => m.Groups[1].Value)
                    .ToHashSet(StringComparer.Ordinal);
                string[] missing = bridgeOps.Where(op => !sdkOps.Contains(op)).ToArray();
                Require(missing.Length == 0, "Missing Shapez2AutomationSdk wrappers for production bridge commands: " + string.Join(", ", missing));
            }

            // 10. First-class AutomationSessionManager (sync + async + AutomationSessionScope) + AutomationSessionClient.AsSdk()
            string sessionBridgeRoot = Path.Combine(tempRoot, "session-bridge");
            string sessionRunDir = Path.Combine(tempRoot, "session-run");
            string scopeRunDir = Path.Combine(tempRoot, "session-scope-run");
            Directory.CreateDirectory(Path.Combine(sessionBridgeRoot, "inbox"));
            Directory.CreateDirectory(Path.Combine(sessionBridgeRoot, "outbox"));
            using var pumpCts = new CancellationTokenSource();
            Task pump = Task.Run(() => RunMockSessionBridgePump(sessionBridgeRoot, pumpCts.Token));
            try
            {
                BridgeResponse prepared = AutomationSessionManager.Prepare(sessionRunDir, sessionBridgeRoot, new SessionPrepareOptions(Launch: false, AllowWrite: false), TimeSpan.FromSeconds(10));
                Require(prepared.Ok && prepared.Data["state"]?.GetValue<string>() == "ready",
                    "AutomationSessionManager.Prepare initializes a ready session manifest");

                BridgeResponse statusResp = AutomationSessionManager.GetStatus(sessionRunDir, sessionBridgeRoot, TimeSpan.FromSeconds(10));
                Require(statusResp.Ok && statusResp.Data["state"]?.GetValue<string>() == "ready",
                    "AutomationSessionManager.GetStatus observes live session identity");

                AutomationSessionClient sessionClient = AutomationSessionManager.OpenClient(sessionRunDir, sessionBridgeRoot, TimeSpan.FromSeconds(15), allowWrite: true);
                BridgeResponse ping = sessionClient.AsSdk().Meta.PingAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                Require(ping.Ok && ping.Message == "pong",
                    "AutomationSessionClient.AsSdk() dispatches read commands through the session journal");

                BridgeResponse writeViaSessionSdk = sessionClient.AsSdk().Blueprints.CopySelectionAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                Require(writeViaSessionSdk.Ok,
                    "AutomationSessionClient.AsSdk() dispatches write commands without injecting reserved allowWrite before session parameter validation");

                var sessionBatch = new FixtureBatchBuilder().AddIsland("Foundation_1x1", new ChunkCoordinate(2, 3, 0));
                AsyncOperationResult sessionCreated = sessionClient.AsSdk().Islands
                    .CreateFixtureBatchAndWaitAsync(sessionBatch, dryRun: false, confirmCreate: true, timeout: TimeSpan.FromSeconds(10))
                    .GetAwaiter().GetResult().RequireData();
                Require(sessionCreated.State == "succeeded" && sessionCreated.CreatedIslandIds.SequenceEqual([777u]),
                    "CreateFixtureBatchAndWaitAsync over AutomationSessionClient reconciles completion via ObserveOperationAsync");
                Require(sessionClient.ReadSnapshot().ResourceCount == 1,
                    "CreateFixtureBatchAndWaitAsync over AutomationSessionClient records owned islands in session.json");

                AsyncOperationResult sessionDeleted = sessionClient.AsSdk().Islands
                    .DeleteBatchAndWaitAsync([777], dryRun: false, planToken: "mock-pt-1", expectedCount: 1, expectedFingerprint: "fp", confirmDelete: true, timeout: TimeSpan.FromSeconds(10))
                    .GetAwaiter().GetResult().RequireData();
                Require(sessionDeleted.State == "succeeded",
                    "DeleteBatchAndWaitAsync over AutomationSessionClient reconciles deletion completion via ObserveOperationAsync");

                BridgeResponse audit = AutomationSessionManager.Audit(sessionRunDir, sessionBridgeRoot);
                Require(audit.Ok && (audit.Data["commands"]?.AsArray().Count ?? 0) >= 1 &&
                    audit.Data["unknownCommandCount"]?.GetValue<int>() == 0 &&
                    audit.Data["unreleasedResourceCount"]?.GetValue<int>() == 0,
                    "AutomationSessionManager.Audit sees zero unreleased resources after DeleteBatchAndWaitAsync reconciliation");

                bool closeWithoutWriteDenied = false;
                try { AutomationSessionManager.Close(sessionRunDir, sessionBridgeRoot, new SessionCloseOptions(AllowWrite: false, Handoff: true), TimeSpan.FromSeconds(10)); }
                catch (ArgumentException) { closeWithoutWriteDenied = true; }
                Require(closeWithoutWriteDenied, "AutomationSessionManager.Close rejects close without AllowWrite");

                BridgeResponse closed = AutomationSessionManager.Close(sessionRunDir, sessionBridgeRoot, new SessionCloseOptions(AllowWrite: true, Handoff: true), TimeSpan.FromSeconds(10));
                Require(closed.Ok && closed.Data["state"]?.GetValue<string>() == "handed-off",
                    "AutomationSessionManager.Close cleanly hands off an attached session");

                AutomationSessionScope sessionScope = AutomationSessionManager.PrepareScopeAsync(
                    scopeRunDir,
                    sessionBridgeRoot,
                    new SessionPrepareOptions(Launch: false, AllowWrite: true),
                    new SessionCloseOptions(AllowWrite: true, Handoff: true),
                    TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                AutomationSessionClient scopedClient = sessionScope.OpenClient(TimeSpan.FromSeconds(10), allowWrite: false);
                BridgeResponse scopedPing = scopedClient.SendEnvelopeAsync("ping", null, TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                Require(scopedPing.Ok && scopedPing.Message == "pong",
                    "AutomationSessionScope.OpenClient + SendEnvelopeAsync succeeds");
                sessionScope.DisposeAsync().AsTask().GetAwaiter().GetResult();
                sessionScope.DisposeAsync().AsTask().GetAwaiter().GetResult();
                BridgeResponse scopedStatus = AutomationSessionManager.GetStatusAsync(scopeRunDir, sessionBridgeRoot, TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                Require(sessionScope.IsClosed && scopedStatus.Data["state"]?.GetValue<string>() == "handed-off",
                    "AutomationSessionScope DisposeAsync idempotently hands off session");

                // 11. Public BridgeTestSaveProfile, BridgeAtomicFile, and strongly typed SessionSnapshot
                string atomicTarget = Path.Combine(tempRoot, "public-atomic.txt");
                BridgeAtomicFile.WriteTextAtomic(atomicTarget, "hello-sdk");
                using (FileStream fs = BridgeAtomicFile.OpenReadShared(atomicTarget))
                using (var sr = new StreamReader(fs))
                {
                    Require(sr.ReadToEnd() == "hello-sdk", "BridgeAtomicFile writes and opens shared files cleanly");
                }

                BridgeTestSaveProfile missingProfile = BridgeTestSaveProfile.Load(tempRoot);
                Require(missingProfile.Name.Length == 0 && !missingProfile.Matches("Automation Test"),
                    "BridgeTestSaveProfile.Load returns inactive empty profile when test-save.txt is missing");
                BridgeAtomicFile.WriteTextAtomic(Path.Combine(tempRoot, BridgeTestSaveProfile.FileName), "  Automation Test \r\n");
                BridgeTestSaveProfile loadedProfile = BridgeTestSaveProfile.Load(tempRoot);
                Require(loadedProfile.Matches("Automation Test") && !loadedProfile.Matches("automation test"),
                    "BridgeTestSaveProfile.Load matches exact trimmed save name");
                bool invalidProfileRejected = false;
                try { _ = BridgeTestSaveProfile.Parse("bad\nname"); }
                catch (InvalidOperationException) { invalidProfileRejected = true; }
                Require(invalidProfileRejected, "BridgeTestSaveProfile.Parse rejects multi-line save names");

                string snapshotDir = Path.Combine(tempRoot, "typed-snapshot-run");
                Directory.CreateDirectory(snapshotDir);
                Require(AutomationSessionManager.TryReadSnapshot(snapshotDir) == null,
                    "TryReadSnapshot returns null when session.json does not exist");
                BridgeAtomicFile.WriteTextAtomic(Path.Combine(snapshotDir, "session.json"), new JsonObject
                {
                    ["state"] = "ready",
                    ["bridgeRoot"] = sessionBridgeRoot,
                    ["ownsGame"] = true,
                    ["launchMode"] = "Background",
                    ["gameOwnerPid"] = Environment.ProcessId,
                    ["gameStartedUtc"] = DateTime.UtcNow.ToString("O"),
                    ["runnerPid"] = 4321,
                    ["runnerStartedUtc"] = "2026-12-09T00:00:00Z",
                    ["bridgeInstanceId"] = "mock-sdk-instance",
                    ["savegameInternalUuid"] = "mock-save-uuid",
                    ["probeGamePid"] = Environment.ProcessId,
                    ["probeState"] = "completed",
                    ["probeAllowWrite"] = true,
                    ["probeObservationDeadlineUtc"] = DateTimeOffset.UtcNow.AddMinutes(5).ToString("O"),
                    ["launchWarnings"] = new JsonArray(new JsonObject
                    {
                        ["code"] = "background-window-protection-unavailable",
                        ["message"] = "window warning",
                    }),
                    ["commands"] = new JsonArray(new JsonObject(), new JsonObject()),
                    ["resources"] = new JsonArray(new JsonObject()),
                    ["restorations"] = new JsonArray(
                        new JsonObject { ["released"] = false },
                        new JsonObject { ["released"] = true }),
                }.ToJsonString());

                SessionSnapshot? localSnapshot = AutomationSessionManager.TryReadSnapshot(snapshotDir);
                Require(localSnapshot != null &&
                    localSnapshot.State == "ready" &&
                    localSnapshot.OwnsGame &&
                    localSnapshot.LaunchMode == "Background" &&
                    localSnapshot.GameOwnerPid == Environment.ProcessId &&
                    localSnapshot.ProbeGamePid == Environment.ProcessId &&
                    localSnapshot.ProbeAllowWrite &&
                    localSnapshot.RunnerPid == 4321 &&
                    localSnapshot.BridgeInstanceId == "mock-sdk-instance" &&
                    localSnapshot.SavegameInternalUuid == "mock-save-uuid" &&
                    localSnapshot.ProbeState == "completed" &&
                    localSnapshot.ProbeObservationDeadlineUtc != null &&
                    localSnapshot.LaunchWarnings.Count == 1 &&
                    localSnapshot.LaunchWarnings[0].Code == "background-window-protection-unavailable" &&
                    localSnapshot.CommandCount == 2 &&
                    localSnapshot.ResourceCount == 1 &&
                    localSnapshot.ActiveRestorationCount == 1,
                    "SessionSnapshot.FromJson parses all session metadata and counts accurately");

                AutomationSessionClient snapshotClient = AutomationSessionClient.Open(snapshotDir, sessionBridgeRoot, TimeSpan.FromSeconds(10), allowWrite: false);
                SessionSnapshot clientSnapshot = snapshotClient.ReadSnapshot();
                Require(clientSnapshot.RunnerPid == 4321 && clientSnapshot.LaunchWarnings[0].Message == "window warning",
                    "AutomationSessionClient.ReadSnapshot returns typed SessionSnapshot");

                // 12. SessionProbeContext bootstrapper
                string probeArtifactsDir = Path.Combine(tempRoot, "probe-artifacts");
                string[] validProbeArgs =
                [
                    "--session-run-dir", snapshotDir,
                    "--bridge-root", sessionBridgeRoot,
                    "--game-pid", Environment.ProcessId.ToString(),
                    "--artifacts-dir", probeArtifactsDir,
                    "--allow-write",
                    "--custom-flag",
                ];
                bool unknownRejected = false;
                try { _ = SessionProbeContext.FromArgs(validProbeArgs); }
                catch (ArgumentException) { unknownRejected = true; }
                Require(unknownRejected, "SessionProbeContext.FromArgs rejects unknown args when ignoreUnknownArgs is false");

                using (SessionProbeContext probe = SessionProbeContext.FromArgs(validProbeArgs, ignoreUnknownArgs: true))
                {
                    Require(probe.AllowWrite && probe.GameProcessId == Environment.ProcessId &&
                        probe.RemainingBudget > TimeSpan.Zero && probe.UnrecognizedArgs.SequenceEqual(["--custom-flag"]) &&
                        probe.Snapshot.BridgeInstanceId == "mock-sdk-instance",
                        "SessionProbeContext.FromArgs validates PID, deadline, client, and SDK");
                }

                bool missingAllowWriteRejected = false;
                try
                {
                    _ = SessionProbeContext.FromArgs(
                        ["--session-run-dir", snapshotDir, "--bridge-root", sessionBridgeRoot, "--game-pid", Environment.ProcessId.ToString(), "--artifacts-dir", probeArtifactsDir],
                        requireAllowWrite: true);
                }
                catch (InvalidOperationException) { missingAllowWriteRejected = true; }
                Require(missingAllowWriteRejected, "SessionProbeContext.FromArgs enforces requireAllowWrite");

                bool pidMismatchRejected = false;
                try
                {
                    _ = SessionProbeContext.FromArgs(
                        ["--session-run-dir", snapshotDir, "--bridge-root", sessionBridgeRoot, "--game-pid", (Environment.ProcessId + 99999).ToString(), "--artifacts-dir", probeArtifactsDir]);
                }
                catch (InvalidOperationException) { pidMismatchRejected = true; }
                Require(pidMismatchRejected, "SessionProbeContext.FromArgs rejects mismatched game PID");

                SessionSnapshot liveTypedStatus = AutomationSessionManager.GetStatusTypedAsync(scopeRunDir, sessionBridgeRoot, TimeSpan.FromSeconds(10))
                    .GetAwaiter().GetResult().RequireData();
                Require(liveTypedStatus.State == "handed-off" && liveTypedStatus.BridgeInstanceId == "mock-sdk-instance",
                    "AutomationSessionManager.GetStatusTypedAsync parses live status envelope");
                Require(sessionScope.TryReadSnapshot()?.State == "handed-off",
                    "AutomationSessionScope.TryReadSnapshot exposes typed session snapshot");

                // 13. Direct test-save boot policy and opt-in launch guardrails
                Require(!DirectTestSaveBootPolicy.IsRequested(null) &&
                    !DirectTestSaveBootPolicy.IsRequested(Array.Empty<string>()) &&
                    !DirectTestSaveBootPolicy.IsRequested(["shapez 2.exe", "--some-other-arg"]) &&
                    DirectTestSaveBootPolicy.IsRequested(["shapez 2.exe", "--spz2-direct-load-test-save"]) &&
                    DirectTestSaveBootPolicy.IsRequested(["  --SPZ2-DIRECT-LOAD-TEST-SAVE  "]),
                    "DirectTestSaveBootPolicy.IsRequested only enables on explicit flag");
                Require(!DirectTestSaveBootPolicy.IsVersionSupported(1129, 1130) &&
                    DirectTestSaveBootPolicy.IsVersionSupported(1130, 1130) &&
                    DirectTestSaveBootPolicy.IsVersionSupported(1200, 1130),
                    "DirectTestSaveBootPolicy.IsVersionSupported enforces minimum version boundary");

                string sampleSavePath = @"C:\Users\Test User\AppData\LocalLow\tobspr Games\shapez 2\savegames\11111111-2222-3333-4444-555555555555\backup-v1200.spz2";
                string formattedLog = DirectTestSaveBootPolicy.FormatStartingLog(
                    "Automation Test Save",
                    "11111111-2222-3333-4444-555555555555",
                    42,
                    sampleSavePath);
                Require(DirectTestSaveBootPolicy.TryParseStartingLog(formattedLog, out string parsedSaveName, out string parsedSaveUid, out string parsedSavePath) &&
                    parsedSaveName == "Automation Test Save" &&
                    parsedSaveUid == "11111111-2222-3333-4444-555555555555" &&
                    parsedSavePath == sampleSavePath,
                    "DirectTestSaveBootPolicy round-trips starting log including spaces in save name and path");

                string[] unchangedArgs = GameLaunchArguments.WithDirectLoadTestSave(["--foo"], skipMainMenu: false);
                Require(unchangedArgs.SequenceEqual(["--foo"]),
                    "GameLaunchArguments.WithDirectLoadTestSave leaves args unchanged when skipMainMenu is false");
                string[] appendedArgs = GameLaunchArguments.WithDirectLoadTestSave(["--foo"], skipMainMenu: true);
                Require(appendedArgs.SequenceEqual(["--foo", GameLaunchArguments.DirectLoadTestSaveFlag]),
                    "GameLaunchArguments.WithDirectLoadTestSave appends direct-load flag when missing");
                string[] deduplicatedArgs = GameLaunchArguments.WithDirectLoadTestSave(["--foo", "--SPZ2-DIRECT-LOAD-TEST-SAVE"], skipMainMenu: true);
                Require(deduplicatedArgs.Length == 2,
                    "GameLaunchArguments.WithDirectLoadTestSave does not duplicate an existing flag");

                if (!string.IsNullOrWhiteSpace(repoRoot))
                {
                    BridgeResponse skipWithoutLaunch = AutomationSessionManager.Prepare(
                        Path.Combine(tempRoot, "skip-without-launch"),
                        sessionBridgeRoot,
                        new SessionPrepareOptions(Launch: false, AllowWrite: true, SkipMainMenu: true),
                        repoRoot: repoRoot);
                    Require(!skipWithoutLaunch.Ok && skipWithoutLaunch.Message.Contains("--skip-main-menu applies only to --launch", StringComparison.Ordinal),
                        "AutomationSessionManager.Prepare rejects SkipMainMenu without Launch");

                    BridgeResponse skipWithForeground = AutomationSessionManager.Prepare(
                        Path.Combine(tempRoot, "skip-foreground"),
                        sessionBridgeRoot,
                        new SessionPrepareOptions(Launch: true, AllowWrite: true, LaunchMode: "Foreground", SkipMainMenu: true),
                        repoRoot: repoRoot);
                    Require(!skipWithForeground.Ok && skipWithForeground.Message.Contains("Background launch", StringComparison.Ordinal),
                        "AutomationSessionManager.Prepare rejects SkipMainMenu in Foreground mode");
                }
            }
            finally
            {
                pumpCts.Cancel();
                try { pump.GetAwaiter().GetResult(); } catch (OperationCanceledException) { }
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }

        Console.WriteLine($"PASS client SDK fixtures: {assertions} assertions");
        return 0;

        static async Task awaitUsingGraphicsException(Shapez2AutomationSdk sdk)
        {
            await using var scope = await sdk.Graphics.EnterMinimalScopeAsync();
            throw new InvalidOperationException("boom");
        }
    }

    private static JsonObject OkEnvelope(string op, JsonObject data) => new()
    {
        ["protocolVersion"] = 1,
        ["id"] = "fake-" + op + "-" + Guid.NewGuid().ToString("N")[..8],
        ["op"] = op,
        ["ok"] = true,
        ["errorCode"] = string.Empty,
        ["message"] = "ok",
        ["data"] = data,
    };

    private static void RunMockSessionBridgePump(string bridgeRoot, CancellationToken ct)
    {
        string inbox = Path.Combine(bridgeRoot, "inbox");
        string outbox = Path.Combine(bridgeRoot, "outbox");
        string processed = Path.Combine(bridgeRoot, "processed");
        Directory.CreateDirectory(processed);
        int pid = Environment.ProcessId;
        while (!ct.IsCancellationRequested)
        {
            foreach (string file in Directory.GetFiles(inbox, "*.cmd"))
            {
                var fields = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (string line in File.ReadAllLines(file))
                {
                    int sep = line.IndexOf('=');
                    if (sep > 0) fields[line[..sep]] = line[(sep + 1)..];
                }
                string id = fields.GetValueOrDefault("id", Path.GetFileNameWithoutExtension(file));
                string op = fields.GetValueOrDefault("op", "");
                JsonObject data = op switch
                {
                    "status" => new JsonObject
                    {
                        ["phase"] = "target-session-ready",
                        ["bridgeProcessId"] = pid,
                        ["bridgeInstanceId"] = "mock-sdk-instance",
                        ["savegameInternalUuid"] = "mock-save-uuid",
                        ["targetTestSaveLoaded"] = true,
                        ["writeCommandsAllowed"] = true,
                    },
                    "capabilities" => new JsonObject
                    {
                        ["protocolVersion"] = 1,
                        ["commands"] = new JsonArray(
                            new JsonObject { ["op"] = "ping", ["requiresWrite"] = false, ["destructive"] = false, ["parameters"] = new JsonArray() },
                            new JsonObject { ["op"] = "status", ["requiresWrite"] = false, ["destructive"] = false, ["parameters"] = new JsonArray() },
                            new JsonObject { ["op"] = "copy_selection", ["requiresWrite"] = true, ["destructive"] = false, ["parameters"] = new JsonArray("allowWrite") },
                            new JsonObject { ["op"] = "create_fixture_batch", ["requiresWrite"] = true, ["destructive"] = true, ["parameters"] = new JsonArray("fixturesJson", "dryRun", "confirmCreate", "completionTimeoutMs", "allowWrite") },
                            new JsonObject { ["op"] = "fixture_batch_status", ["requiresWrite"] = false, ["destructive"] = false, ["parameters"] = new JsonArray("operationId") },
                            new JsonObject { ["op"] = "delete_islands", ["requiresWrite"] = true, ["destructive"] = true, ["parameters"] = new JsonArray("islandIds", "dryRun", "planToken", "expectedCount", "expectedFingerprint", "expectedBridgeInstanceId", "expectedSavegameUuid", "confirmDelete", "completionTimeoutMs", "allowWrite") },
                            new JsonObject { ["op"] = "island_operation_status", ["requiresWrite"] = false, ["destructive"] = false, ["parameters"] = new JsonArray("planToken") }),
                    },
                    "create_fixture_batch" => new JsonObject
                    {
                        ["state"] = "pending",
                        ["operationId"] = "mock-fb-1",
                    },
                    "fixture_batch_status" => new JsonObject
                    {
                        ["state"] = "succeeded",
                        ["operationId"] = "mock-fb-1",
                        ["createdIslandIds"] = new JsonArray(777u),
                    },
                    "delete_islands" => fields.GetValueOrDefault("dryRun") == "true"
                        ? new JsonObject
                        {
                            ["state"] = "ready",
                            ["planToken"] = "mock-pt-1",
                            ["expectedFingerprint"] = "fp",
                            ["bridgeInstanceId"] = "mock-sdk-instance",
                            ["savegameInternalUuid"] = "mock-save-uuid",
                        }
                        : new JsonObject
                        {
                            ["state"] = "pending",
                            ["planToken"] = "mock-pt-1",
                        },
                    "island_operation_status" => new JsonObject
                    {
                        ["state"] = "succeeded",
                        ["planToken"] = "mock-pt-1",
                    },
                    _ => new JsonObject(),
                };
                var response = new JsonObject
                {
                    ["protocolVersion"] = 1,
                    ["id"] = id,
                    ["op"] = op,
                    ["ok"] = true,
                    ["errorCode"] = string.Empty,
                    ["message"] = op == "ping" ? "pong" : "ok",
                    ["data"] = data,
                };
                AtomicFilePublication.WriteTextAtomic(Path.Combine(outbox, id + ".json"), response.ToJsonString());
                File.Move(file, Path.Combine(processed, id + ".cmd"), overwrite: true);
            }
            Thread.Sleep(15);
        }
    }

    private sealed class RecordingSender : IBridgeCommandSender
    {
        private readonly Queue<JsonObject> queuedResponses = new();
        public string LastOperation { get; private set; } = string.Empty;
        public Dictionary<string, string> LastValues { get; private set; } = new(StringComparer.Ordinal);
        public List<string> DispatchedOperations { get; } = new();

        public void EnqueueResponse(JsonObject response) => queuedResponses.Enqueue(response);

        public Task<JsonObject> SendAsync(string operation, IReadOnlyDictionary<string, string>? values = null, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        {
            LastOperation = operation;
            LastValues = values == null ? new(StringComparer.Ordinal) : new(values, StringComparer.Ordinal);
            DispatchedOperations.Add(operation);
            if (queuedResponses.Count > 0)
            {
                return Task.FromResult(queuedResponses.Dequeue());
            }
            return Task.FromResult(new JsonObject
            {
                ["protocolVersion"] = 1,
                ["id"] = "fake-" + operation,
                ["op"] = operation,
                ["ok"] = true,
                ["errorCode"] = string.Empty,
                ["message"] = "ok",
                ["data"] = new JsonObject(),
            });
        }
    }
}
