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
        private static bool s_dryRunScenarios;

        static void RunScenarioFile(string bridgeRoot, string path)
        {
            string resolvedPath = ResolveScenarioPath(path);
            AutomationScenario scenario = LoadScenario(resolvedPath);
            Console.WriteLine($"\n=== STARTING SCENARIO: {scenario.Name} ({scenario.Type}) ===");

            try
            {
                if (string.Equals(scenario.Type, "fixture-smoke", StringComparison.OrdinalIgnoreCase))
                {
                    string[] fixturePaths = ResolveScenarioFixturePaths(resolvedPath, scenario).ToArray();
                    RunFixtureSmokeScenario(bridgeRoot, resolvedPath, scenario, fixturePaths);
                }
                else if (string.Equals(scenario.Type, "platform-group-copy", StringComparison.OrdinalIgnoreCase))
                {
                    RunPlatformGroupCopyScenario(bridgeRoot, resolvedPath, scenario);
                }
                else
                {
                    throw new Exception($"Unsupported scenario type: {scenario.Type}");
                }
            }
            catch
            {
                CaptureScenarioFailureDiagnostics(bridgeRoot, scenario.Name);
                throw;
            }

            Console.WriteLine($"=== SCENARIO PASSED: {scenario.Name} ===\n");
        }

        static void RunScenarioFilter(string bridgeRoot, string filter)
        {
            string[] scenarioPaths = FindScenarioFiles(filter).ToArray();
            if (scenarioPaths.Length == 0)
            {
                throw new Exception($"No scenarios matched filter: {filter}");
            }

            Console.WriteLine($"[Scenario] Running {scenarioPaths.Length} scenario(s) matching filter: {filter}");
            foreach (string scenarioPath in scenarioPaths)
            {
                RunScenarioFile(bridgeRoot, scenarioPath);
            }
        }

        static void ValidateScenarioFilesNoGame(string? scenarioPath, string? filter)
        {
            string[] scenarioPaths;
            if (!string.IsNullOrWhiteSpace(scenarioPath))
            {
                scenarioPaths = new[] { ResolveScenarioPath(scenarioPath) };
            }
            else
            {
                scenarioPaths = FindScenarioFiles(filter).ToArray();
            }

            if (scenarioPaths.Length == 0)
            {
                throw new Exception(string.IsNullOrWhiteSpace(filter)
                    ? "No scenario files found."
                    : $"No scenarios matched filter: {filter}");
            }

            Console.WriteLine($"[ScenarioDryRun] Validating {scenarioPaths.Length} scenario file(s) without launching the game.");
            foreach (string path in scenarioPaths)
            {
                AutomationScenario scenario = LoadScenario(path);
                string[] fixturePaths = ResolveScenarioFixturePaths(path, scenario).ToArray();
                foreach (string fixturePath in fixturePaths)
                {
                    _ = LoadFixtureTemplate(fixturePath);
                }
                if (string.Equals(scenario.Type, "platform-group-copy", StringComparison.OrdinalIgnoreCase))
                {
                    ValidatePlatformGroupCopyScenario(scenario, path);
                }

                Console.WriteLine(
                    $"[ScenarioDryRun] ok\t{Path.GetFileName(path)}\t{scenario.Type}\t{scenario.Name}\t" +
                    $"fixtures={fixturePaths.Length}");
            }
        }

        static void CaptureScenarioFailureDiagnostics(string bridgeRoot, string scenarioName)
        {
            string safeScenarioName = Regex.Replace(scenarioName, "[^A-Za-z0-9_.-]+", "-");
            string diagnosticDir = Path.Combine(
                FindRepositoryRoot(),
                "artifacts",
                "automation-diagnostics",
                $"{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{safeScenarioName}");
            Directory.CreateDirectory(diagnosticDir);
            Console.WriteLine($"[Scenario] Capturing failure diagnostics to {diagnosticDir}");

            TryCaptureBridgeDiagnostic(
                bridgeRoot,
                "doctor",
                new Dictionary<string, string>(),
                Path.Combine(diagnosticDir, "doctor.json"));
            TryCaptureBridgeDiagnostic(
                bridgeRoot,
                "latest_failure",
                new Dictionary<string, string> { { "limit", "50" } },
                Path.Combine(diagnosticDir, "latest-failure.json"));
        }

        static AutomationScenario LoadScenario(string path)
        {
            if (!File.Exists(path))
            {
                throw new Exception($"scenario file not found: {path}");
            }

            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
            AutomationScenario? scenario =
                JsonSerializer.Deserialize<AutomationScenario>(File.ReadAllText(path, Encoding.UTF8), options);
            if (scenario == null ||
                string.IsNullOrWhiteSpace(scenario.Name) ||
                string.IsNullOrWhiteSpace(scenario.Type))
            {
                throw new Exception($"invalid scenario file: {path}");
            }

            if (!new[] { "fixture-smoke", "platform-group-copy" }.Contains(scenario.Type, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Unsupported generic scenario type: {scenario.Type}");
            return scenario;
        }

        static void RunFixtureSmokeScenario(
            string bridgeRoot,
            string scenarioPath,
            AutomationScenario scenario,
            IReadOnlyList<string> fixturePaths)
        {
            if (fixturePaths.Count == 0)
            {
                throw new Exception("fixture-smoke scenario has no fixture files");
            }

            var fixtures = fixturePaths.Select(LoadFixtureTemplate).ToArray();
            ValidateFixtureBuildingDefinitions(bridgeRoot, fixtures, includeFocusedMachineQueries: false);
            foreach (AlignmentFixtureTemplate fixture in fixtures)
            {
                RunFixtureSmoke(bridgeRoot, scenarioPath, scenario, fixture);
            }
        }

        static IEnumerable<string> ResolveScenarioFixturePaths(string scenarioPath, AutomationScenario scenario)
        {
            return scenario.FixtureFiles
                .Select(file => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(scenarioPath) ?? string.Empty, file)));
        }

        static string ResolveScenarioPath(string path)
        {
            if (Path.IsPathFullyQualified(path))
            {
                return path;
            }

            string currentDirectoryPath = Path.GetFullPath(path);
            if (File.Exists(currentDirectoryPath))
            {
                return currentDirectoryPath;
            }

            string repoRoot = FindRepositoryRoot();
            string direct = Path.GetFullPath(Path.Combine(repoRoot, path));
            if (File.Exists(direct))
            {
                return direct;
            }

            return Path.GetFullPath(Path.Combine(repoRoot, "tools", "Shapez2AutomationRunner", "scenarios", path));
        }

        static IEnumerable<string> FindScenarioFiles(string? filter)
        {
            string scenarioDir = Path.Combine(FindRepositoryRoot(), "tools", "Shapez2AutomationRunner", "scenarios");
            if (!Directory.Exists(scenarioDir))
            {
                return Enumerable.Empty<string>();
            }

            IEnumerable<string> paths = Directory.GetFiles(scenarioDir, "*.json")
                .OrderBy(value => value, StringComparer.Ordinal);
            if (string.IsNullOrWhiteSpace(filter))
            {
                return paths.ToArray();
            }

            return paths.Where(path =>
            {
                try
                {
                    AutomationScenario scenario = LoadScenario(path);
                    return Path.GetFileName(path).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                           scenario.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                           scenario.Type.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
                }
                catch
                {
                    return Path.GetFileName(path).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }).ToArray();
        }

        static void ListScenarios(string? filter)
        {
            string scenarioDir = Path.Combine(FindRepositoryRoot(), "tools", "Shapez2AutomationRunner", "scenarios");
            Console.WriteLine($"Scenario directory: {scenarioDir}");
            if (!string.IsNullOrWhiteSpace(filter))
            {
                Console.WriteLine($"Scenario filter: {filter}");
            }
            if (!Directory.Exists(scenarioDir))
            {
                Console.WriteLine("No scenario directory found.");
                return;
            }

            foreach (string path in FindScenarioFiles(filter))
            {
                try
                {
                    AutomationScenario scenario = LoadScenario(path);
                    Console.WriteLine($"{Path.GetFileName(path)}\t{scenario.Type}\t{scenario.Name}\tfixtures={scenario.FixtureFiles.Count}");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"{Path.GetFileName(path)}\tinvalid\t{ex.Message}");
                }
            }
        }

        static AlignmentFixtureTemplate LoadFixtureTemplate(string path)
        {
            if (!File.Exists(path))
            {
                throw new Exception($"alignment fixture template not found: {path}");
            }

            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
            AlignmentFixtureTemplate? fixture =
                JsonSerializer.Deserialize<AlignmentFixtureTemplate>(File.ReadAllText(path, Encoding.UTF8), options);
            if (fixture == null ||
                string.IsNullOrWhiteSpace(fixture.Label) ||
                string.IsNullOrWhiteSpace(fixture.PlatformDefinition) ||
                fixture.Buildings == null ||
                fixture.Modules == null ||
                (fixture.Buildings.Count == 0 && fixture.Modules.Count == 0))
            {
                throw new Exception($"invalid alignment fixture template: {path}");
            }

            if (fixture.Modules.Count > 0)
            {
                if (fixture.Buildings.Count > 0)
                {
                    throw new Exception($"alignment fixture cannot declare both buildings and modules: {path}");
                }

                string baseDirectory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? Directory.GetCurrentDirectory();
                foreach (FixtureModule module in fixture.Modules)
                {
                    if (string.IsNullOrWhiteSpace(module.FixtureFile))
                    {
                        throw new Exception($"alignment fixture module has no fixtureFile: {path}");
                    }

                    string modulePath = Path.GetFullPath(Path.Combine(baseDirectory, module.FixtureFile));
                    AlignmentFixtureTemplate source = LoadFixtureTemplate(modulePath);
                    foreach (FixtureBuilding building in source.Buildings)
                    {
                        fixture.Buildings.Add(new FixtureBuilding
                        {
                            Definition = building.Definition,
                            ResourceItemCode = building.ResourceItemCode,
                            X = building.X + module.OffsetX,
                            Y = building.Y + module.OffsetY,
                            Z = building.Z + module.OffsetZ,
                            Rotation = building.Rotation
                        });
                    }
                }
            }

            return fixture;
        }

        static void ValidateFixtureBuildingDefinitions(
            string bridgeRoot,
            IReadOnlyList<AlignmentFixtureTemplate> fixtures,
            bool includeFocusedMachineQueries = true)
        {
            Console.WriteLine("[Alignment] Querying building-definition-status for fixture validation...");
            JsonDocument status = RunBridgeCommand(
                bridgeRoot,
                "building definition status",
                "building_definition_status",
                new Dictionary<string, string>
                {
                    { "filter", "" },
                    { "limit", "10000" }
                },
                timeoutSeconds: 10);

            var definitions = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonElement def in status.RootElement
                         .GetProperty("data")
                         .GetProperty("definitions")
                         .EnumerateArray())
            {
                definitions.Add(def.GetProperty("id").GetString() ?? string.Empty);
            }

            foreach (AlignmentFixtureTemplate fixture in fixtures)
            {
                if (includeFocusedMachineQueries)
                {
                    foreach (string expectedFilter in GetExpectedOperationRequirements(fixture)
                                 .Select(requirement => string.Equals(requirement.Kind, "cut", StringComparison.OrdinalIgnoreCase)
                                     ? "Cutter"
                                     : "Splitter")
                                 .Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        RunBridgeCommand(
                            bridgeRoot,
                            $"{fixture.Label} {expectedFilter} definition status",
                            "building_definition_status",
                            new Dictionary<string, string>
                            {
                                { "filter", expectedFilter },
                                { "limit", "50" }
                            },
                            timeoutSeconds: 10);
                    }
                }

                string[] missing = fixture.Buildings
                   .Select(building => building.Definition)
                   .Distinct(StringComparer.Ordinal)
                   .Where(definition => !definitions.Contains(definition))
                   .OrderBy(definition => definition, StringComparer.Ordinal)
                   .ToArray();
                if (missing.Length > 0)
                {
                    throw new Exception(
                        $"{fixture.Label} fixture references missing building definitions: {string.Join(", ", missing.Take(12))}");
                }
            }
        }

        private sealed partial class AlignmentFixtureTemplate
        {
            public string Label { get; set; } = string.Empty;

            public string ExperimentCase { get; set; } = string.Empty;


            public string ExpectedOperationKind { get; set; } = string.Empty;

            public string ExpectedRatio { get; set; } = string.Empty;

            public List<FixtureOperationExpectation> ExpectedOperations { get; set; } =
                new List<FixtureOperationExpectation>();

            public double? ExpectedBoundaryOutputPerInput { get; set; }

            public string PlatformDefinition { get; set; } = string.Empty;

            public int X { get; set; }

            public int Y { get; set; }

            public int Z { get; set; }

            public int Rotation { get; set; }

            public List<FixtureBuilding> Buildings { get; set; } = new List<FixtureBuilding>();

            public List<FixtureModule> Modules { get; set; } = new List<FixtureModule>();
        }

        private sealed class FixtureOperationExpectation
        {
            public string Kind { get; set; } = string.Empty;

            public string Ratio { get; set; } = string.Empty;
        }

        private sealed class FixtureModule
        {
            public string FixtureFile { get; set; } = string.Empty;

            public int OffsetX { get; set; }

            public int OffsetY { get; set; }

            public int OffsetZ { get; set; }
        }

        private sealed partial class AutomationScenario
        {
            public string Name { get; set; } = string.Empty;

            public string Description { get; set; } = string.Empty;

            public string Type { get; set; } = string.Empty;




            public List<string> FixtureFiles { get; set; } = new List<string>();

            public bool Cleanup { get; set; } = true;

            public bool CaptureScreenshot { get; set; }

            public string ScreenshotDirectory { get; set; } = string.Empty;

            public PlatformGroupCopyScenario? PlatformGroupCopy { get; set; }
        }

        private sealed class FixtureBuilding
        {
            public string Definition { get; set; } = string.Empty;

            public string ResourceItemCode { get; set; } = string.Empty;

            public int X { get; set; }

            public int Y { get; set; }

            public int Z { get; set; }

            public int Rotation { get; set; }
        }
    }
}
