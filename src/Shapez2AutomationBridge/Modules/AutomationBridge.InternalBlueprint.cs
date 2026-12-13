using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Game.Core.Blueprint;
using Game.Interaction;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private readonly SessionBlueprintBuffer internalBlueprintBuffer = new SessionBlueprintBuffer();

    private string CopySelection(GameSessionOrchestrator session, string id, string op)
    {
        RequireIdleInternalBlueprintController(session);
        var selection = session.LocalPlayer.InteractionState.IslandSelection;
        uint[] sourceIds = selection.Select(island => island.Id.Id).OrderBy(value => value).ToArray();
        if (sourceIds.Length == 0) throw new InvalidOperationException("copy-selection requires selected platforms.");
        if (!BlueprintRuntimeAuthority.TryResolve(session, out var importer, out var exporter, out string error))
            throw new InvalidOperationException(error);
        Action<Action> scoped = NativeBlueprintClipboardScope.Prepare(session);
        // A failed replacement must not leave a previous token available.
        internalBlueprintBuffer.Clear();
        try
        {
            scoped(() => session.HUD.Events.StartIslandBlueprintPlacementFromPlayerSelection.Invoke());
            IAnnotatedBlueprint annotated = session.PlayerInteractionOrchestrator.EntityPlacementRunner.CurrentBlueprintOrDefault();
            if (!(annotated?.Blueprint is IslandBlueprint blueprint) || blueprint.Entries.Length != sourceIds.Length ||
                session.LocalPlayer.InteractionState.IslandSelection.Count != 0 || InspectPlacementState(session).Kind != "island-blueprint")
                throw new InvalidOperationException("Native copy did not produce the complete selected platform blueprint.");
            string code = exporter.Export(annotated);
            if (!importer.TryImport(code, out IAnnotatedBlueprint imported, out _, out var diagnostic) || diagnostic != null)
                throw new InvalidOperationException("Native copied platform blueprint import failed or required sanitization: " + diagnostic?.GetType().Name);
            NativePlatformBlueprintContent.RequireEqual(annotated, imported);
            var snapshot = internalBlueprintBuffer.Store(session, code, blueprint.Entries.Length, blueprint.BuildingCount);
            return BuildInternalBlueprintResponse(id, op, snapshot, sourceIds, "StartIslandBlueprintPlacementFromPlayerSelection");
        }
        catch (Exception failure)
        {
            internalBlueprintBuffer.Clear();
            CleanupInternalBlueprintPreview(session, scoped, failure);
            throw;
        }
    }

    private string PasteSelection(GameSessionOrchestrator session, string id, string op,
        IReadOnlyDictionary<string, string> command)
    {
        RequireIdleInternalBlueprintController(session);
        var snapshot = internalBlueprintBuffer.Get(session, GetString(command, "blueprintToken", string.Empty));
        if (!BlueprintRuntimeAuthority.TryResolve(session, out var importer, out _, out string error))
            throw new InvalidOperationException(error);
        if (!importer.TryImport(snapshot.Code, out IAnnotatedBlueprint expected, out _, out var diagnostic) || diagnostic != null ||
            !(expected?.Blueprint is IslandBlueprint))
            throw new InvalidOperationException("Internal platform blueprint cannot be imported without changes.");
        Action<Action> scoped = NativeBlueprintClipboardScope.Prepare(session);
        try
        {
            scoped(() => session.HUD.Events.RequestStartPastedBlueprintPlacement.Invoke(snapshot.Code));
            IAnnotatedBlueprint active = session.PlayerInteractionOrchestrator.EntityPlacementRunner.CurrentBlueprintOrDefault();
            if (InspectPlacementState(session).Kind != "island-blueprint")
                throw new InvalidOperationException("Native paste did not start the requested internal platform blueprint.");
            NativePlatformBlueprintContent.RequireEqual(expected, active);
            return BuildInternalBlueprintResponse(id, op, snapshot, Array.Empty<uint>(), "RequestStartPastedBlueprintPlacement");
        }
        catch (Exception failure)
        {
            CleanupInternalBlueprintPreview(session, scoped, failure);
            throw;
        }
    }

    private void RequireIdleInternalBlueprintController(GameSessionOrchestrator session)
    {
        RequireSession(session);
        internalBlueprintBuffer.ObserveSession(session);
        if (session.HUD?.Events == null) throw new InvalidOperationException("Native blueprint HUD events are unavailable.");
        PlacementStateSnapshot state = InspectPlacementState(session);
        if (!state.Available || state.HasActivePlacer)
            throw new InvalidOperationException("Internal blueprint commands require an idle placer; confirm or stop the existing preview first.");
    }

    private static void CleanupInternalBlueprintPreview(GameSessionOrchestrator session, Action<Action> scoped, Exception primary)
    {
        try
        {
            scoped(() => session.PlayerInteractionOrchestrator.BlueprintStarter.StopBlueprintPlacement());
            if (InspectPlacementState(session).HasActivePlacer)
                throw new InvalidOperationException("Native blueprint preview cleanup left an active placer.");
        }
        catch (Exception cleanup)
        {
            throw new AggregateException("Internal blueprint operation failed and preview cleanup failed.", primary, cleanup);
        }
    }

    private static string BuildInternalBlueprintResponse(string id, string op, SessionBlueprintBuffer.Snapshot snapshot,
        uint[] sourceIds, string nativeEvent)
    {
        var data = new StringBuilder("{");
        AppendJsonProperty(data, "controlPath", "game-event", trailingComma: true);
        AppendJsonProperty(data, "stability", "experimental", trailingComma: true);
        AppendJsonProperty(data, "officialEvent", nativeEvent, trailingComma: true);
        AppendJsonProperty(data, "blueprintSource", "session-internal", trailingComma: true);
        AppendJsonProperty(data, "blueprintToken", snapshot.Token, trailingComma: true);
        AppendJsonProperty(data, "blueprintCodeSha256", snapshot.CodeSha256, trailingComma: true);
        AppendJsonProperty(data, "islandCount", snapshot.IslandCount, trailingComma: true);
        AppendJsonProperty(data, "buildingCount", snapshot.BuildingCount, trailingComma: true);
        AppendJsonProperty(data, "blueprintLength", snapshot.Code.Length, trailingComma: true);
        AppendJsonProperty(data, "systemClipboardAccessed", false, trailingComma: true);
        AppendJsonProperty(data, "autoCopySettingRestored", true, trailingComma: true);
        AppendJsonProperty(data, "placementControllerActive", true, trailingComma: true);
        data.Append("\"sourceIslandIds\":[");
        AppendJoined(data, sourceIds.Select(value => value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        data.Append("]}");
        return BuildResponseJson(id, op, ok: true, message: "native internal platform blueprint preview started; placement is not confirmed", dataJson: data.ToString());
    }
}
