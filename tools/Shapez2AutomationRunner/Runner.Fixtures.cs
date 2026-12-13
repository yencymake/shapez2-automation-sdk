using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;

namespace Shapez2AutomationRunner
{
    partial class Program
    {

        static void RunFixtureSmoke(
            string bridgeRoot,
            string scenarioPath,
            AutomationScenario scenario,
            AlignmentFixtureTemplate fixture)
        {
            string? screenshotPath = scenario.CaptureScreenshot
                ? ResolveFixtureSmokeScreenshotPath(fixture.Label)
                : null;
            if (screenshotPath != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(screenshotPath) ?? ".");
            }
            Dictionary<string, string>? viewportRestoreValues = scenario.CaptureScreenshot
                ? CaptureViewportRestoreValues(bridgeRoot)
                : null;
            Console.WriteLine($"[FixtureSmoke] Preparing {fixture.Label} at ({fixture.X}, {fixture.Y}, {fixture.Z})...");
            int? existingIslandId = FindIslandIdAt(bridgeRoot, fixture.X, fixture.Y, fixture.Z, limit: 500);
            if (existingIslandId.HasValue)
            {
                RunBridgeCommand(
                    bridgeRoot,
                    $"select existing {fixture.Label} fixture island before delete",
                    "select_island",
                    new Dictionary<string, string>
                    {
                        { "allowWrite", "true" },
                        { "islandId", existingIslandId.Value.ToString() }
                    },
                    timeoutSeconds: 10);
                RunBridgeCommand(
                    bridgeRoot,
                    $"delete existing {fixture.Label} fixture island",
                    "delete_island",
                    new Dictionary<string, string>
                    {
                        { "allowWrite", "true" },
                        { "islandId", existingIslandId.Value.ToString() }
                    },
                    timeoutSeconds: 10);
                WaitForIslandAbsent(
                    bridgeRoot,
                    fixture.X,
                    fixture.Y,
                    fixture.Z,
                    timeoutSeconds: 30);
            }

            Dictionary<string, string> preflightValues =
                BuildPlaceFixtureValues(fixture, replaceInputPortsWithSources: false);
            preflightValues.Remove("allowWrite");
            preflightValues["dryRun"] = "true";
            RunBridgeCommand(
                bridgeRoot,
                $"preflight {fixture.Label} fixture island",
                "place_fixture_island",
                preflightValues,
                timeoutSeconds: 10);

            JsonDocument placeResp = RunBridgeCommand(
                bridgeRoot,
                $"place {fixture.Label} fixture island",
                "place_fixture_island",
                BuildPlaceFixtureValues(fixture, replaceInputPortsWithSources: false),
                timeoutSeconds: 20);
            int createdIslandId = placeResp.RootElement
               .GetProperty("data")
               .GetProperty("created")
               .GetProperty("id")
               .GetInt32();
            int observedIslandId = WaitForIslandAt(
                bridgeRoot,
                fixture.X,
                fixture.Y,
                fixture.Z,
                definitionMatches: null,
                timeoutSeconds: 30,
                expectedBuildingCount: fixture.Buildings.Count);
            int? cleanupIslandId = observedIslandId;
            if (createdIslandId != observedIslandId)
            {
                Console.WriteLine(
                    $"[FixtureSmoke] Warning: placed island id {createdIslandId} but observed {observedIslandId}");
            }

            if (scenario.CaptureScreenshot)
            {
                string requestedScreenshotPath = screenshotPath
                    ?? throw new InvalidOperationException("fixture screenshot path was not prepared");
                try
                {
                    RunBridgeCommand(
                        bridgeRoot,
                        $"screenshot {fixture.Label}",
                        "focus_island_screenshot",
                        new Dictionary<string, string>
                        {
                            { "islandId", observedIslandId.ToString() },
                            { "path", requestedScreenshotPath },
                            { "superSize", "1" }
                        },
                        timeoutSeconds: 10);
                }
                finally
                {
                    try
                    {
                        RestoreViewport(bridgeRoot, viewportRestoreValues!);
                    }
                    finally
                    {
                        if (scenario.Cleanup && cleanupIslandId.HasValue)
                        {
                            CleanupFixtureSmokeIsland(bridgeRoot, fixture.Label, cleanupIslandId.Value);
                            cleanupIslandId = null;
                        }
                    }
                }
                Console.WriteLine($"[FixtureSmoke] Screenshot requested: {requestedScreenshotPath}");
            }

            if (scenario.Cleanup && cleanupIslandId.HasValue)
            {
                CleanupFixtureSmokeIsland(bridgeRoot, fixture.Label, cleanupIslandId.Value);
            }
        }

        static Dictionary<string, string> CaptureViewportRestoreValues(string bridgeRoot)
        {
            using JsonDocument response = RunBridgeCommand(
                bridgeRoot,
                "capture viewport before fixture screenshot",
                "viewport_snapshot",
                new Dictionary<string, string>(),
                timeoutSeconds: 10);
            JsonElement data = response.RootElement.GetProperty("data");
            if (!data.GetProperty("captureWithinTolerance").GetBoolean())
            {
                throw new Exception("cannot safely capture the current viewport because camera and viewport targets do not converge within tolerance");
            }

            return new Dictionary<string, string>
            {
                { "x", data.GetProperty("centerX").GetRawText() },
                { "y", data.GetProperty("centerY").GetRawText() },
                { "z", data.GetProperty("z").GetRawText() },
                { "zoom", data.GetProperty("zoom").GetRawText() },
                { "angle", data.GetProperty("angle").GetRawText() },
                { "rotationDegrees", data.GetProperty("rotationDegrees").GetRawText() }
            };
        }

        static void RestoreViewport(string bridgeRoot, Dictionary<string, string> viewportValues)
        {
            using JsonDocument response = RunBridgeCommand(
                bridgeRoot,
                "restore original viewport",
                "focus_position",
                viewportValues,
                timeoutSeconds: 10);
            JsonElement data = response.RootElement.GetProperty("data");
            if (!data.GetProperty("withinTolerance").GetBoolean())
            {
                throw new Exception("original viewport did not restore within tolerance");
            }

            Console.WriteLine("[FixtureSmoke] Original viewport restored and verified.");
        }

        static void CleanupFixtureSmokeIsland(string bridgeRoot, string fixtureLabel, int islandId)
        {
            RunBridgeCommand(
                bridgeRoot,
                $"select {fixtureLabel} fixture for cleanup",
                "select_island",
                new Dictionary<string, string>
                {
                    { "allowWrite", "true" },
                    { "islandId", islandId.ToString() }
                },
                timeoutSeconds: 10);
            RunBridgeCommand(
                bridgeRoot,
                $"cleanup {fixtureLabel} fixture island",
                "delete_island",
                new Dictionary<string, string>
                {
                    { "allowWrite", "true" },
                    { "islandId", islandId.ToString() }
                },
                timeoutSeconds: 10);
        }

        static string ResolveFixtureSmokeScreenshotPath(string fixtureLabel)
        {
            string runId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture) +
                           "-" + Guid.NewGuid().ToString("N");
            string baseDirectory = string.IsNullOrWhiteSpace(s_artifactsDir)
                ? Path.Combine(FindRepositoryRoot(), "artifacts", "run-logs")
                : Path.IsPathFullyQualified(s_artifactsDir)
                    ? Path.GetFullPath(s_artifactsDir)
                    : Path.GetFullPath(Path.Combine(FindRepositoryRoot(), s_artifactsDir));
            return Path.Combine(baseDirectory, $"fixture-smoke-{runId}", $"{fixtureLabel}.png");
        }

        static Dictionary<string, string> BuildPlaceFixtureValues(
            AlignmentFixtureTemplate fixture,
            bool replaceInputPortsWithSources)
        {
            var values = new Dictionary<string, string>
            {
                { "allowWrite", "true" },
                { "platformDefinition", fixture.PlatformDefinition },
                { "x", fixture.X.ToString() },
                { "y", fixture.Y.ToString() },
                { "z", fixture.Z.ToString() },
                { "rotation", fixture.Rotation.ToString() },
                { "buildingCount", fixture.Buildings.Count.ToString() }
            };

            for (int i = 0; i < fixture.Buildings.Count; i++)
            {
                FixtureBuilding building = fixture.Buildings[i];
                string definition = replaceInputPortsWithSources &&
                                    building.Y >= 17 &&
                                    string.Equals(
                                        building.Definition,
                                        "BeltPortReceiverInternalVariant",
                                        StringComparison.Ordinal)
                    ? "SandboxItemProducerDefaultInternalVariant"
                    : building.Definition;
                string prefix = "building" + (i + 1).ToString();
                values[prefix + "Definition"] = definition;
                values[prefix + "X"] = building.X.ToString();
                values[prefix + "Y"] = building.Y.ToString();
                values[prefix + "Z"] = building.Z.ToString();
                values[prefix + "Rotation"] = building.Rotation.ToString();
                if (!string.IsNullOrWhiteSpace(building.ResourceItemCode))
                {
                    values[prefix + "ResourceItemCode"] = building.ResourceItemCode;
                }
            }

            return values;
        }

        static int WaitForIslandAt(
            string bridgeRoot,
            int x,
            int y,
            int z,
            Func<string, bool>? definitionMatches,
            double timeoutSeconds,
            int? expectedBuildingCount = null)
        {
            DateTime deadline = CreateDeadline(timeoutSeconds);
            DateTime nextProgressUtc = DateTime.UtcNow.AddSeconds(10);
            int stableSamples = 0;
            int stableIslandId = -1;
            string lastObserved = "no island";
            while (DateTime.UtcNow < deadline)
            {
                string cmdId = WriteCommand(
                    bridgeRoot,
                    "list_islands",
                    new Dictionary<string, string> { { "limit", "500" } });
                using JsonDocument response = WaitResponse(bridgeRoot, cmdId, 5);
                if (!response.RootElement.GetProperty("ok").GetBoolean())
                {
                    throw new Exception(
                        $"list_islands failed while waiting at ({x}, {y}, {z}): " +
                        GetStringOrEmpty(response.RootElement, "message"));
                }

                bool matchedThisSample = false;
                foreach (JsonElement item in response.RootElement.GetProperty("data").GetProperty("items").EnumerateArray())
                {
                    bool atTarget =
                        item.GetProperty("x").GetInt32() == x &&
                        item.GetProperty("y").GetInt32() == y &&
                        item.GetProperty("z").GetInt32() == z;
                    if (!atTarget)
                    {
                        continue;
                    }

                    string definition = item.GetProperty("definition").GetString() ?? string.Empty;
                    int buildingCount = item.GetProperty("buildings").GetInt32();
                    lastObserved = $"definition={definition}, buildings={buildingCount}";
                    if ((definitionMatches == null || definitionMatches(definition)) &&
                        (!expectedBuildingCount.HasValue || buildingCount == expectedBuildingCount.Value))
                    {
                        int islandId = item.GetProperty("id").GetInt32();
                        if (islandId == stableIslandId)
                        {
                            stableSamples++;
                        }
                        else
                        {
                            stableIslandId = islandId;
                            stableSamples = 1;
                        }
                        matchedThisSample = true;
                        if (stableSamples >= 2)
                        {
                            Console.WriteLine(
                                $"Island condition stable at ({x}, {y}, {z}): id={islandId}, {lastObserved}");
                            return islandId;
                        }
                        break;
                    }
                }

                if (!matchedThisSample)
                {
                    stableSamples = 0;
                    stableIslandId = -1;
                }
                if (DateTime.UtcNow >= nextProgressUtc)
                {
                    nextProgressUtc = DateTime.UtcNow.AddSeconds(10);
                    Console.WriteLine(
                        $"Still waiting for island at ({x}, {y}, {z}), definitionFilter={definitionMatches != null}, " +
                        $"expectedBuildings={expectedBuildingCount?.ToString() ?? "any"}: {lastObserved}");
                }
                Thread.Sleep(250);
            }

            throw new Exception(
                $"timed out waiting for island at ({x}, {y}, {z}), definitionFilter={definitionMatches != null}, " +
                $"expectedBuildings={expectedBuildingCount?.ToString() ?? "any"}; lastObserved={lastObserved}");
        }

        static void WaitForIslandAbsent(
            string bridgeRoot,
            int x,
            int y,
            int z,
            double timeoutSeconds)
        {
            DateTime deadline = CreateDeadline(timeoutSeconds);
            int stableSamples = 0;
            while (DateTime.UtcNow < deadline)
            {
                string cmdId = WriteCommand(
                    bridgeRoot,
                    "list_islands",
                    new Dictionary<string, string> { { "limit", "500" } });
                using JsonDocument response = WaitResponse(bridgeRoot, cmdId, 5);
                if (!response.RootElement.GetProperty("ok").GetBoolean())
                {
                    throw new Exception(
                        $"list_islands failed while waiting for removal at ({x}, {y}, {z}): " +
                        GetStringOrEmpty(response.RootElement, "message"));
                }

                bool found = response.RootElement
                   .GetProperty("data")
                   .GetProperty("items")
                   .EnumerateArray()
                   .Any(item =>
                        item.GetProperty("x").GetInt32() == x &&
                        item.GetProperty("y").GetInt32() == y &&
                        item.GetProperty("z").GetInt32() == z);
                stableSamples = found ? 0 : stableSamples + 1;
                if (stableSamples >= 2)
                {
                    Console.WriteLine($"Island removal stable at ({x}, {y}, {z}).");
                    return;
                }
                Thread.Sleep(250);
            }

            throw new Exception($"timed out waiting for island removal at ({x}, {y}, {z})");
        }
    }
}
