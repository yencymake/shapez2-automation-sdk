using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Game.Core.Coordinates;
using Game.Interaction;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    // Bounded developer layout plans, in actions per one native player action.
    private const int MaximumLayoutActions = 256;

    private string ApplyLayout(GameSessionOrchestrator session, string id, string op, IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        bool dryRun = BuildingEditInput.Boolean(command, "dryRun");
        if (!dryRun) {
            RequireWriteAllowed(session, command);
            if (!BuildingEditInput.Boolean(command, "confirmEdit")) throw new ArgumentException("confirmEdit-is-required");
        }
        FinalizeBuildingEdit(session);
        JObject plan = JObject.Parse(GetString(command, "planJson", ""));
        if (plan.Properties().Any(p => p.Name != "actions")) throw new ArgumentException("unknown-layout-plan-property");
        JArray actions = plan["actions"] as JArray ?? throw new ArgumentException("layout-actions-required");
        if (actions.Count == 0 || actions.Count > MaximumLayoutActions) throw new ArgumentException("layout-action-count-must-be-1-to-256");
        var prepared = new List<PreparedBuildingEdit>();
        var names = new List<string>();
        var existingTargets = new HashSet<int>();
        var destinationKeys = new HashSet<string>(StringComparer.Ordinal);
        var allowed = new HashSet<string>(new[] { "clientId", "action", "buildingId", "expectedEditToken", "islandId", "definition", "x", "y", "z", "rotation", "configuration" }, StringComparer.Ordinal);
        foreach (JToken token in actions) {
            JObject row = token as JObject ?? throw new ArgumentException("layout-action-must-be-object");
            if (row.Properties().Any(p => !allowed.Contains(p.Name))) throw new ArgumentException("unknown-layout-action-property");
            foreach (var field in row.Properties().Where(p => p.Name != "configuration")) {
                bool text = new[] { "clientId", "action", "expectedEditToken", "definition" }.Contains(field.Name);
                if (field.Value.Type != (text ? JTokenType.String : JTokenType.Integer)) throw new ArgumentException("layout-field-type-invalid:" + field.Name);
            }
            string name = (string)row["clientId"] ?? throw new ArgumentException("layout-clientId-required");
            if (string.IsNullOrWhiteSpace(name) || names.Contains(name)) throw new ArgumentException("layout-clientIds-must-be-nonempty-and-unique");
            var fields = row.Properties().Where(p => p.Name != "clientId" && p.Name != "configuration")
                .ToDictionary(p => p.Name, p => p.Value.Type == JTokenType.String ? (string)p.Value : p.Value.ToString(Formatting.None));
            PreparedBuildingEdit edit = PrepareBuildingEdit(session, fields);
            if (edit.HasBefore && !existingTargets.Add(edit.Before.Id.Id)) throw new ArgumentException("layout-existing-building-targeted-twice");
            if (edit.Action != "delete" && !destinationKeys.Add(edit.Island.Id.Id + ":" + edit.Transform.Position)) throw new ArgumentException("layout-duplicate-destination");
            if (row["configuration"] != null) {
                if (edit.Action != "add" && edit.Action != "replace") throw new ArgumentException("layout-configuration-only-for-add-or-replace");
                JObject config = row["configuration"] as JObject ?? throw new ArgumentException("layout-configuration-must-be-object");
                if (config.Properties().Any(p => p.Name != "property" && p.Name != "value") || config["property"]?.Type != JTokenType.String || config["value"]?.Type != JTokenType.String)
                    throw new ArgumentException("layout-configuration-requires-string-property-and-value");
                if (!edit.Definition.TryCreateConfiguration(out IBuildingConfiguration owned) || owned == null) throw new ArgumentException("layout-definition-has-no-configuration");
                var context = BuildingConfigurationContext(session, owned);
                NativeBuildingConfigurationEditor.Prepare(owned, (string)config["property"], (string)config["value"], context)();
                edit.Configuration = owned;
                edit.Place = new[] { new PlaceBuildingPayload(edit.Island.Id, edit.Definition, owned, edit.Transform, null, default, false) };
            }
            names.Add(name); prepared.Add(edit);
        }
        var native = new ActionModifyBuildings(session.MapModel, session.LocalPlayer,
            new ModifyBuildingsPayload(prepared.SelectMany(p => p.Place).ToArray(), prepared.SelectMany(p => p.Delete).ToArray()), false);
        int undoBefore = session.PlayerActions.UndoStack.Count;
        var rows = new JArray();
        var data = new JObject { ["dryRun"] = dryRun, ["state"] = "ready", ["applied"] = false,
            ["singleNativeAction"] = true, ["controlPath"] = "game-controller", ["saveInvoked"] = false,
            ["undoStackBefore"] = undoBefore, ["items"] = rows, ["bridgeInstanceId"] = bridgeInstanceId,
            ["savegameInternalUuid"] = session.Savegame.InternalUuid };
        if (!native.IsPossible(NativeBuildingEditContract.Interaction(session.PlayerActions)))
            return BuildResponseJson(id, op, false, "native-layout-plan-rejected", data.ToString(Formatting.None), BridgeCommandFailures.NativeRefused("native-layout-plan-rejected"));
        if (!dryRun && !session.PlayerActions.TryExecuteActionImmediate(native)) {
            data["state"] = "failed";
            return BuildResponseJson(id, op, false, "native-layout-execution-rejected; inspect-before-undo", data.ToString(Formatting.None), BridgeCommandFailures.NativeRefused("native-layout-execution-rejected; inspect-before-undo"));
        }
        bool valid = true;
        for (int index = 0; index < prepared.Count; index++) {
            PreparedBuildingEdit edit = prepared[index];
            var item = new JObject { ["clientId"] = names[index], ["action"] = edit.Action,
                ["before"] = edit.HasBefore ? BuildingEditSnapshot(edit.Before) : null };
            if (!dryRun) {
                try { BuildingModel building = VerifyBuildingEdit(session, edit); item["after"] = edit.Action == "delete" ? null : BuildingEditSnapshot(building); item["verified"] = true; }
                catch (InvalidOperationException error) { valid = false; item["verified"] = false; item["error"] = error.Message; }
            }
            rows.Add(item);
        }
        data["applied"] = !dryRun && valid;
        data["state"] = dryRun ? "ready" : valid ? "succeeded" : "failed";
        data["undoStackAfter"] = session.PlayerActions.UndoStack.Count;
        return BuildResponseJson(id, op, valid, valid ? "layout validated through one native action" : "layout-postcondition-failed; inspect-before-undo", data.ToString(Formatting.None));
    }
}
