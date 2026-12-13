using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game.Core.Research;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private NativeBuildingConfigurationEditor.Context BuildingConfigurationContext(GameSessionOrchestrator session, IBuildingConfiguration configuration)
    {
        int randomGoalLineCount = 0;
        if (configuration is GlobalSignalReceiverConfiguration) {
            var researchField = typeof(GameSessionOrchestrator).GetField("Research", BindingFlags.Instance | BindingFlags.NonPublic);
            if (researchField?.GetValue(session) is not ResearchManager research) throw new InvalidOperationException("native-research-context-unavailable");
            randomGoalLineCount = research.PlayerLevelGoals.RandomGoalLineCount;
        }
        return new NativeBuildingConfigurationEditor.Context {
            Colors = configuration is FluidProducerConfiguration || configuration is ConstantSignalConfiguration ? session.Mode.ShapeColorScheme.Colors.ToArray() : Array.Empty<IShapeColor>(),
            RandomGoalLineCount = randomGoalLineCount,
            ResolveShape = hash => {
                if (!FixtureShapeItemAuthority.TryResolveShapeItem(session, hash, out ShapeItem item, out string error))
                    throw new ArgumentException(error);
                return item;
            }
        };
    }

    private string BuildingConfiguration(GameSessionOrchestrator session, string id, string op, IReadOnlyDictionary<string, string> command, bool edit)
    {
        RequireSession(session);
        bool dryRun = BuildingEditInput.Boolean(command, "dryRun");
        BuildingEditInput.Boolean(command, "allowWrite");
        if (edit && !dryRun) RequireWriteAllowed(session, command);
        FinalizeBuildingEdit(session);
        if (!command.ContainsKey("buildingId")) throw new ArgumentException("buildingId-is-required");
        var buildingId = new BuildingId(BuildingEditInput.Identifier(command, "buildingId"));
        if (!session.MapModel.TryGetBuilding(in buildingId, out BuildingModel building))
            throw new ArgumentException("building-not-found:" + buildingId);
        var context = BuildingConfigurationContext(session, building.Configuration);
        var data = new JObject {
            ["buildingId"] = building.Id.Id,
            ["building"] = BuildingEditSnapshot(building),
            ["state"] = BuildingPreservedStateSnapshot(session, building),
            ["definition"] = building.Definition.Id.ToString(),
            ["before"] = NativeBuildingConfigurationEditor.Snapshot(building.Configuration, context),
            ["controlPath"] = edit ? "game-controller" : "read-only",
            ["saveInvoked"] = false,
            ["undoRecorded"] = false
        };
        if (edit)
        {
            RequireNoGeneratorQuota(building.Id.Id);
            if (!command.TryGetValue("property", out string property)) throw new ArgumentException("property-is-required");
            string value = ConfigurationJsonString(command, "valueJson");
            string expectedValue = ConfigurationJsonString(command, "expectedValueJson");
            string before = NativeBuildingConfigurationEditor.Read(building.Configuration, context);
            if (!string.Equals(before, expectedValue, StringComparison.Ordinal)) throw new InvalidOperationException("building-configuration-conflict");
            Action apply = NativeBuildingConfigurationEditor.Prepare(building.Configuration, property, value, context);
            data["dryRun"] = dryRun;
            data["requestedValue"] = value;
            if (!dryRun)
            {
                // Native side panels set these same properties, and simulations
                // retain this instance. Do not replace the configuration object.
                apply();
                if (!session.MapModel.TryGetBuilding(in buildingId, out BuildingModel current) || !ReferenceEquals(current.Configuration, building.Configuration))
                    throw new InvalidOperationException("building-configuration-reference-changed");
                data["after"] = NativeBuildingConfigurationEditor.Snapshot(current.Configuration, context);
                data["applied"] = true;
            }
            else data["applied"] = false;
        }
        return BuildResponseJson(id, op, true, edit ? "building configuration validated" : "building configuration", data.ToString(Formatting.None));
    }

    private static string ConfigurationJsonString(IReadOnlyDictionary<string, string> command, string key)
    {
        if (!command.TryGetValue(key, out string raw)) throw new ArgumentException(key + "-is-required");
        JToken token = JToken.Parse(raw);
        if (token.Type != JTokenType.String) throw new ArgumentException(key + "-must-be-a-JSON-string");
        return (string)token;
    }
}
