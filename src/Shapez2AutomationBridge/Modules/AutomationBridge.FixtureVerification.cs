using System;
using System.Globalization;
using System.Linq;
using Game.Core.Blueprint;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    // Response diagnostics only (islands); verification still checks the entire request.
    private const int MaximumFixtureVerificationItems = 8;

    private bool InspectNativeFixtureLayout(GameSessionOrchestrator session, FixtureBatchPlan plan, out string error)
    {
        error = null;
        plan.LayoutObservedUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        plan.Verification = new JArray();
        if (plan.NativeResultOk != true) { error = "fixture-batch/native-result-not-accepted"; return false; }
        if (plan.Created.Count != plan.Requested) { error = "fixture-batch/native-placement-created-count-mismatch"; return false; }
        var converter = new BlueprintRawDataConverter(session.DataSerializers, logger);
        foreach (var item in plan.Created) {
            var fixture = item.Item2;
            int count = int.Parse(fixture["buildingCount"], CultureInfo.InvariantCulture);
            var detail = new JObject { ["islandId"] = item.Item1, ["expectedBuildingCount"] = count };
            if (plan.Verification.Count < MaximumFixtureVerificationItems) plan.Verification.Add(detail);
            if (!session.MapModel.TryGetIsland(new IslandId(item.Item1), out IslandModel island)) {
                detail["islandPresent"] = false; error = "fixture-batch/created-island-missing"; return false;
            }
            detail["islandPresent"] = true; detail["actualBuildingCount"] = island.BuildingsCount;
            bool platformMatches = island.DefinitionId.ToString() == fixture["platformDefinition"] &&
                island.Position.x == int.Parse(fixture["x"], CultureInfo.InvariantCulture) && island.Position.y == int.Parse(fixture["y"], CultureInfo.InvariantCulture) &&
                island.Position.z == short.Parse(fixture["z"], CultureInfo.InvariantCulture) && island.Rotation == ParseRotation(int.Parse(fixture["rotation"], CultureInfo.InvariantCulture));
            detail["platformMatches"] = platformMatches;
            if (!platformMatches) { error = "fixture-batch/platform-layout-mismatch"; return false; }
            // Native ActionModifyIsland executes its building child action synchronously.
            // A finished native result with missing buildings is a partial result, not a reason to keep waiting.
            if (island.BuildingsCount != count) { error = "fixture-batch/building-count-mismatch"; return false; }
            JArray actual = IslandLocalLayout(session, island), expected = plan.ExpectedLayouts[fixture];
            detail["expectedLayoutSha256"] = IslandBatchContract.Hash(expected.ToString(Formatting.None));
            detail["actualLayoutSha256"] = IslandBatchContract.Hash(actual.ToString(Formatting.None));
            bool layoutMatches = JToken.DeepEquals(actual, expected);
            detail["buildingLayoutAndConfigurationMatch"] = layoutMatches;
            if (!layoutMatches) {
                int index = Enumerable.Range(0, Math.Min(actual.Count, expected.Count)).FirstOrDefault(i => !JToken.DeepEquals(actual[i], expected[i]));
                detail["firstMismatch"] = new JObject { ["index"] = index, ["expected"] = expected.ElementAtOrDefault(index)?.DeepClone(), ["actual"] = actual.ElementAtOrDefault(index)?.DeepClone() };
                error = "fixture-batch/native-blueprint-configuration-or-layout-mismatch"; return false;
            }
            byte[] expectedConfig = plan.ExpectedIslandConfigurations[fixture];
            byte[] actualConfig = island.Configuration == null ? null : converter.SerializeDataIntoByteArray(island.Configuration.Sync);
            bool configurationMatches = expectedConfig == null ? actualConfig == null : actualConfig != null && expectedConfig.SequenceEqual(actualConfig);
            detail["islandConfigurationMatches"] = configurationMatches;
            if (!configurationMatches) { error = "fixture-batch/island-configuration-mismatch"; return false; }
        }
        return true;
    }
}
