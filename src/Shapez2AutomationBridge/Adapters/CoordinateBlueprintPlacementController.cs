using System;
using System.Collections.Generic;
using Core.Events;
using Game.Core.Coordinates;
using Game.Interaction.EntitiesPlacement;
using Game.Placement.Data;
using Game.Placement.Processing;
using ILogger = Core.Logging.ILogger;

namespace Shapez2AutomationBridge;

internal sealed class CoordinateBlueprintPlacementController : IDisposable
{
    private const float SessionTimeoutSeconds = 10.0f;

    private readonly ILogger logger;
    private readonly Action<IEntityPlacer> onStartPlacement;
    private readonly Action<IEntityPlacer> onEndPlacement;
    private readonly Action onExecuteValidPlacement;
    private readonly Action onExecuteInvalidPlacement;
    private readonly Action onUnexpectedPlacementError;
    private GameSessionOrchestrator session;
    private EntityPlacementRunner runner;
    private IEntityPlacer placer;
    private OneShotTracker tracker;
    private GlobalChunkCoordinate target;
    private string responseId;
    private string responseOp;
    private CoordinateBlueprintPlacementCompletion completion;
    private float elapsedSeconds;
    private bool startPlacementRegistered;
    private bool endPlacementRegistered;
    private bool validPlacementRegistered;
    private bool invalidPlacementRegistered;
    private bool unexpectedErrorRegistered;
    private bool trackerInserted;
    private bool nativeValidObserved;
    private bool placementEnded;
    private string pendingFailureMessage;
    private string pendingFailureReason;

    internal CoordinateBlueprintPlacementController(ILogger logger)
    {
        this.logger = logger;
        onStartPlacement = OnStartPlacement;
        onEndPlacement = OnEndPlacement;
        onExecuteValidPlacement = OnValidPlacement;
        onExecuteInvalidPlacement = OnInvalidPlacement;
        onUnexpectedPlacementError = OnUnexpectedPlacementError;
    }

    internal void Start(
        GameSessionOrchestrator currentSession,
        string id,
        string op,
        GlobalChunkCoordinate requestedTarget,
        GridRotation rotation)
    {
        if (tracker != null || completion != null)
        {
            throw new InvalidOperationException("coordinate blueprint controller already owns an active placement");
        }
            CoordinateBlueprintPlacementCompatibilityGate.VerifyRuntimeIdentity();
        EntityPlacementRunner currentRunner = currentSession.PlayerInteractionOrchestrator?.EntityPlacementRunner;
        if (currentRunner == null || !currentRunner.TryGetCurrentPlacer(out IEntityPlacer currentPlacer))
        {
            throw new InvalidOperationException("the game has no active blueprint placement controller");
        }
        if (!currentPlacer.PlacementInput.TryAs(out IBlueprintInput<GlobalChunkCoordinate> _))
        {
            throw new InvalidOperationException("the active game placement is not an island blueprint");
        }
        if (currentSession.MapModel.TryGetIsland(requestedTarget, out IslandModel existingTarget) && existingTarget != null)
        {
            throw new InvalidOperationException("the requested blueprint target is already occupied");
        }
        if (!(currentPlacer is ModularEntityPlacer<FlatPlacementData> modularPlacer))
        {
            throw new InvalidOperationException("the active island blueprint placer is not the pinned FlatPlacementData modular placer");
        }
        CoordinateBlueprintPlacementCompatibilityGate.VerifyActivePlacerStructure(modularPlacer);
        session = currentSession;
        runner = currentRunner;
        placer = currentPlacer;
        target = requestedTarget;
        responseId = id;
        responseOp = op;
        tracker = new OneShotTracker(requestedTarget, rotation);
        try
        {
            Subscribe();
            int completeTrackerIndex = CoordinateBlueprintPlacementCompatibilityGate.FindCompletePlacementTrackerIndex(
                modularPlacer.PlacementTrackers);
            modularPlacer.InsertTracker(tracker, completeTrackerIndex + 1);
            trackerInserted = true;
        }
        catch (Exception primaryFailure)
        {
            Exception cleanupFailure = Cleanup("start-failed");
            if (cleanupFailure != null)
            {
                throw new InvalidOperationException(
                    $"{primaryFailure.GetType().Name}: {primaryFailure.Message}; cleanup failed: {cleanupFailure.GetType().Name}: {cleanupFailure.Message}",
                    primaryFailure);
            }
            throw;
        }
    }

    internal void Tick(GameSessionOrchestrator currentSession, float deltaTime)
    {
        if (tracker == null) return;
        elapsedSeconds += deltaTime;
        if (pendingFailureReason != null)
        {
            Finish(false, pendingFailureMessage, pendingFailureReason, mapObserved: false);
            return;
        }
        if (!ReferenceEquals(session, currentSession))
        {
            Finish(false, "session changed before coordinate placement completed", "session-changed", mapObserved: false);
            return;
        }
        if (nativeValidObserved)
        {
            if (currentSession.MapModel.TryGetIsland(target, out IslandModel placedIsland) && placedIsland != null)
            {
                Finish(true, "native coordinate placement completed and the requested anchor exists", "map-observed", mapObserved: true);
                return;
            }
        }
        else if (runner == null || !runner.TryGetCurrentPlacer(out IEntityPlacer current) || !ReferenceEquals(current, placer))
        {
            Finish(false, "active placer changed before a valid coordinate placement", "placer-changed-or-ended", mapObserved: false);
            return;
        }
        if (elapsedSeconds >= SessionTimeoutSeconds)
        {
            string message = nativeValidObserved
                ? "native placement reported valid but the requested anchor was not observed before timeout"
                : "coordinate placement did not reach a native result before timeout";
            Finish(false, message, "timeout", mapObserved: false);
        }
    }

    internal bool TryTakeCompletion(out CoordinateBlueprintPlacementCompletion result)
    {
        result = completion;
        completion = null;
        return result != null;
    }

    public void Dispose()
    {
        if (tracker != null)
        {
            Finish(false, "bridge disposed before coordinate placement completed", "bridge-dispose", mapObserved: false);
        }
    }

    private void Subscribe()
    {
        runner.OnStartPlacement.Register(onStartPlacement);
        startPlacementRegistered = true;
        runner.OnEndPlacement.Register(onEndPlacement);
        endPlacementRegistered = true;
        runner.OnExecuteValidPlacement.Register(onExecuteValidPlacement);
        validPlacementRegistered = true;
        runner.OnExecuteInvalidPlacement.Register(onExecuteInvalidPlacement);
        invalidPlacementRegistered = true;
        runner.OnPlacementFailsToExecuteDueToUnexpectedErrors.Register(onUnexpectedPlacementError);
        unexpectedErrorRegistered = true;
    }

    private void Finish(bool ok, string message, string reason, bool mapObserved)
    {
        string id = responseId;
        string op = responseOp;
        GlobalChunkCoordinate requestedTarget = target;
        bool validObserved = nativeValidObserved;
        bool ended = placementEnded;
        bool applied = tracker?.Applied ?? false;
        Exception cleanupFailure = Cleanup(reason);
        completion = new CoordinateBlueprintPlacementCompletion(
            id,
            op,
            requestedTarget,
            ok && cleanupFailure == null,
            cleanupFailure == null ? message : message + "; cleanup failed",
            reason,
            applied,
            validObserved,
            ended,
            mapObserved,
            cleanupFailure);
    }

    private Exception Cleanup(string reason)
    {
        OneShotTracker ownedTracker = tracker;
        EntityPlacementRunner ownedRunner = runner;
        IEntityPlacer ownedPlacer = placer;
        tracker = null;
        session = null;
        runner = null;
        placer = null;
        responseId = null;
        responseOp = null;
        elapsedSeconds = 0.0f;
        nativeValidObserved = false;
        placementEnded = false;
        pendingFailureMessage = null;
        pendingFailureReason = null;
        Exception cleanupFailure = null;
        if (ownedPlacer is ModularEntityPlacer<FlatPlacementData> modularPlacer && ownedTracker != null && trackerInserted)
        {
            try { modularPlacer.RemoveTracker<OneShotTracker>(); }
            catch (Exception ex) { cleanupFailure = ex; }
        }
        trackerInserted = false;
        if (ownedRunner != null)
        {
            if (startPlacementRegistered)
                CaptureCleanupFailure(() => ownedRunner.OnStartPlacement.Unregister(onStartPlacement), ref cleanupFailure);
            if (endPlacementRegistered)
                CaptureCleanupFailure(() => ownedRunner.OnEndPlacement.Unregister(onEndPlacement), ref cleanupFailure);
            if (validPlacementRegistered)
                CaptureCleanupFailure(() => ownedRunner.OnExecuteValidPlacement.Unregister(onExecuteValidPlacement), ref cleanupFailure);
            if (invalidPlacementRegistered)
                CaptureCleanupFailure(() => ownedRunner.OnExecuteInvalidPlacement.Unregister(onExecuteInvalidPlacement), ref cleanupFailure);
            if (unexpectedErrorRegistered)
                CaptureCleanupFailure(() => ownedRunner.OnPlacementFailsToExecuteDueToUnexpectedErrors.Unregister(onUnexpectedPlacementError), ref cleanupFailure);
        }
        startPlacementRegistered = false;
        endPlacementRegistered = false;
        validPlacementRegistered = false;
        invalidPlacementRegistered = false;
        unexpectedErrorRegistered = false;
        logger.Info?.Log($"Shapez2AutomationBridge: coordinate_blueprint_controller_cleanup Reason={reason}");
        if (cleanupFailure != null)
            logger.Warning?.Log($"Shapez2AutomationBridge: coordinate_blueprint_controller_cleanup_failed Reason={reason} Error={cleanupFailure.GetType().Name}: {cleanupFailure.Message}");
        return cleanupFailure;
    }

    private static void CaptureCleanupFailure(Action cleanup, ref Exception firstFailure)
    {
        try { cleanup(); }
        catch (Exception ex) { firstFailure ??= ex; }
    }

    private void OnStartPlacement(IEntityPlacer started)
    {
        if (!ReferenceEquals(started, placer))
        {
            RecordFailure("another placer started before coordinate placement completed", "replacement-started");
        }
    }

    private void OnEndPlacement(IEntityPlacer ended)
    {
        if (!ReferenceEquals(ended, placer)) return;
        placementEnded = true;
        if (!nativeValidObserved)
        {
            RecordFailure("coordinate placement ended without a valid native result", "placement-ended");
        }
    }

    private void OnValidPlacement() => nativeValidObserved = true;

    private void OnInvalidPlacement()
    {
        RecordFailure("native placement rejected the requested coordinate", "invalid-placement");
    }

    private void OnUnexpectedPlacementError()
    {
        RecordFailure("native placement failed with an unexpected error", "unexpected-placement-error");
    }

    private void RecordFailure(string message, string reason)
    {
        if (pendingFailureReason != null) return;
        pendingFailureMessage = message;
        pendingFailureReason = reason;
    }

    private sealed class OneShotTracker : IPlacementTracker
    {
        private readonly GlobalChunkCoordinate target;
        private readonly GridRotation rotation;
        private bool applied;
        internal bool Applied => applied;
        internal OneShotTracker(GlobalChunkCoordinate target, GridRotation rotation) { this.target = target; this.rotation = rotation; }
        public IEnumerable<PlacementKeybindingHintData> GetKeybindingHints() { yield break; }
        public void Track(InputDownstreamContext inputContext, Viewport viewport, PlacementInputHolder placementInput, IReadOnlyMapLayoutModel map, IPlacementData placementData, IPlacementErrors placementErrors, out bool inputUpdated)
        {
            inputUpdated = false;
            if (applied) return;
            IBlueprintInput<GlobalChunkCoordinate> input = placementInput.As<IBlueprintInput<GlobalChunkCoordinate>>();
            input.StartPosition = target;
            input.EndPosition = target;
            input.Rotation = rotation;
            ((IActionablePlacementInput)input).Confirmed = true;
            applied = true;
            inputUpdated = true;
        }
    }
}

internal sealed class CoordinateBlueprintPlacementCompletion
{
    internal CoordinateBlueprintPlacementCompletion(
        string id,
        string op,
        GlobalChunkCoordinate target,
        bool ok,
        string message,
        string reason,
        bool trackerApplied,
        bool nativeValidObserved,
        bool placementEnded,
        bool mapObserved,
        Exception cleanupFailure)
    {
        Id = id;
        Op = op;
        Target = target;
        Ok = ok;
        Message = message;
        Reason = reason;
        TrackerApplied = trackerApplied;
        NativeValidObserved = nativeValidObserved;
        PlacementEnded = placementEnded;
        MapObserved = mapObserved;
        CleanupFailure = cleanupFailure;
    }

    internal string Id { get; }
    internal string Op { get; }
    internal GlobalChunkCoordinate Target { get; }
    internal bool Ok { get; }
    internal string Message { get; }
    internal string Reason { get; }
    internal bool TrackerApplied { get; }
    internal bool NativeValidObserved { get; }
    internal bool PlacementEnded { get; }
    internal bool MapObserved { get; }
    internal Exception CleanupFailure { get; }
}
