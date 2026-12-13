using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private delegate string SessionCommandHandler(
        GameSessionOrchestrator session,
        string id,
        string op,
        IReadOnlyDictionary<string, string> command,
        string commandPath);

    private delegate string MenuCommandHandler(
        MainMenuOrchestrator menu,
        string id,
        string op,
        IReadOnlyDictionary<string, string> command);

    private static readonly CommandDescriptor[] CommandRegistry =
    {
        new CommandDescriptor("screen_hit_probe", "screen-hit-probe", "session", false, false, "Read-only selectable-island hit probe for a screen coordinate.", "x", "y", "mustBeSelectable"),
        new CommandDescriptor("capabilities", "capabilities", "meta", false, false, "List commands, phases, and parameters supported by the automation bridge."),
        new CommandDescriptor("doctor", "doctor", "meta", false, false, "Return compact diagnostics, write-gate status, and recommended next step."),
        new CommandDescriptor("latest_failure", "latest-failure", "meta", false, false, "Return recent failed responses from outbox.", "limit"),
        new CommandDescriptor("cleanup_bridge_files", "cleanup-bridge-files", "meta", false, false, "Clean up old outbox and processed bridge files.", "maxAgeHours", "confirmCleanup"),
        new CommandDescriptor("ping", "ping", "session", false, false, "Check bridge responsiveness during the session phase."),
        new CommandDescriptor("status", "status", "session", false, false, "Read the current game session state."),
        new CommandDescriptor("runtime_conditions_snapshot", "runtime-conditions-snapshot", "session", false, false, "Read-only sample of focus, native window state, frame/time counters and effective graphics limits.", "policy"),
        new CommandDescriptor("feature_services", "feature-services", "meta", false, false, "Discover optional registered Mod-owned action and logical I/O services."),
        new CommandDescriptor("feature_action", "feature-action", "target-session", true, true, "Delegate an explicitly confirmed action to its owning Mod; preserve the returned operation ID.", "serviceId", "expectedServiceInstanceId", "action", "islandIds", "dryRun", "allowWrite", "confirmAction"),
        new CommandDescriptor("feature_operation_status", "feature-operation-status", "session", false, false, "Read the owning Mod's original operation state without repeating its action.", "serviceId", "expectedServiceInstanceId", "operationId"),
        new CommandDescriptor("feature_io_snapshot", "feature-io-snapshot", "session", false, false, "Read a Mod's authoritative logical-to-physical virtual port mapping.", "serviceId", "expectedServiceInstanceId", "islandIds"),
        new CommandDescriptor("list_islands", "list-islands", "session", false, false, "List platform summaries on the current map.", "limit", "offset"),
        new CommandDescriptor("island_origin_lookup", "island-origin-lookup", "session", false, false, "Query up to eight platforms by exact chunk origin with uniqueness counts.", "origins"),
        new CommandDescriptor("port_flow_snapshot", "port-flow-snapshot", "session", false, false, "Sample platform boundary item and fluid ports.", "islandId", "includeInternalFluidPorts"),
        new CommandDescriptor("platform_equivalence_snapshot", "platform-equivalence-snapshot", "session", false, false, "Generate an equivalence sampling summary across multiple platforms.", "ids", "labels", "includeInternalFluidPorts"),
        new CommandDescriptor("port_flow_observation", "port-flow-observation", "target-session", true, false, "Start, inspect or stop a bounded passive native item-port observer.", "action", "token", "islandIds", "durationMs", "allowWrite"),
        new CommandDescriptor("graphics_settings_snapshot", "graphics-settings-snapshot", "session", false, false, "Read native quality values, allowed values, actual consumers and an exact session restore token.", "capture"),
        new CommandDescriptor("graphics_settings_minimal", "graphics-settings-minimal", "target-session", true, false, "Apply native minimal preset and verify quality and preserved display/speed state.", "snapshotToken", "allowWrite"),
        new CommandDescriptor("graphics_settings_set", "graphics-settings-set", "target-session", true, false, "Set one whitelisted quality option through its native setter and verify actual state.", "snapshotToken", "optionId", "value", "allowWrite"),
        new CommandDescriptor("graphics_settings_restore", "graphics-settings-restore", "target-session", true, false, "Restore exact native quality snapshot and verify every consumer.", "snapshotToken", "allowWrite"),
        new CommandDescriptor("ui_snapshot", "ui-snapshot", "session", false, false, "Read visible elements from the Unity UI hierarchy.", "limit", "filter", "includeInactive"),
        new CommandDescriptor("ui_button_status", "ui-button-status", "session", false, false, "Inspect a native button by exact path and optional instance ID, or legacy text.", "text", "buttonPath", "expectedInstanceId"),
        new CommandDescriptor("viewport_snapshot", "viewport-snapshot", "session", false, false, "Read current camera viewport state for restoring focus after tests."),
        new CommandDescriptor("player_action_history_snapshot", "player-action-history-snapshot", "session", false, false, "Read native undo/redo stack counts without changing player history."),
        new CommandDescriptor("placement_observation_start", "placement-observation-start", "target-session", true, false, "Attach a bounded, pass-through observer to native placement events for the current fixed test save.", "allowWrite"),
        new CommandDescriptor("placement_observation_read", "placement-observation-read", "session", false, false, "Read the current native placement event observer snapshot."),
        new CommandDescriptor("placement_observation_stop", "placement-observation-stop", "target-session", true, false, "Detach every native placement observer callback and return its final snapshot.", "allowWrite"),
        new CommandDescriptor("focus_island", "focus-island", "session", false, false, "Focus the camera on the specified platform.", "islandId", "viewPreset", "zoom", "nativeZoom", "angle", "rotationDegrees"),
        new CommandDescriptor("focus_position", "focus-position", "session", false, false, "Focus the camera on the specified world position.", "x", "y", "z", "zoom", "angle", "rotationDegrees"),
        new CommandDescriptor("focus_chunk", "focus-chunk", "session", false, false, "Focus the camera on the specified global chunk center.", "x", "y", "z", "zoom", "angle", "rotationDegrees"),
        new CommandDescriptor("capture_screenshot", "capture-screenshot", "session", false, false, "Request a Unity screenshot to a file.", "path", "superSize"),
        new CommandDescriptor("focus_island_screenshot", "focus-island-screenshot", "session", false, false, "Focus a platform and capture a screenshot.", "islandId", "path", "viewPreset", "zoom", "nativeZoom", "angle", "rotationDegrees", "superSize"),
        new CommandDescriptor("definition_status", "definition-status", "session", false, false, "List platform definitions registered in the current game.", "filter", "limit"),
        new CommandDescriptor("building_definition_status", "building-definition-status", "session", false, false, "Query registered building definitions.", "filter", "limit"),
        new CommandDescriptor("building_runtime_snapshot", "building-runtime-snapshot", "session", false, false, "Read placed building configuration, connector mapping, native lanes and current lane state without attaching hooks.", "definitionFilter", "islandId", "limit"),
        new CommandDescriptor("building_configuration", "building-configuration", "session", false, false, "Inspect an existing building's editable native configuration and allowed values.", "buildingId"),
        new CommandDescriptor("building_io_snapshot", "observe-io", "session", false, false, "Read stable native item endpoint identities, geometry, lane state and exact connection observations for an island group.", "islandIds", "limit"),
        new CommandDescriptor("blueprint_inspect", "blueprint-inspect", "session", false, false, "Inspect a blueprint using the native importer without starting a preview.", "path", "code"),
        new CommandDescriptor("blueprint_export", "blueprint-export", "session", false, false, "Export an exact island group using the native exporter without preview or clipboard changes.", "islandIds"),
        new CommandDescriptor("island_resource_status", "island-resource-status", "session", false, false, "Inspect exact present and missing island IDs for idempotent resource recovery.", "islandIds"),
        new CommandDescriptor("blueprint_start_preview", "blueprint-start-preview", "target-session", true, false, "Start an explicitly requested imported blueprint through the native starter; placement requires a separate confirmation.", "path", "code", "allowWrite"),
        new CommandDescriptor("layout_apply", "layout-apply", "target-session", true, true, "Validate/apply a multi-building plan in one native undoable action, returning client ID mappings.", "planJson", "dryRun", "allowWrite", "confirmEdit"),
#if BRIDGE_FIXTURE_EXTENSIONS
        new CommandDescriptor("generator_quota", "generator-quota", "target-session", true, false, "Test-build-only behavior extension: cumulative generation quota; not a native game capability.", "buildingId", "action", "quantity", "unit", "dryRun", "allowWrite"),
        new CommandDescriptor("generator_quota_probe", "generator-quota-probe", "target-session", true, true, "Destructive acceptance on three explicitly owned disposable fixture sources: real quota dispatch, detours, accounting and lifecycle; restores boundary receivers and releases hooks.", "itemBuildingId", "secondItemBuildingId", "fluidBuildingId", "allowWrite", "confirmProbe"),
#endif
        new CommandDescriptor("building_acceptance_scope", "building-acceptance-scope", "target-session", true, true, "Create/dispose an explicit GameInternal fixture actor with separate native undo history, restricted to confirmed empty disposable islands.", "action", "islandIds", "acceptanceToken", "allowWrite", "confirmProbe"),
        new CommandDescriptor("edit_building", "edit-building", "target-session", true, true, "Add, move, rotate, replace or delete a building in an existing island through a checked native undoable action.", "action", "buildingId", "expectedEditToken", "islandId", "definition", "x", "y", "z", "rotation", "dryRun", "allowWrite", "confirmEdit"),
        new CommandDescriptor("set_building_configuration", "set-building-configuration", "target-session", true, false, "Edit an existing building using its native side-panel configuration setter; dryRun only validates.", "buildingId", "property", "valueJson", "expectedValueJson", "dryRun", "allowWrite"),
        new CommandDescriptor("coordinate_overlay", "coordinate-overlay", "session", false, false, "Control the read-only platform chunk coordinate overlay.", "enabled", "maxLabels"),
        new CommandDescriptor("menu_status", "menu-status", "menu", false, false, "Read main menu and savegame list status."),
        new CommandDescriptor("open_test_save", "open-test-save", "menu", true, false, "Open the configured fixed test save.", "allowWrite"),
        new CommandDescriptor("select_island", "select-island", "target-session", true, false, "Select a single platform via the game HUD mass-selection controller.", "islandId", "allowWrite"),
        new CommandDescriptor("select_islands", "select-islands", "target-session", true, false, "Select an exact set of platforms via the HUD mass-selection controller.", "islandIds", "allowWrite"),
        new CommandDescriptor("island_batch_snapshot", "island-batch-snapshot", "session", false, false, "Read an exact island group with explicit coordinate space, native layout hash and session identity.", "islandIds", "coordinateSpace"),
        new CommandDescriptor("delete_islands", "delete-islands", "target-session", true, true, "Preflight or dispatch one native mass-delete action for an explicitly confirmed exact selection; query island-operation-status for completion.", "islandIds", "dryRun", "planToken", "expectedCount", "expectedFingerprint", "expectedBridgeInstanceId", "expectedSavegameUuid", "confirmDelete", "completionTimeoutMs", "allowWrite"),
        new CommandDescriptor("island_operation_status", "island-operation-status", "session", false, false, "Observe a batch operation terminal state, exact target removal, retained layout and one-action undo history.", "planToken"),
        new CommandDescriptor("create_fixture_batch", "create-fixture-batch", "target-session", true, true, "Preflight all fixture definitions/configurations, then create an explicit batch; partial resources are retained in the response. Query fixture-batch-status for readiness.", "fixturesJson", "dryRun", "confirmCreate", "completionTimeoutMs", "allowWrite"),
        new CommandDescriptor("fixture_batch_status", "fixture-batch-status", "session", false, false, "Observe exact created fixture IDs, building transforms and supported configurations; never treats scheduling as readiness.", "operationId"),
        new CommandDescriptor("ui_buttons", "ui-buttons", "session", false, false, "List native buttons including icon-only buttons with exact hierarchy paths and instance IDs.", "filter", "includeInactive", "limit"),
        new CommandDescriptor("click_ui_button", "click-ui-button", "target-session", true, false, "Invoke a native button by exact path and optional instance ID, or legacy text.", "text", "buttonPath", "expectedInstanceId", "allowWrite"),
        new CommandDescriptor("copy_selection", "copy-selection", "target-session", true, false, "Copy selected platforms using the native event into a session token without accessing the system clipboard; starts a preview.", "allowWrite"),
        new CommandDescriptor("paste_selection", "paste-selection", "target-session", true, false, "Start native platform blueprint preview from a session token without accessing the system clipboard.", "blueprintToken", "allowWrite"),
        new CommandDescriptor("confirm_blueprint_placement_at_coordinate", "confirm-blueprint-placement-at-coordinate", "target-session", true, false, "Experimental game-controller confirmation of the active native island blueprint at an explicit chunk coordinate.", "x", "y", "z", "rotation", "allowWrite"),
        new CommandDescriptor("save_game", "save-game", "target-session", true, false, "Trigger saving the active test save.", "allowWrite"),
        new CommandDescriptor("stop_blueprint", "stop-blueprint", "target-session", true, false, "Stop the active blueprint placement preview.", "allowWrite"),
        new CommandDescriptor("start_island_blueprint_preview", "start-island-blueprint-preview", "target-session", true, false, "Start an official blueprint preview copied from the specified platform.", "islandId", "allowWrite"),
        new CommandDescriptor("start_blueprint_file_preview", "start-blueprint-file-preview", "target-session", true, false, "Load a .spz2bp file and start an official blueprint preview.", "path", "allowWrite"),
        new CommandDescriptor("place_fixture_island", "place-fixture-island", "target-session", true, true, "Create a fixture platform and place buildings; dryRun=true only preflights. ItemProducer supports building{n}ResourceItemCode.", "platformDefinition", "x", "y", "z", "rotation", "buildingCount", "buildingResourceItemCode", "allowWrite", "dryRun"),
        new CommandDescriptor("delete_island", "delete-island", "target-session", true, true, "Delete the currently selected single specified platform via the game HUD delete event.", "islandId", "allowWrite"),
        new CommandDescriptor("notch_port_pair_probe", "notch-port-pair-probe", "session", false, false, "Run the native notch processor and report the synchronized port pair.", "buildingId"),
        new CommandDescriptor("delete_building_action", "delete-building-action", "target-session", true, true, "Delete one building through the same ActionModifyBuildings path used by the HUD; requires explicit confirmDeleteBuilding=true.", "buildingId", "allowWrite", "confirmDeleteBuilding"),
        new CommandDescriptor("set_research_level_fixture", "set-research-level-fixture", "target-session", true, true, "Fixed-test-save fixture: set an existing unlocked linear research level via the native debug/research event; does not spend points or save.", "researchId", "level", "allowWrite", "confirmResearchFixture"),
        new CommandDescriptor("undo_player_action", "undo-player-action", "target-session", true, false, "Undo the most recent player action.", "allowWrite"),
    };

    private readonly Dictionary<string, SessionCommandHandler> sessionCommandRoutes =
        new Dictionary<string, SessionCommandHandler>(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, MenuCommandHandler> menuCommandRoutes =
        new Dictionary<string, MenuCommandHandler>(StringComparer.OrdinalIgnoreCase);

    private void InitializeCommandRoutes()
    {
        RegisterMetaCommands();
        RegisterMenuCommands();
        RegisterViewportAndUiCommands();
        RegisterMapAndSelectionCommands();
        RegisterBlueprintAndFixtureCommands();
        RegisterBuildingCommands();
        RegisterGraphicsCommands();
        RegisterFeatureServiceCommands();
        RegisterDiagnosticCommands();
    }

    private void RegisterSessionRoute(string op, SessionCommandHandler handler, string alias = null)
    {
        sessionCommandRoutes[op] = handler;
        if (!string.IsNullOrEmpty(alias))
            sessionCommandRoutes[alias] = handler;
    }

    private void RegisterSessionWriteRoute(string op, SessionCommandHandler handler, string alias = null)
    {
        SessionCommandHandler guarded = (session, id, commandOp, command, commandPath) =>
        {
            RequireWriteAllowed(session, command);
            return handler(session, id, commandOp, command, commandPath);
        };
        RegisterSessionRoute(op, guarded, alias);
    }

    private void RegisterMenuRoute(string op, MenuCommandHandler handler, string alias = null)
    {
        menuCommandRoutes[op] = handler;
        if (!string.IsNullOrEmpty(alias))
            menuCommandRoutes[alias] = handler;
    }

    private void RegisterMetaCommands()
    {
        RegisterSessionRoute("capabilities", (s, id, op, cmd, _) => BuildResponseJson(id, op, ok: true, message: "ok", dataJson: BuildCapabilitiesJson()));
        RegisterSessionRoute("doctor", (s, id, op, cmd, _) => BuildResponseJson(id, op, ok: true, message: "ok", dataJson: BuildSessionDoctorJson(s)));
        RegisterSessionRoute("latest_failure", (s, id, op, cmd, _) => BuildResponseJson(id, op, ok: true, message: "ok", dataJson: BuildLatestFailureJson(cmd)), "latest-failure");
        RegisterSessionRoute("cleanup_bridge_files", (s, id, op, cmd, _) => CleanupBridgeFiles(id, op, cmd), "cleanup-bridge-files");
        RegisterSessionRoute("ping", (s, id, op, cmd, _) => BuildResponseJson(id, op, ok: true, message: "pong", dataJson: "{}"));
        RegisterSessionRoute("status", (s, id, op, cmd, _) => BuildResponseJson(id, op, ok: true, message: "ok", dataJson: BuildStateJson(s)));
        RegisterSessionRoute("runtime_conditions_snapshot", (s, id, op, cmd, _) =>
            BuildResponseJson(id, op, ok: true, message: "read-only runtime condition sample", dataJson: BuildRuntimeConditionsJson(s, GetString(cmd, "policy", null))), "runtime-conditions-snapshot");
    }

    private void RegisterMenuCommands()
    {
        RegisterMenuRoute("capabilities", (m, id, op, cmd) => BuildResponseJson(id, op, ok: true, message: "ok", dataJson: BuildCapabilitiesJson()));
        RegisterMenuRoute("doctor", (m, id, op, cmd) => BuildResponseJson(id, op, ok: true, message: "ok", dataJson: BuildMainMenuDoctorJson(m)));
        RegisterMenuRoute("latest_failure", (m, id, op, cmd) => BuildResponseJson(id, op, ok: true, message: "ok", dataJson: BuildLatestFailureJson(cmd)), "latest-failure");
        RegisterMenuRoute("cleanup_bridge_files", (m, id, op, cmd) => CleanupBridgeFiles(id, op, cmd), "cleanup-bridge-files");
        RegisterMenuRoute("menu_status", (m, id, op, cmd) => BuildResponseJson(id, op, ok: true, message: "ok", dataJson: BuildMainMenuJson(m)));
        RegisterMenuRoute("open_test_save", (m, id, op, cmd) =>
        {
            RequireCommandWriteAllowed(cmd);
            return OpenTestSave(m, id, op);
        });
    }

    private void RegisterViewportAndUiCommands()
    {
        RegisterSessionRoute("ui_snapshot", (s, id, op, cmd, _) => BuildResponseJson(id, op, ok: true, message: "ok", dataJson: BuildUiSnapshotJson(cmd)));
        RegisterSessionRoute("ui_buttons", (s, id, op, cmd, _) => UiButtons(id, op, cmd));
        RegisterSessionRoute("ui_button_status", (s, id, op, cmd, _) => UiButtonStatus(id, op, cmd), "ui-button-status");
        RegisterSessionWriteRoute("click_ui_button", (s, id, op, cmd, _) => ClickUiButton(id, op, cmd));
        RegisterSessionRoute("screen_hit_probe", (s, id, op, cmd, _) => ScreenHitProbe(s, id, op, cmd), "screen-hit-probe");
        RegisterSessionRoute("viewport_snapshot", (s, id, op, cmd, _) => ViewportSnapshot(s, id, op), "viewport-snapshot");
        RegisterSessionRoute("focus_island", (s, id, op, cmd, _) => FocusIsland(s, id, op, cmd), "focus-island");
        RegisterSessionRoute("focus_position", (s, id, op, cmd, _) => FocusPosition(s, id, op, cmd), "focus-position");
        RegisterSessionRoute("focus_chunk", (s, id, op, cmd, _) => FocusChunk(s, id, op, cmd), "focus-chunk");
        RegisterSessionRoute("capture_screenshot", (s, id, op, cmd, _) => CaptureScreenshot(id, op, cmd), "capture-screenshot");
        RegisterSessionRoute("focus_island_screenshot", (s, id, op, cmd, _) => FocusIslandScreenshot(s, id, op, cmd), "focus-island-screenshot");
        RegisterSessionRoute("coordinate_overlay", (s, id, op, cmd, _) => CoordinateOverlay(id, op, cmd), "coordinate-overlay");
    }

    private void RegisterMapAndSelectionCommands()
    {
        RegisterSessionRoute("list_islands", (s, id, op, cmd, _) =>
            BuildResponseJson(id, op, ok: true, message: "ok", dataJson: BuildIslandsJson(s, GetInt(cmd, "limit", 80), GetInt(cmd, "offset", 0))));
        RegisterSessionRoute("island_origin_lookup", (s, id, op, cmd, _) => LookupIslandsByOrigin(s, id, op, cmd));
        RegisterSessionRoute("island_batch_snapshot", (s, id, op, cmd, _) => IslandBatchSnapshot(s, id, op, cmd));
        RegisterSessionRoute("island_resource_status", (s, id, op, cmd, _) => IslandResourceStatus(s, id, op, cmd));
        RegisterSessionRoute("delete_islands", (s, id, op, cmd, _) => DeleteIslands(s, id, op, cmd));
        RegisterSessionRoute("island_operation_status", (s, id, op, cmd, _) => IslandOperationStatus(s, id, op, cmd));
        RegisterSessionWriteRoute("select_island", (s, id, op, cmd, _) => SelectIsland(s, id, op, cmd));
        RegisterSessionWriteRoute("select_islands", (s, id, op, cmd, _) => SelectIslands(s, id, op, cmd), "select-islands");
        RegisterSessionWriteRoute("delete_island", (s, id, op, cmd, _) => DeleteIsland(s, id, op, cmd));
        RegisterSessionRoute("player_action_history_snapshot", (s, id, op, cmd, _) => PlayerActionHistorySnapshot(s, id, op), "player-action-history-snapshot");
        RegisterSessionWriteRoute("undo_player_action", (s, id, op, cmd, _) => UndoPlayerAction(s, id, op));
        RegisterSessionWriteRoute("save_game", (s, id, op, cmd, _) =>
        {
            RequireSession(s);
            bool saved = s.TrySaveCurrentSync();
            if (!saved) throw BridgeCommandFailures.NativeRefused("save game was rejected by the native session");
            return BuildResponseJson(id, op, ok: saved, message: saved ? "save game completed" : "save game was rejected", dataJson: "{\"completed\":" + (saved ? "true" : "false") + "}");
        });
    }

    private void RegisterBlueprintAndFixtureCommands()
    {
        RegisterSessionRoute("blueprint_inspect", (s, id, op, cmd, _) => InspectBlueprint(s, id, op, cmd));
        RegisterSessionRoute("blueprint_export", (s, id, op, cmd, _) => ExportBlueprint(s, id, op, cmd));
        RegisterSessionRoute("blueprint_start_preview", (s, id, op, cmd, _) => BlueprintStartPreview(s, id, op, cmd));
        RegisterSessionWriteRoute("start_island_blueprint_preview", (s, id, op, cmd, _) => StartIslandBlueprintPreview(s, id, op, cmd));
        RegisterSessionWriteRoute("start_blueprint_file_preview", (s, id, op, cmd, _) => StartBlueprintFilePreview(s, id, op, cmd));
        RegisterSessionWriteRoute("copy_selection", (s, id, op, cmd, _) => CopySelection(s, id, op), "copy-selection");
        RegisterSessionWriteRoute("paste_selection", (s, id, op, cmd, _) => PasteSelection(s, id, op, cmd), "paste-selection");
        RegisterSessionWriteRoute("confirm_blueprint_placement_at_coordinate", (s, id, op, cmd, _) => ConfirmBlueprintPlacementAtCoordinate(s, id, op, cmd), "confirm-blueprint-placement-at-coordinate");
        RegisterSessionWriteRoute("stop_blueprint", (s, id, op, cmd, _) =>
        {
            RequireSession(s);
            s.PlayerInteractionOrchestrator.BlueprintStarter.StopBlueprintPlacement();
            return BuildResponseJson(id, op, ok: true, message: "blueprint placement stopped", dataJson: "{}");
        });
        RegisterSessionRoute("place_fixture_island", (s, id, op, cmd, _) =>
        {
            if (!IsFixtureDryRun(cmd)) RequireWriteAllowed(s, cmd);
            return PlaceFixtureIsland(s, id, op, cmd);
        }, "place-fixture-island");
        RegisterSessionRoute("create_fixture_batch", (s, id, op, cmd, _) => CreateFixtureBatch(s, id, op, cmd));
        RegisterSessionRoute("fixture_batch_status", (s, id, op, cmd, _) => FixtureBatchStatus(s, id, op, cmd));
        RegisterSessionWriteRoute("placement_observation_start", (s, id, op, cmd, _) => StartPlacementObservation(s, id, op), "placement-observation-start");
        RegisterSessionRoute("placement_observation_read", (s, id, op, cmd, _) => ReadPlacementObservation(s, id, op), "placement-observation-read");
        RegisterSessionWriteRoute("placement_observation_stop", (s, id, op, cmd, _) => StopPlacementObservation(s, id, op), "placement-observation-stop");
    }

    private void RegisterBuildingCommands()
    {
        RegisterSessionRoute("definition_status", (s, id, op, cmd, _) => DefinitionStatus(s, id, op, cmd), "definition-status");
        RegisterSessionRoute("building_definition_status", (s, id, op, cmd, _) => BuildingDefinitionStatus(s, id, op, cmd), "building-definition-status");
        RegisterSessionRoute("building_configuration", (s, id, op, cmd, _) => BuildingConfiguration(s, id, op, cmd, false), "building-configuration");
        RegisterSessionRoute("set_building_configuration", (s, id, op, cmd, _) => BuildingConfiguration(s, id, op, cmd, true), "set-building-configuration");
        RegisterSessionRoute("edit_building", (s, id, op, cmd, _) => EditBuilding(s, id, op, cmd), "edit-building");
        RegisterSessionRoute("layout_apply", (s, id, op, cmd, _) => ApplyLayout(s, id, op, cmd));
        RegisterSessionWriteRoute("delete_building_action", (s, id, op, cmd, _) => DeleteBuildingAction(s, id, op, cmd));
        RegisterSessionWriteRoute("set_research_level_fixture", (s, id, op, cmd, _) => SetResearchLevelFixture(s, id, op, cmd));
        RegisterSessionRoute("building_acceptance_scope", (s, id, op, cmd, _) => ControlBuildingAcceptanceScope(s, id, op, cmd), "building-acceptance-scope");
        RegisterSessionRoute("generator_quota", (s, id, op, cmd, _) => GeneratorQuota(s, id, op, cmd), "generator-quota");
        RegisterSessionRoute("generator_quota_probe", (s, id, op, cmd, _) => QuotaAcceptance(s, id, op, cmd), "generator-quota-probe");
    }

    private void RegisterGraphicsCommands()
    {
        RegisterSessionRoute("graphics_settings_snapshot", (s, id, op, cmd, _) => GraphicsSettingsCommand(s, id, op, cmd));
        RegisterSessionRoute("graphics_settings_minimal", (s, id, op, cmd, _) => GraphicsSettingsCommand(s, id, op, cmd));
        RegisterSessionRoute("graphics_settings_set", (s, id, op, cmd, _) => GraphicsSettingsCommand(s, id, op, cmd));
        RegisterSessionRoute("graphics_settings_restore", (s, id, op, cmd, _) => GraphicsSettingsCommand(s, id, op, cmd));
    }

    private void RegisterFeatureServiceCommands()
    {
        RegisterSessionRoute("feature_services", (s, id, op, cmd, _) => FeatureServices(s, id, op, cmd));
        RegisterSessionRoute("feature_action", (s, id, op, cmd, _) => FeatureServices(s, id, op, cmd));
        RegisterSessionRoute("feature_operation_status", (s, id, op, cmd, _) => FeatureServices(s, id, op, cmd));
        RegisterSessionRoute("feature_io_snapshot", (s, id, op, cmd, _) => FeatureServices(s, id, op, cmd));
    }

    private void RegisterDiagnosticCommands()
    {
        RegisterSessionRoute("building_runtime_snapshot", (s, id, op, cmd, _) => BuildingRuntimeSnapshot(s, id, op, cmd), "building-runtime-snapshot");
        RegisterSessionRoute("building_io_snapshot", (s, id, op, cmd, _) => BuildingIoSnapshot(s, id, op, cmd));
        RegisterSessionRoute("port_flow_snapshot", (s, id, op, cmd, _) => BuildResponseJson(id, op, ok: true, message: "ok", dataJson: BuildPortFlowSnapshotJson(s, cmd)));
        RegisterSessionRoute("notch_port_pair_probe", (s, id, op, cmd, _) => NotchPortPairProbe(s, id, op, cmd));
        RegisterSessionRoute("platform_equivalence_snapshot", (s, id, op, cmd, _) =>
            BuildResponseJson(id, op, ok: true, message: "ok", dataJson: BuildPlatformEquivalenceSnapshotJson(s, cmd)), "platform-equivalence-snapshot");
        RegisterSessionRoute("port_flow_observation", (s, id, op, cmd, _) => PortFlowObservationCommand(s, id, op, cmd), "port-flow-observation");
    }

    private string ExecuteCommand(
        GameSessionOrchestrator session,
        string id,
        string op,
        IReadOnlyDictionary<string, string> command,
        string commandPath)
    {
        string normalized = op.ToLowerInvariant();
        session = ResolveBuildingAcceptanceSession(session, normalized, command);
        ValidateSessionBinding(session, command);
        if (!sessionCommandRoutes.TryGetValue(normalized, out SessionCommandHandler handler))
            throw BridgeCommandFailures.UnknownOperation(op);
        return handler(session, id, op, command, commandPath);
    }

    private string ExecuteMenuCommand(
        MainMenuOrchestrator menu,
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        string normalized = op.ToLowerInvariant();
        if (!menuCommandRoutes.TryGetValue(normalized, out MenuCommandHandler handler))
            throw BridgeCommandFailures.UnknownOperation(op);
        return handler(menu, id, op, command);
    }

    private static void ValidateCommandParameters(string op, IReadOnlyDictionary<string, string> command)
    {
        CommandDescriptor descriptor = CommandRegistry.FirstOrDefault(item =>
            string.Equals(item.Op, op, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(item.Cli, op, StringComparison.OrdinalIgnoreCase));
        if (descriptor == null) return;
        var allowed = new HashSet<string>(descriptor.Parameters, StringComparer.Ordinal);
        allowed.Add("id");
        allowed.Add("op");
        allowed.Add("issuedUnixMs");
        allowed.Add("expectedBridgeProcessId");
        allowed.Add("expectedBridgeInstanceId");
        allowed.Add("expectedSavegameUuid");
        allowed.Add("acceptanceToken");
        foreach (string key in command.Keys)
            if (!allowed.Contains(key) && !IsIndexedFixtureBuildingParameter(op, key)) throw BridgeCommandFailures.InvalidParameter("unexpected parameter: " + key);
        foreach (string key in new[] { "islandId", "buildingId" })
        {
            if (!command.TryGetValue(key, out string value)) continue;
            if (!uint.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint entityId) ||
                (key == "buildingId" && entityId > int.MaxValue))
                throw BridgeCommandFailures.InvalidParameter(key + " must be a valid native entity ID");
        }
    }

    private static bool IsIndexedFixtureBuildingParameter(string op, string key)
    {
        if (!string.Equals(op, "place_fixture_island", StringComparison.OrdinalIgnoreCase) ||
            key == null || !key.StartsWith("building", StringComparison.Ordinal)) return false;
        int suffixStart = "building".Length;
        int end = suffixStart;
        while (end < key.Length && key[end] >= '0' && key[end] <= '9') end++;
        if (end == suffixStart || !int.TryParse(key.Substring(suffixStart, end - suffixStart), NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index < 1 || index > 1000)
            return false;
        string suffix = key.Substring(end);
        return suffix == "Definition" || suffix == "X" || suffix == "Y" || suffix == "Z" || suffix == "Rotation" || suffix == "ResourceItemCode";
    }

    private static void RequireSession(GameSessionOrchestrator session)
    {
        if (session == null || !session.IsInitialized || session.LocalPlayer == null || session.MapModel == null)
        {
            throw BridgeCommandFailures.SessionUnavailable("game session is not ready");
        }
    }

    private static void RequireMainMenu(MainMenuOrchestrator menu)
    {
        if (menu == null || !menu.IsInitialized || menu.SaveGames == null)
        {
            throw new InvalidOperationException("main menu is not ready");
        }
    }

    private void RequireWriteAllowed(
        GameSessionOrchestrator session,
        IReadOnlyDictionary<string, string> command)
    {
        RequireCommandWriteAllowed(command);

        if (RequiredTestSaveName.Length == 0)
            throw BridgeCommandFailures.TestSaveProfileRequired($"test-save-profile-required: configure {Path.Combine(rootDirectory, TestSaveProfile.FileName)} before writes");

        if (!IsRequiredTestSession(session))
        {
            string currentName = session != null && session.Savegame != null ? session.Savegame.Name : string.Empty;
            throw BridgeCommandFailures.TargetTestSaveRequired(
                $"write command requires loaded savegame '{RequiredTestSaveName}', current='{currentName}'");
        }
    }

    private static void RequireCommandWriteAllowed(IReadOnlyDictionary<string, string> command)
    {
        if (!GetBool(command, "allowWrite", fallback: false))
        {
            throw BridgeCommandFailures.WriteNotAuthorized();
        }
    }

    private sealed class CommandDescriptor
    {
        public CommandDescriptor(
            string op,
            string cli,
            string phase,
            bool requiresWrite,
            bool destructive,
            string summary,
            params string[] parameters)
        {
            Op = op;
            Cli = cli;
            Phase = phase;
            RequiresWrite = requiresWrite;
            Destructive = destructive;
            Summary = summary;
            Parameters = parameters ?? Array.Empty<string>();
        }

        public string Op { get; }
        public string Cli { get; }
        public string Phase { get; }
        public bool RequiresWrite { get; }
        public bool Destructive { get; }
        public string Category => GetCategory(Op, Cli, Phase);
        public string Stability => GetStability(Op, Cli, Destructive);
        public string ControlPath => GetControlPath(Op, RequiresWrite);
        public string Summary { get; }
        public string[] Parameters { get; }

        public string ToJson()
        {
            var builder = new StringBuilder();
            builder.Append('{');
            AppendJsonProperty(builder, "op", Op, trailingComma: true);
            AppendJsonProperty(builder, "cli", Cli, trailingComma: true);
            AppendJsonProperty(builder, "phase", Phase, trailingComma: true);
            AppendJsonProperty(builder, "category", Category, trailingComma: true);
            AppendJsonProperty(builder, "stability", Stability, trailingComma: true);
            AppendJsonProperty(builder, "controlPath", ControlPath, trailingComma: true);
            AppendJsonProperty(builder, "requiresWrite", RequiresWrite, trailingComma: true);
            AppendJsonProperty(builder, "destructive", Destructive, trailingComma: true);
            AppendJsonProperty(builder, "summary", Summary, trailingComma: true);
            builder.Append("\"parameters\":[");
            AppendJoined(builder, Parameters.Select(Quote));
            builder.Append(']');
            builder.Append('}');
            return builder.ToString();
        }

        private static string GetCategory(string op, string cli, string phase)
        {
            string normalized = (op ?? string.Empty).ToLowerInvariant();
            string cliName = (cli ?? string.Empty).ToLowerInvariant();
            if (phase == "meta") return "meta";
            if (phase == "menu") return "menu";
            if (normalized.StartsWith("ui_", StringComparison.Ordinal) ||
                normalized.Contains("_ui_", StringComparison.Ordinal) ||
                cliName.StartsWith("ui-", StringComparison.Ordinal) ||
                cliName.Contains("-ui-", StringComparison.Ordinal) ||
                cliName.Contains("-button", StringComparison.Ordinal))
                return "ui";
            if (normalized.Contains("screenshot") || normalized.Contains("focus")) return "screenshot";
            if (normalized.Contains("fixture")) return "fixture";
            return "game-session";
        }

        private static string GetStability(string op, string cli, bool destructive)
        {
            if (string.Equals(op, "confirm_blueprint_placement_at_coordinate", StringComparison.Ordinal) ||
                string.Equals(op, "port_flow_observation", StringComparison.Ordinal) ||
                string.Equals(op, "place_fixture_island", StringComparison.Ordinal) ||
                string.Equals(op, "create_fixture_batch", StringComparison.Ordinal) ||
                string.Equals(op, "copy_selection", StringComparison.Ordinal) ||
                string.Equals(op, "paste_selection", StringComparison.Ordinal) ||
                string.Equals(op, "building_runtime_snapshot", StringComparison.Ordinal) ||
                string.Equals(op, "building_io_snapshot", StringComparison.Ordinal) ||
                string.Equals(op, "feature_services", StringComparison.Ordinal) ||
                string.Equals(op, "feature_operation_status", StringComparison.Ordinal) ||
                string.Equals(op, "feature_io_snapshot", StringComparison.Ordinal) ||
                string.Equals(op, "blueprint_inspect", StringComparison.Ordinal) ||
                string.Equals(op, "blueprint_export", StringComparison.Ordinal) ||
                string.Equals(op, "blueprint_start_preview", StringComparison.Ordinal) ||
                string.Equals(op, "building_configuration", StringComparison.Ordinal) ||
                string.Equals(op, "set_building_configuration", StringComparison.Ordinal) ||
                string.Equals(op, "edit_building", StringComparison.Ordinal) ||
                string.Equals(op, "generator_quota", StringComparison.Ordinal) ||
                string.Equals(op, "placement_observation_start", StringComparison.Ordinal) ||
                string.Equals(op, "placement_observation_read", StringComparison.Ordinal) ||
                string.Equals(op, "placement_observation_stop", StringComparison.Ordinal))
            {
                return "experimental";
            }
            return destructive ? "experimental" : "stable";
        }

        private static string GetControlPath(string op, bool requiresWrite)
        {
            string normalized = (op ?? string.Empty).ToLowerInvariant();
            if (!requiresWrite)
            {
                return "read-only";
            }

            switch (normalized)
            {
                case "port_flow_observation":
                case "feature_action":
                case "placement_observation_start":
                case "placement_observation_stop":
                    return "mod-service";

                case "copy_selection":
                case "paste_selection":
                case "click_ui_button":
                case "delete_island":
                case "delete_islands":
                    return "game-event";

                case "select_island":
                    return "game-controller";

                case "select_islands":
                    return "game-controller";

                case "confirm_blueprint_placement_at_coordinate":
                case "place_fixture_island":
                case "create_fixture_batch":
                    return "game-controller";

                case "generator_quota":
                case "generator_quota_probe":
                case "building_acceptance_scope":
                case "delete_building_action":
                case "set_research_level_fixture":
                    return "fixture-only";

                default:
                    return "game-controller";
            }
        }
    }
}
