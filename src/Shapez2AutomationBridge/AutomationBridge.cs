using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Game.Core.Simulation;
using UnityEngine;
using ILogger = Core.Logging.ILogger;

namespace Shapez2AutomationBridge;

/// <summary>
/// In-game microkernel runtime host for the Shapez 2 Automation SDK.
/// Owns lifecycle ticking, file-command transport polling, expiration, and delegates
/// command registration/execution to <c>Core/AutomationBridge.CommandRouter.cs</c> and <c>Modules/*</c>.
/// </summary>
internal sealed partial class AutomationBridge
{
    private const int ProtocolVersion = 1;
    private static readonly Ticks FluidObservationTicks = Ticks.FromMilliSeconds(250);

    private const string BridgeName = "Shapez2AutomationBridge";
    private const string AutomationDirectoryName = BridgeName;
    private const string InboxDirectoryName = "inbox";
    private const string OutboxDirectoryName = "outbox";
    private const string ProcessedDirectoryName = "processed";
    private const string StateFileName = "state.json";
    private readonly string RequiredTestSaveName;
    internal string RequiredTestSaveNameValue => RequiredTestSaveName;

    private readonly ILogger logger;
    private readonly string rootDirectory;
    private readonly string inboxDirectory;
    private readonly string outboxDirectory;
    private readonly string processedDirectory;
    private readonly string statePath;
    private readonly string bridgeInstanceId;
    private readonly long bridgeStartedUnixMs;
    private readonly int bridgeProcessId;
    private const int ViewportStabilizationFrameCount = 12;
    private PendingViewportApplication pendingViewportApplication;
    private readonly List<PendingScreenshotCapture> pendingScreenshotCaptures =
        new List<PendingScreenshotCapture>();
    private float commandPollAccumulator;
    private float menuCommandPollAccumulator;
    private float stateWriteAccumulator;
    private long lastMainMenuTickUnixMs;
    private bool startupLogged;
    private bool mainMenuStartupLogged;
    private readonly CoordinateBlueprintPlacementController coordinateBlueprintPlacementController;
    private readonly Action<GameSessionOrchestrator> synchronizeBuildingEdits;

    public AutomationBridge(ILogger logger)
        : this(logger, Path.Combine(Application.persistentDataPath, AutomationDirectoryName), NativeBuildingEditContract.FinalizeUpdate)
    {
    }

    // Explicit host boundary: the headless native-map host has no asynchronous
    // simulation jobs. Both hosts retain the same command pump, gates and actions.
    internal AutomationBridge(ILogger logger, string transportRoot, Action<GameSessionOrchestrator> synchronizeBuildingEdits)
    {
        this.logger = logger;
        this.synchronizeBuildingEdits = synchronizeBuildingEdits ?? throw new ArgumentNullException(nameof(synchronizeBuildingEdits));
        if (!Path.IsPathRooted(transportRoot)) throw new ArgumentException("absolute transport root required", nameof(transportRoot));
        coordinateBlueprintPlacementController = new CoordinateBlueprintPlacementController(logger);
        rootDirectory = transportRoot;
        RequiredTestSaveName = TestSaveProfile.Load(rootDirectory).Name;
        inboxDirectory = Path.Combine(rootDirectory, InboxDirectoryName);
        outboxDirectory = Path.Combine(rootDirectory, OutboxDirectoryName);
        processedDirectory = Path.Combine(rootDirectory, ProcessedDirectoryName);
        statePath = Path.Combine(rootDirectory, StateFileName);
        bridgeInstanceId = Guid.NewGuid().ToString("N");
        bridgeStartedUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        bridgeProcessId = Process.GetCurrentProcess().Id;
        InitializeCommandRoutes();
        try
        {
            EnsureDirectories();
            WriteTextAtomic(statePath, BuildStartupStateJson());
        }
        catch (Exception ex)
        {
            logger.Warning?.Log($"Shapez2AutomationBridge: initial_state_write_failed Error={ex.GetType().Name}: {ex.Message}");
        }
    }

    public void Tick(GameSessionOrchestrator session, float deltaTime)
    {
        try
        {
            EnsureDirectories();
            internalBlueprintBuffer.ObserveSession(session);
            ObserveBuildingAcceptanceSession(session);
            ObserveGeneratorQuotaSession(session);
            TickPortFlowObservation(session);
            placementEventObserver.Tick(session);
            ApplyPendingViewport(session);
            ProcessPendingScreenshotCaptures();
            coordinateBlueprintPlacementController.Tick(session, deltaTime);
            WriteCoordinateBlueprintPlacementCompletion(session);

            if (!startupLogged)
            {
                startupLogged = true;
                logger.Info?.Log($"Shapez2AutomationBridge: automation_bridge_started Root={rootDirectory}");
            }

            commandPollAccumulator += deltaTime;
            stateWriteAccumulator += deltaTime;

            if (stateWriteAccumulator >= 1.0f)
            {
                stateWriteAccumulator = 0;
                if (!WasMainMenuTickedRecently())
                {
                    WriteTextAtomic(statePath, BuildStateJson(session));
                }
            }

            if (commandPollAccumulator < 0.05f)
            {
                return;
            }

            commandPollAccumulator = 0;
            ProcessPendingCommands(session);
        }
        catch (Exception ex)
        {
            logger.Warning?.Log($"Shapez2AutomationBridge: automation_bridge_tick_failed Error={ex.GetType().Name}: {ex.Message}");
        }
    }

    public void Tick(MainMenuOrchestrator menu, float deltaTime)
    {
        internalBlueprintBuffer.Clear();
        try
        {
            ObserveBuildingAcceptanceSession(null);
            ObserveGeneratorQuotaSession(null);
            TickPortFlowObservation(null);
            EnsureDirectories();
            string placementObserverCleanup = placementEventObserver.EndSession("session-ended");
            if (placementObserverCleanup.Length > 0)
                logger.Warning?.Log($"Shapez2AutomationBridge: placement_observer_session_cleanup_failed Error={placementObserverCleanup}");
            lastMainMenuTickUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            if (!mainMenuStartupLogged)
            {
                mainMenuStartupLogged = true;
                logger.Info?.Log("Shapez2AutomationBridge: main_menu_bridge_started");
            }

            menuCommandPollAccumulator += deltaTime;
            stateWriteAccumulator += deltaTime;
            if (stateWriteAccumulator >= 1.0f)
            {
                stateWriteAccumulator = 0;
                WriteTextAtomic(statePath, BuildMainMenuStateJson(menu));
            }

            if (menuCommandPollAccumulator < 0.05f)
            {
                return;
            }

            menuCommandPollAccumulator = 0;
            ProcessPendingMenuCommands(menu);
        }
        catch (Exception ex)
        {
            logger.Warning?.Log($"Shapez2AutomationBridge: main_menu_bridge_tick_failed Error={ex.GetType().Name}: {ex.Message}");
        }
    }

    public void Dispose()
    {
        StopPortFlowObservation(portFlowObservation, "bridge-disposed");
        DisposeGeneratorQuotas();
        buildingAcceptanceScope?.Dispose(); buildingAcceptanceScope = null;
        internalBlueprintBuffer.Clear();
        string placementObserverCleanup = placementEventObserver.EndSession("bridge-disposed", retry: true);
        if (placementObserverCleanup.Length > 0)
            logger.Warning?.Log($"Shapez2AutomationBridge: placement_observer_dispose_cleanup_failed Error={placementObserverCleanup}");
        coordinateBlueprintPlacementController.Dispose();
        WriteCoordinateBlueprintPlacementCompletion(session: null);
    }

    private void EnsureDirectories()
    {
        Directory.CreateDirectory(rootDirectory);
        Directory.CreateDirectory(inboxDirectory);
        Directory.CreateDirectory(outboxDirectory);
        Directory.CreateDirectory(processedDirectory);
    }

    private void ProcessPendingCommands(GameSessionOrchestrator session)
    {
        foreach (string path in Directory.GetFiles(inboxDirectory, "*.cmd").OrderBy(value => value, StringComparer.Ordinal))
        {
            Dictionary<string, string> command;
            try
            {
                command = ReadCommandFile(path);
            }
            catch (FileNotFoundException)
            {
                CompleteMissingQueuedCommand(path, "session");
                continue;
            }

            string id = GetString(command, "id", Path.GetFileNameWithoutExtension(path));
            string op = GetString(command, "op", GetString(command, "command", "status")).Trim();
            if (IsMainMenuOnlyCommand(op))
            {
                continue;
            }

            if (TryExpireCommand(path, id, op, command))
            {
                continue;
            }

            string response;

            try
            {
                ValidateCommandParameters(op, command);
                response = ExecuteCommand(session, id, op, command, path);
            }
            catch (Exception ex)
            {
                logger.Error?.Log($"Shapez2AutomationBridge: Command execution failed. Op={op}, Id={id}, Error={ex}");
                response = BuildCommandFailureResponse(id, op, ex);
            }

            if (response != null)
            {
                WriteTextAtomic(Path.Combine(outboxDirectory, id + ".json"), response);
            }
            MoveProcessed(path, id);
        }
    }

    private void ProcessPendingMenuCommands(MainMenuOrchestrator menu)
    {
        foreach (string path in Directory.GetFiles(inboxDirectory, "*.cmd").OrderBy(value => value, StringComparer.Ordinal))
        {
            Dictionary<string, string> command;
            try
            {
                command = ReadCommandFile(path);
            }
            catch (FileNotFoundException)
            {
                CompleteMissingQueuedCommand(path, "menu");
                continue;
            }

            string id = GetString(command, "id", Path.GetFileNameWithoutExtension(path));
            string op = GetString(command, "op", GetString(command, "command", "menu_status")).Trim();
            if (!IsMainMenuOnlyCommand(op) && !IsBridgeMetaCommand(op))
            {
                continue;
            }

            if (TryExpireCommand(path, id, op, command))
            {
                continue;
            }

            string response;

            try
            {
                ValidateCommandParameters(op, command);
                response = ExecuteMenuCommand(menu, id, op, command);
            }
            catch (Exception ex)
            {
                logger.Error?.Log($"Shapez2AutomationBridge: Menu command execution failed. Op={op}, Id={id}, Error={ex}");
                response = BuildCommandFailureResponse(id, op, ex);
            }

            WriteTextAtomic(Path.Combine(outboxDirectory, id + ".json"), response);
            MoveProcessed(path, id);
        }
    }

    private void CompleteMissingQueuedCommand(string path, string phase)
    {
        string id = Path.GetFileNameWithoutExtension(path);
        string responsePath = Path.Combine(outboxDirectory, id + ".json");
        if (!File.Exists(responsePath))
        {
            WriteTextAtomic(responsePath, BuildResponseJson(
                id,
                "unknown",
                ok: false,
                message: "command cancelled: inbox file disappeared before bridge read",
                dataJson: "{}"));
        }
        logger.Warning?.Log($"Shapez2AutomationBridge: cancelled_command_missing_before_read Phase={phase}, Id={id}");
    }

    private static bool IsMainMenuOnlyCommand(string op)
    {
        string normalized = op == null ? string.Empty : op.Trim().ToLowerInvariant();
        return normalized == "menu_status" || normalized == "open_test_save";
    }

    private static bool IsBridgeMetaCommand(string op)
    {
        string normalized = op == null ? string.Empty : op.Trim().ToLowerInvariant();
        return normalized == "capabilities" ||
               normalized == "doctor" ||
               normalized == "latest_failure" ||
               normalized == "latest-failure" ||
               normalized == "cleanup_bridge_files" ||
               normalized == "cleanup-bridge-files";
    }

    private bool TryExpireCommand(
        string path,
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        long issuedUnixMs = GetLong(command, "issuedUnixMs", fallback: 0);
        if (issuedUnixMs <= 0 ||
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - issuedUnixMs <= 120000)
        {
            return false;
        }

        string response = BuildResponseJson(
            id,
            op,
            ok: false,
            message: "command expired before processing",
            dataJson: "{}");
        WriteTextAtomic(Path.Combine(outboxDirectory, id + ".json"), response);
        MoveProcessed(path, id);
        logger.Warning?.Log($"Shapez2AutomationBridge: expired_command_rejected Op={op}, Id={id}");
        return true;
    }
}
