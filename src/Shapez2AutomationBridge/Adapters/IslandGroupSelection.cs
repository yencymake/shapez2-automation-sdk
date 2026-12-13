using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core.Map.Simulation;
using Game.Core.Simulation;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private string SelectIslands(
        GameSessionOrchestrator session,
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        uint[] expectedIds;
        try
        {
            expectedIds = ParseIslandIds(GetString(command, "islandIds", string.Empty));
        }
        catch (Exception ex)
        {
            return BuildResponseJson(id, op, ok: false, message: ex.Message, dataJson: "{}");
        }

        var islands = new List<IslandModel>(expectedIds.Length);
        foreach (uint expectedId in expectedIds)
        {
            var islandId = new IslandId(expectedId);
            if (!session.MapModel.TryGetIsland(islandId, out IslandModel island))
            {
                return BuildResponseJson(id, op, ok: false, message: $"island not found: {islandId}", dataJson: "{}");
            }
            islands.Add(island);
        }

        HUDIslandMassSelection[] controllers = session.HUD?.Parts
            .OfType<HUDIslandMassSelection>()
            .ToArray() ?? Array.Empty<HUDIslandMassSelection>();
        if (controllers.Length != 1)
        {
            return BuildResponseJson(
                id,
                op,
                ok: false,
                message: $"expected exactly one live HUDIslandMassSelection, found {controllers.Length}",
                dataJson: "{\"controlPath\":\"game-controller\"}");
        }

        HUDIslandMassSelection controller = controllers[0];
        controller.StopPendingSelection();
        controller.ClearCurrentSelection();
        foreach (IslandModel island in islands)
        {
            controller.PendingSelection.Add(island);
        }
        controller.ApplyPendingSelection(false);
        controller.StopPendingSelection();

        uint[] actualIds = controller.Selection
            .Select(island => island.Id.Id)
            .OrderBy(value => value)
            .ToArray();
        if (!expectedIds.SequenceEqual(actualIds))
        {
            return BuildResponseJson(
                id,
                op,
                ok: false,
                message: "HUD mass-selection final set did not match the requested islandIds",
                dataJson: BuildSelectionDataJson(expectedIds, actualIds));
        }

        return BuildResponseJson(
            id,
            op,
            ok: true,
            message: "HUD mass-selection applied exact island set",
            dataJson: BuildSelectionDataJson(expectedIds, actualIds));
    }

    private string SelectIsland(
        GameSessionOrchestrator session,
        string id,
        string op,
        IReadOnlyDictionary<string, string> command)
    {
        uint islandId = GetUInt(command, "islandId", GetUInt(command, "id", 0));
        return SelectIslands(
            session,
            id,
            op,
            new Dictionary<string, string> { { "islandIds", islandId.ToString() } });
    }

    private static uint[] ParseIslandIds(string raw)
    {
        string[] values = (raw ?? string.Empty)
            .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(value => value.Trim())
            .ToArray();
        if (values.Length == 0 || values.Any(string.IsNullOrEmpty))
        {
            throw new ArgumentException("islandIds must be a nonempty comma-separated list of unsigned island IDs");
        }

        var ids = new HashSet<uint>();
        foreach (string value in values)
        {
            if (!uint.TryParse(value, out uint id) || !ids.Add(id))
            {
                throw new ArgumentException("islandIds must contain distinct unsigned island IDs");
            }
        }
        return ids.OrderBy(value => value).ToArray();
    }

    private static string BuildSelectionDataJson(uint[] expectedIds, uint[] actualIds)
    {
        return "{\"controlPath\":\"game-controller\",\"expectedIslandIds\":[" +
            string.Join(",", expectedIds) + "],\"actualIslandIds\":[" +
            string.Join(",", actualIds) + "]}";
    }
}
