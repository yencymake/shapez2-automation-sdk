using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Core.Events;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private BuildingAcceptanceScope buildingAcceptanceScope;
    private sealed class BuildingAcceptanceScope : IDisposable
    {
        internal string Token;
        internal GameSessionOrchestrator Actual, Shadow;
        internal Player Actor;
        internal PlayerActionManager Actions;
        internal HashSet<uint> Islands;
        public void Dispose() { Actions.Dispose(); Actor.Dispose(); }
    }

    private string ControlBuildingAcceptanceScope(GameSessionOrchestrator session, string id, string op, IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session); RequireWriteAllowed(session, command);
        if (!BuildingEditInput.Boolean(command, "confirmProbe")) throw new ArgumentException("explicit-confirmProbe-required");
        string action = GetString(command, "action", "");
        if (action == "begin") {
            if (buildingAcceptanceScope != null || HasGeneratorQuotas) throw new InvalidOperationException("acceptance scope or quota already active");
            string encoded = GetString(command, "islandIds", "");
            var islands = encoded.Split(',').Select(s => uint.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            if (islands.Length < 1 || islands.Length > 8 || islands.Distinct().Count() != islands.Length) throw new ArgumentException("one-to-eight-distinct-disposable-island-ids-required");
            foreach (uint number in islands) {
                if (!session.MapModel.TryGetIsland(new IslandId(number), out var island) || island.Buildings.Any()) throw new ArgumentException("acceptance scope requires explicitly confirmed empty disposable islands");
            }
            synchronizeBuildingEdits(session);
            var actor = new Player(PlayerRole.GameInternal) { CurrentMap = session.MapModel };
            var interaction = NativeBuildingEditContract.Interaction(session.PlayerActions);
            var senderField = typeof(PlayerActionManager).GetField("PassiveEventBus", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            var sender = senderField?.GetValue(session.PlayerActions) as IEventSender ?? throw new InvalidOperationException("native action event sender unavailable");
            var actions = new PlayerActionManager(actor, sender, logger, interaction);
            var shadow = (GameSessionOrchestrator)FormatterServices.GetUninitializedObject(typeof(GameSessionOrchestrator));
            void Set(string field, object value) => typeof(GameSessionOrchestrator).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).SetValue(shadow, value);
            Set("IsInitialized", true); Set("MapModel", session.MapModel); Set("Mode", session.Mode); Set("Savegame", session.Savegame);
            Set("<LocalPlayer>k__BackingField", actor); Set("PlayerActions", actions);
            foreach (string field in new[] { "DependencyContainer", "Research" }) {
                var info = typeof(GameSessionOrchestrator).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public); info.SetValue(shadow, info.GetValue(session));
            }
            buildingAcceptanceScope = new BuildingAcceptanceScope { Token = Guid.NewGuid().ToString("N"), Actual = session, Shadow = shadow, Actor = actor, Actions = actions, Islands = new HashSet<uint>(islands) };
            return BuildResponseJson(id, op, true, "isolated native fixture actor created", new JObject { ["token"] = buildingAcceptanceScope.Token, ["islandIds"] = new JArray(islands), ["actor"] = "GameInternal", ["controlPath"] = "fixture-only", ["normalPlayerHistoryTouched"] = false }.ToString(Formatting.None));
        }
        if (action != "end") throw new ArgumentException("acceptance action must be begin or end");
        var scope = buildingAcceptanceScope;
        if (scope == null || !ReferenceEquals(scope.Actual, session) || GetString(command, "acceptanceToken", "") != scope.Token) throw new InvalidOperationException("acceptance token invalid");
        if (HasGeneratorQuotas) throw new InvalidOperationException("clear quotas before ending fixture scope");
        foreach (uint number in scope.Islands) if (session.MapModel.TryGetIsland(new IslandId(number), out var island) && island.Buildings.Any()) throw new InvalidOperationException("restore disposable island buildings before ending fixture scope");
        scope.Dispose(); buildingAcceptanceScope = null;
        return BuildResponseJson(id, op, true, "native fixture actor disposed", "{\"controlPath\":\"fixture-only\",\"disposed\":true}");
    }

    private GameSessionOrchestrator ResolveBuildingAcceptanceSession(GameSessionOrchestrator actual, string op, IReadOnlyDictionary<string, string> command)
    {
        if (!command.ContainsKey("acceptanceToken") || op == "building_acceptance_scope" || op == "building-acceptance-scope") return actual;
        var scope = buildingAcceptanceScope;
        if (scope == null || !ReferenceEquals(scope.Actual, actual) || GetString(command, "acceptanceToken", "") != scope.Token) throw new InvalidOperationException("acceptance token invalid or expired");
        string normalized = op.Replace('-', '_');
        if (!new[] { "edit_building", "layout_apply", "building_configuration", "set_building_configuration", "undo_player_action", "player_action_history_snapshot", "generator_quota", "generator_quota_probe", "building_io_snapshot", "island_resource_status" }.Contains(normalized)) throw new ArgumentException("command not allowed in fixture actor scope");
        if (normalized == "layout_apply") {
            var plan = JObject.Parse(GetString(command, "planJson", ""));
            foreach (JObject action in (JArray)plan["actions"]) {
                if (action["islandId"] != null && !scope.Islands.Contains((uint)action["islandId"])) throw new InvalidOperationException("fixture layout target island is outside owned scope");
                if (action["buildingId"] != null) {
                    var targetId = new BuildingId((int)action["buildingId"]);
                    if (!actual.MapModel.TryGetBuilding(in targetId, out var target) || !scope.Islands.Contains(target.Island.Id.Id)) throw new InvalidOperationException("fixture layout building is outside owned scope");
                }
            }
        }
        if (command.ContainsKey("islandIds") && IslandBatchContract.Parse(command["islandIds"]).Any(value => !scope.Islands.Contains(value))) throw new InvalidOperationException("fixture read island group is outside owned scope");
        if (command.ContainsKey("islandId") && !scope.Islands.Contains(BuildingEditInput.IslandIdentifier(command, "islandId"))) throw new InvalidOperationException("fixture actor target island is outside owned scope");
        foreach (string key in new[] { "buildingId", "itemBuildingId", "secondItemBuildingId", "fluidBuildingId" }) {
            if (!command.ContainsKey(key)) continue;
            var buildingId = new BuildingId(BuildingEditInput.Identifier(command, key));
            if (!actual.MapModel.TryGetBuilding(in buildingId, out var building) || !scope.Islands.Contains(building.Island.Id.Id)) throw new InvalidOperationException("fixture building absent or outside owned islands");
        }
        return scope.Shadow;
    }

    private void ObserveBuildingAcceptanceSession(GameSessionOrchestrator actual)
    {
        if (buildingAcceptanceScope == null || ReferenceEquals(buildingAcceptanceScope.Actual, actual)) return;
        DisposeGeneratorQuotas(); buildingAcceptanceScope.Dispose(); buildingAcceptanceScope = null;
    }
    private bool IsBuildingAcceptanceSession(GameSessionOrchestrator session) => buildingAcceptanceScope != null && ReferenceEquals(session, buildingAcceptanceScope.Shadow);
}
