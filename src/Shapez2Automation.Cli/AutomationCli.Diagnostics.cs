using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Shapez2Automation;

namespace Shapez2Automation.Cli;

internal sealed partial class AutomationCli
{
    private JsonObject BuildVersion()
    {
        return new JsonObject
        {
            ["ok"] = true,
            ["tool"] = AppConstants.ToolName,
            ["cliVersion"] = AppConstants.CliVersion,
            ["protocolVersion"] = AppConstants.ProtocolVersion,
            ["bridgeModId"] = AppConstants.BridgeModId,
            ["defaultRoot"] = DefaultRoot().FullName,
            ["currentRoot"] = root.FullName,
        };
    }

    private JsonObject ReadLaunchState()
    {
        string statePath = Path.Combine(root.FullName, "state.json");
        if (!File.Exists(statePath))
        {
            throw new CliException($"State file not found: {statePath}");
        }

        BridgeLocalHealthSnapshot health = new AutomationBridgeClient(root.FullName).EvaluateLocalHealth();
        JsonObject data = ReadJsonObject(statePath);
        long observedUnixMs = NowUnixMs();
        long? heartbeatAgeMs = health.HeartbeatAge.HasValue ? (long)health.HeartbeatAge.Value.TotalMilliseconds : null;
        long installedBridgeDllLastWriteUnixMs = File.Exists(health.InstalledBridgeDllPath)
            ? new DateTimeOffset(File.GetLastWriteTimeUtc(health.InstalledBridgeDllPath)).ToUnixTimeMilliseconds()
            : 0;

        data["clientObservedUnixMs"] = observedUnixMs;
        data["heartbeatAgeMs"] = heartbeatAgeMs;
        data["fresh"] = health.Fresh;
        data["processRunning"] = health.ProcessRunning;
        data["installedBridgeDllPath"] = health.InstalledBridgeDllPath;
        data["installedBridgeDllLastWriteUnixMs"] = installedBridgeDllLastWriteUnixMs;
        data["restartRequiredAfterBuild"] = health.RestartRequiredAfterBuild;
        data["launchStatus"] = health.StatusCode;

        return data;
    }

    private JsonObject BuildNextStep()
    {
        var result = new JsonObject
        {
            ["ok"] = true,
            ["tool"] = AppConstants.ToolName,
            ["checked"] = new JsonArray(),
            ["recommendedAction"] = string.Empty,
            ["recommendedCommand"] = new JsonArray(),
            ["reason"] = string.Empty,
        };
        var checkedItems = (JsonArray)result["checked"]!;

        try
        {
            JsonObject state = ReadLaunchState();
            checkedItems.Add("launch-status");
            result["launchStatus"] = ReadString(state, "launchStatus", "");
            result["phase"] = ReadString(state, "phase", "");
            result["processRunning"] = state["processRunning"]?.DeepClone();
            result["heartbeatAgeMs"] = state["heartbeatAgeMs"]?.DeepClone();
            result["bridgeInstanceId"] = state["bridgeInstanceId"]?.DeepClone();
            result["clientObservedUnixMs"] = state["clientObservedUnixMs"]?.DeepClone();
            result["restartRequiredAfterBuild"] = state["restartRequiredAfterBuild"]?.DeepClone();

            if (state["processRunning"]?.GetValue<bool?>() == false)
            {
                result["recommendedAction"] = "start-game";
                result["recommendedCommand"] = CommandArray("shapez2-automation", "launch-status");
                result["reason"] = "state.json exists, but the recorded bridge process is not running";
                return result;
            }

            if (ReadString(state, "launchStatus", "") == "stale")
            {
                result["recommendedAction"] = "wait-or-restart-game";
                result["recommendedCommand"] = CommandArray("shapez2-automation", "launch-status");
                result["reason"] = "bridge heartbeat is stale";
                return result;
            }

            if (ReadBool(state, "restartRequiredAfterBuild", false))
            {
                result["recommendedAction"] = "restart-game-to-load-latest-bridge-build";
                result["recommendedCommand"] = CommandArray("shapez2-automation", "launch-status");
                result["reason"] = "the installed bridge DLL is newer than the active bridge instance";
                return result;
            }
        }
        catch (CliException ex)
        {
            checkedItems.Add("launch-status");
            result["launchStatusError"] = ex.Message;
            result["recommendedAction"] = "start-game-with-automation-mod";
            result["recommendedCommand"] = CommandArray("shapez2-automation", "launch-status");
            result["reason"] = $"state.json was not found; start Shapez 2 with {AppConstants.BridgeDirectoryName} installed";
            return result;
        }

        try
        {
            int startupAttempts =
                string.Equals(ReadString(result, "launchStatus", ""), "mod-loaded-waiting-for-menu", StringComparison.Ordinal)
                    ? 3
                    : 1;
            JsonNode? doctor = null;
            CliException? lastDoctorError = null;
            for (int attempt = 1; attempt <= startupAttempts; attempt++)
            {
                try
                {
                    doctor = SendCommand("doctor", new Dictionary<string, string>());
                    result["doctorAttempts"] = attempt;
                    break;
                }
                catch (CliException ex) when (attempt < startupAttempts)
                {
                    lastDoctorError = ex;
                    Thread.Sleep(500);
                }
            }
            if (doctor == null)
            {
                throw lastDoctorError ?? new CliException("doctor did not return during startup retry");
            }
            checkedItems.Add("doctor");
            result["doctorOk"] = ReadBool(doctor, "ok", false);
            if (!ReadBool(doctor, "ok", false))
            {
                result["recommendedAction"] = "inspect-latest-failure";
                result["recommendedCommand"] = CommandArray("shapez2-automation", "latest-failure");
                result["reason"] = ReadString(doctor, "message", "doctor returned ok=false");
                return result;
            }

            JsonObject? data = doctor["data"] as JsonObject;
            if (data == null)
            {
                result["recommendedAction"] = "inspect-doctor-raw";
                result["recommendedCommand"] = CommandArray("shapez2-automation", "doctor");
                result["reason"] = "doctor response did not contain an object data field";
                return result;
            }

            string phase = ReadString(data, "phase", "unknown");
            result["phase"] = phase;
            result["targetTestSaveLoaded"] = ReadBool(data, "targetTestSaveLoaded", false);
            result["writeCommandsAllowed"] = ReadBool(data, "writeCommandsAllowed", false);

            if (phase == "main-menu-ready")
            {
                result["recommendedAction"] = "open-target-test-save";
                result["recommendedCommand"] = CommandArray("shapez2-automation", "open-test-save", "--allow-write");
                result["reason"] = "bridge is at the main menu and can open the fixed automation test save";
            }
            else if (ReadBool(data, "writeCommandsAllowed", false))
            {
                result["recommendedAction"] = "run-generic-fixture-preflight";
                result["recommendedCommand"] = CommandArray(
                    "shapez2-automation",
                    "place-fixture-island",
                    "--dry-run",
                    "--x",
                    "12000",
                    "--y",
                    "12000",
                    "--building",
                    "SandboxItemProducerDefaultInternalVariant:0:0:0:0",
                    "--building",
                    "TrashDefaultInternalVariant:2:0:0:0");
                result["reason"] = "target test save is loaded; run a no-write fixture preflight before any write scenario";
            }
            else if (ReadBool(data, "sessionReady", false))
            {
                result["recommendedAction"] = "load-target-test-save";
                result["recommendedCommand"] = CommandArray("shapez2-automation", "doctor");
                result["reason"] = "a game session is active, but it is not the fixed automation test save";
            }
            else
            {
                result["recommendedAction"] = "wait-for-session";
                result["recommendedCommand"] = CommandArray("shapez2-automation", "doctor");
                result["reason"] = "bridge is loaded but game/menu state is still initializing";
            }

            if (data["recommendations"] is JsonArray recommendations)
            {
                var bridgeRecommendations = new JsonArray();
                foreach (JsonNode? item in recommendations.Take(3))
                {
                    bridgeRecommendations.Add(item?.GetValue<string>() ?? string.Empty);
                }

                result["bridgeRecommendations"] = bridgeRecommendations;
            }
        }
        catch (CliException ex)
        {
            checkedItems.Add("doctor");
            result["doctorError"] = ex.Message;
            result["recommendedAction"] = "wait-for-bridge-command-response";
            result["recommendedCommand"] = CommandArray("shapez2-automation", "launch-status");
            result["reason"] = "state exists, but doctor did not return within timeout";
        }

        return result;
    }

    private JsonObject BuildFailureBundle(OptionBag options)
    {
        string label = options.GetString("label", "manual");
        int limit = options.GetInt("limit", 20);
        string outputDirRaw = options.GetString("output-dir", Path.Combine("artifacts", "automation-failure-bundles"));
        string outputDir = Path.IsPathRooted(outputDirRaw)
            ? outputDirRaw
            : Path.Combine(repoRoot.FullName, outputDirRaw);
        string timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string bundleDir = Path.Combine(outputDir, $"{timestamp}-{SafeSlug(label)}");
        Directory.CreateDirectory(bundleDir);

        var summary = new JsonObject
        {
            ["ok"] = true,
            ["tool"] = AppConstants.ToolName,
            ["bundleDir"] = bundleDir,
            ["root"] = root.FullName,
            ["limit"] = limit,
            ["files"] = new JsonObject(),
        };

        WriteJsonFile(Path.Combine(bundleDir, "launch-status.json"), TryJson(ReadLaunchState));
        WriteJsonFile(Path.Combine(bundleDir, "doctor.json"), TryJson(() => SendCommand("doctor", new Dictionary<string, string>())));
        WriteJsonFile(Path.Combine(bundleDir, "latest-failure.json"), TryJson(() => SendCommand("latest_failure", new Dictionary<string, string> { ["limit"] = limit.ToString(CultureInfo.InvariantCulture) })));

        var bridgeIndex = new JsonObject();
        int copiedBridgeFiles = 0;
        foreach ((string name, string[] patterns) in new[]
                 {
                     ("inbox", new[] {"*.cmd", "*.json"}),
                     ("outbox", new[] {"*.cmd", "*.json"}),
                     ("processed", new[] {"*.cmd", "*.json", "*.txt"}),
                 })
        {
            string sourceDir = Path.Combine(root.FullName, name);
            var files = RecentFiles(sourceDir, patterns, limit);
            bridgeIndex[name] = FileRecords(files, root.FullName);
            copiedBridgeFiles += CopyLimited(files, Path.Combine(bundleDir, "bridge-files", name), root.FullName).Count;
        }

        WriteJsonFile(Path.Combine(bundleDir, "recent-bridge-files.json"), bridgeIndex);

        string artifactsRoot = Path.Combine(repoRoot.FullName, "artifacts");
        var artifactFiles = Directory.Exists(artifactsRoot)
            ? Directory.GetFiles(artifactsRoot, "*", SearchOption.AllDirectories)
                .Where(File.Exists)
                .Where(path => RelativeTo(path, repoRoot.FullName).Replace('\\', '/').StartsWith("artifacts/automation", StringComparison.Ordinal))
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .Take(limit)
                .ToList()
            : new List<string>();
        var screenshotFiles = artifactFiles
            .Where(path => path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                           path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                           path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
            .ToList();

        WriteJsonFile(Path.Combine(bundleDir, "recent-artifacts.json"), FileRecords(artifactFiles, repoRoot.FullName));
        var screenshotIndex = CopyLimited(screenshotFiles, Path.Combine(bundleDir, "screenshots"), repoRoot.FullName);
        WriteJsonFile(Path.Combine(bundleDir, "screenshots.json"), screenshotIndex);
        WriteJsonFile(
            Path.Combine(bundleDir, "command-transcript.json"),
            new JsonObject
            {
                ["latestFailure"] = ReadJsonNode(Path.Combine(bundleDir, "latest-failure.json")),
            });

        var summaryFiles = (JsonObject)summary["files"]!;
        summaryFiles["launchStatus"] = Path.Combine(bundleDir, "launch-status.json");
        summaryFiles["doctor"] = Path.Combine(bundleDir, "doctor.json");
        summaryFiles["latestFailure"] = Path.Combine(bundleDir, "latest-failure.json");
        summaryFiles["recentBridgeFiles"] = Path.Combine(bundleDir, "recent-bridge-files.json");
        summaryFiles["recentArtifacts"] = Path.Combine(bundleDir, "recent-artifacts.json");
        summaryFiles["screenshots"] = Path.Combine(bundleDir, "screenshots.json");
        summaryFiles["commandTranscript"] = Path.Combine(bundleDir, "command-transcript.json");
        summary["copiedBridgeFileCount"] = copiedBridgeFiles;
        summary["copiedScreenshotCount"] = screenshotIndex.Count;

        WriteJsonFile(Path.Combine(bundleDir, "summary.json"), summary);
        return summary;
    }

    private JsonObject RunSmoke(OptionBag options)
    {
        bool allowWrite = options.Has("allow-write");
        bool includeFixture = options.Has("include-fixture");

        var summary = new JsonObject
        {
            ["ok"] = true,
            ["tool"] = AppConstants.ToolName,
            ["command"] = "smoke",
            ["root"] = root.FullName,
            ["allowWrite"] = allowWrite,
            ["steps"] = new JsonArray(),
        };
        var steps = (JsonArray)summary["steps"]!;

        Step(steps, "ping", "ping");
        JsonObject status = Step(steps, "status", "status");
        JsonObject statusData = RequireDataObject(status, "status");
        RequireSmokeCondition(ReadBool(statusData, "sessionReady", false), "session is not ready", statusData);
        int beforeCount = ReadInt(statusData, "islandCount", -1);
        summary["initialIslandCount"] = beforeCount;

        Step(steps, "list islands", "list_islands", new Dictionary<string, string>
        {
            ["limit"] = options.GetInt("limit", 20).ToString(CultureInfo.InvariantCulture),
        });

        Step(steps, "fixture preflight", "place_fixture_island", BuildSmokeFixtureValues(options, allowWrite: false, dryRun: true));

        if (includeFixture)
        {
            RequireSmokeCondition(allowWrite, "fixture write smoke requires --allow-write", null);
            JsonObject place = Step(
                steps,
                "place fixture island",
                "place_fixture_island",
                BuildSmokeFixtureValues(options, allowWrite: true, dryRun: false));
            JsonObject created = RequireDataObject(place, "place fixture island")["created"] as JsonObject
                ?? throw new CliException("place fixture island response did not contain data.created");
            int createdIslandId = ReadInt(created, "id", 0);
            summary["fixtureIslandId"] = createdIslandId;

            WaitForIslandAt(
                options.GetInt("x", 12000),
                options.GetInt("y", 12000),
                options.GetInt("z", 0),
                options.GetInt("limit", 80));

            Step(
                steps,
                "delete fixture island",
                "delete_island",
                new Dictionary<string, string>
                {
                    ["allowWrite"] = "true",
                    ["islandId"] = createdIslandId.ToString(CultureInfo.InvariantCulture),
                });
            WaitForIslandAbsent(createdIslandId, options.GetInt("limit", 80));
        }

        JsonObject finalStatus = Step(steps, "final status", "status");
        summary["finalIslandCount"] = ReadInt(RequireDataObject(finalStatus, "final status"), "islandCount", -1);
        return summary;
    }

    private JsonObject Step(JsonArray steps, string label, string op, Dictionary<string, string>? values = null)
    {
        JsonNode responseNode = SendCommand(op, values ?? new Dictionary<string, string>());
        JsonObject response = responseNode as JsonObject
            ?? throw new CliException($"{label} response was not a JSON object");
        bool ok = ReadBool(response, "ok", false);
        steps.Add(new JsonObject
        {
            ["label"] = label,
            ["op"] = ReadString(response, "op", op),
            ["ok"] = ok,
            ["message"] = ReadString(response, "message", ""),
        });
        if (!ok)
        {
            throw new CliException($"{label} failed: {ReadString(response, "message", response.ToJsonString(jsonOptions))}");
        }

        return response;
    }

    private Dictionary<string, string> BuildSmokeFixtureValues(OptionBag options, bool allowWrite, bool dryRun)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["platformDefinition"] = options.GetString("platform-definition", "Foundation_1x1"),
            ["x"] = options.GetInt("x", 12000).ToString(CultureInfo.InvariantCulture),
            ["y"] = options.GetInt("y", 12000).ToString(CultureInfo.InvariantCulture),
            ["z"] = options.GetInt("z", 0).ToString(CultureInfo.InvariantCulture),
            ["rotation"] = options.GetInt("rotation", 0).ToString(CultureInfo.InvariantCulture),
            ["dryRun"] = dryRun ? "true" : "",
            ["allowWrite"] = allowWrite ? "true" : "",
        };

        var buildingSpecs = options.GetValues("building").ToList();
        if (buildingSpecs.Count == 0)
        {
            buildingSpecs.Add("SandboxItemProducerDefaultInternalVariant:0:0:0:0");
            buildingSpecs.Add("TrashDefaultInternalVariant:2:0:0:0");
        }

        values["buildingCount"] = buildingSpecs.Count.ToString(CultureInfo.InvariantCulture);
        for (int index = 0; index < buildingSpecs.Count; index++)
        {
            string[] parts = buildingSpecs[index].Split(':');
            if (parts.Length != 5)
            {
                throw new CliException("--building must use definition:x:y:z:rotation");
            }

            string prefix = "building" + (index + 1).ToString(CultureInfo.InvariantCulture);
            values[$"{prefix}Definition"] = parts[0];
            values[$"{prefix}X"] = ParseInt(parts[1], "--building x").ToString(CultureInfo.InvariantCulture);
            values[$"{prefix}Y"] = ParseInt(parts[2], "--building y").ToString(CultureInfo.InvariantCulture);
            values[$"{prefix}Z"] = ParseInt(parts[3], "--building z").ToString(CultureInfo.InvariantCulture);
            values[$"{prefix}Rotation"] = ParseInt(parts[4], "--building rotation").ToString(CultureInfo.InvariantCulture);
        }

        return values;
    }

    private JsonObject WaitForIslandAt(int x, int y, int z, int limit)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTime.UtcNow < deadline)
        {
            JsonObject list = Step(new JsonArray(), "list islands while waiting", "list_islands", new Dictionary<string, string>
            {
                ["limit"] = Math.Max(limit, 80).ToString(CultureInfo.InvariantCulture),
            });
            if (RequireDataObject(list, "list islands")["items"] is JsonArray items)
            {
                foreach (JsonNode? item in items)
                {
                    if (item is not JsonObject island)
                    {
                        continue;
                    }

                    bool coordinateMatches =
                        ReadInt(island, "x", int.MinValue) == x &&
                        ReadInt(island, "y", int.MinValue) == y &&
                        ReadInt(island, "z", int.MinValue) == z;
                    if (coordinateMatches)
                    {
                        return island;
                    }
                }
            }

            Thread.Sleep(500);
        }

        throw new CliException($"Timed out waiting for island at {x},{y},{z}");
    }

    private void WaitForIslandAbsent(int islandId, int limit)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTime.UtcNow < deadline)
        {
            JsonObject list = Step(new JsonArray(), "list islands while waiting for delete", "list_islands", new Dictionary<string, string>
            {
                ["limit"] = Math.Max(limit, 80).ToString(CultureInfo.InvariantCulture),
            });
            bool found = false;
            if (RequireDataObject(list, "list islands")["items"] is JsonArray items)
            {
                found = items.OfType<JsonObject>().Any(island => ReadInt(island, "id", 0) == islandId);
            }

            if (!found)
            {
                return;
            }

            Thread.Sleep(500);
        }

        throw new CliException($"Timed out waiting for island {islandId} to be deleted");
    }

    private static JsonObject RequireDataObject(JsonObject response, string label)
    {
        return response["data"] as JsonObject
            ?? throw new CliException($"{label} response did not contain object data");
    }

    private static void RequireSmokeCondition(bool condition, string message, JsonNode? details)
    {
        if (!condition)
        {
            string suffix = details == null ? string.Empty : $": {details.ToJsonString()}";
            throw new CliException(message + suffix);
        }
    }
}
