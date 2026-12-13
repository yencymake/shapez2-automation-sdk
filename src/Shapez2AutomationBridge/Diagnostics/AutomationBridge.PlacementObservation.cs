using System;
using System.Text;
using UnityEngine;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private string PlayerActionHistorySnapshot(GameSessionOrchestrator session, string id, string op)
    {
        RequireSession(session);
        var undo = session.PlayerActions.UndoStack;
        var redo = session.PlayerActions.RedoStack;
        var builder = new StringBuilder("{");
        AppendJsonProperty(builder, "capturedUnixMs", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), trailingComma: true);
        AppendJsonProperty(builder, "frameNumber", Time.frameCount, trailingComma: true);
        AppendJsonProperty(builder, "bridgeProcessId", bridgeProcessId, trailingComma: true);
        AppendJsonProperty(builder, "savegameInternalUuid", session.Savegame?.InternalUuid ?? string.Empty, trailingComma: true);
        AppendJsonProperty(builder, "islandCount", session.MapModel.IslandCount, trailingComma: true);
        AppendJsonProperty(builder, "buildingCount", session.MapModel.BuildingCount, trailingComma: true);
        AppendJsonProperty(builder, "undoStackCount", undo.Count, trailingComma: true);
        AppendJsonProperty(builder, "redoStackCount", redo.Count, trailingComma: true);
        AppendJsonProperty(builder, "canUndo", session.PlayerActions.CanUndo(), trailingComma: false);
        builder.Append('}');
        return BuildResponseJson(id, op, ok: true, message: "native player action history snapshot", dataJson: builder.ToString());
    }
}
