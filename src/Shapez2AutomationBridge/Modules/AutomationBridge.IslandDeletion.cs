using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private string DeleteIsland(
        GameSessionOrchestrator session,
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        IslandId islandId = new IslandId(GetUInt(command, "islandId", GetUInt(command, "id", 0)));
        if (!session.MapModel.TryGetIsland(islandId, out IslandModel island))
        {
            return BuildResponseJson(id, op, ok: false, message: $"island not found: {islandId}", dataJson: "{}");
        }

        foreach (BuildingModel existing in island.Buildings) RequireNoGeneratorQuota(existing.Id.Id);
        if (session.HUD?.Events == null)
        {
            return BuildResponseJson(id, op, ok: false, message: "game HUD events are unavailable", dataJson: "{}");
        }

        IslandModel[] selection = session.LocalPlayer.InteractionState.IslandSelection.ToArray();
        if (selection.Length != 1 || selection[0].Id != islandId)
        {
            return BuildResponseJson(
                id,
                op,
                ok: false,
                message: "delete-island requires the requested island to be the game's sole active selection",
                dataJson: FormatIslandJson(island));
        }

        int undoStackBefore = session.PlayerActions.UndoStack.Count;
        EndPortFlowObservationForIslands(session, new[] { islandId.Id }, "island-deletion");
        session.HUD.Events.RequestIslandMassSelectDeleteSelection.Invoke();
        string dataJson =
            "{" +
            "\"controlPath\":\"game-event\"," +
            "\"requestedIsland\":" + FormatIslandJson(island) + "," +
            "\"undoStackBefore\":" + undoStackBefore.ToString(CultureInfo.InvariantCulture) +
            "}";
        return BuildResponseJson(
            id,
            op,
            ok: true,
            message: "game island-delete event invoked; verify map state for completion",
            dataJson: dataJson);
    }
}
