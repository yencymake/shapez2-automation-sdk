using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Shapez2Automation;

namespace Shapez2AutomationRunner
{
    internal sealed class RunnerOptions
    {
        private static readonly HashSet<string> KnownOptions = new(StringComparer.OrdinalIgnoreCase)
        {
            "-ArtifactsDir",
            "-Build",
            "-DryRunScenarios",
            "-GameArg",
            "-GraphicsApi", "-GraphicsPreset", "-GraphicsSmoke", "-GraphicsInjectFailure", "--allow-write",
            "-KeepGameOpen",
            "-HandoffOnFailure",
            "-LaunchMode",
            "-ListScenarios",
            "-Scenario",
            "-ScenarioFilter",
            "-SessionProbeProject",
            "-SessionProbeTimeoutSeconds",
            "-SkipMainMenu",
            "-RequireTargetPrepareCompletion",
            "-StatusPath",
            "-Test",
            "-TimeoutScale"
        };

        public bool DoBuild { get; private set; }
        public bool DoTest { get; private set; }
        public bool SkipMainMenu { get; private set; }
        public bool DirectLoadTestSave =>
            SkipMainMenu ||
            GameArgs.Any(arg => string.Equals(arg.Trim(), GameLaunchArguments.DirectLoadTestSaveFlag, StringComparison.OrdinalIgnoreCase));
        public bool RequireTargetPrepareCompletion { get; private set; }
        public bool ListScenarios { get; private set; }
        public bool KeepGameOpen { get; private set; }
        public bool HandoffOnFailure { get; private set; }
        public bool DryRunScenarios { get; private set; }
        public string LaunchMode { get; private set; } = OperatingSystem.IsWindows() ? "Background" : "Foreground";
        public string GraphicsApi { get; private set; } = "Default";
        public IReadOnlyList<string> GameArgs { get; private set; } = Array.Empty<string>();
        public string? ScenarioPath { get; private set; }
        public string? ScenarioFilter { get; private set; }
        public string? ArtifactsDir { get; private set; }
        public string? StatusPath { get; private set; }
        public string? GraphicsPreset { get; private set; }
        public bool GraphicsSmoke { get; private set; }
        public bool GraphicsInjectFailure { get; private set; }
        public bool GraphicsAllowWrite { get; private set; }
        public string? SessionProbeProject { get; private set; }
        public int SessionProbeTimeoutSeconds { get; private set; } = 120;
        public double TimeoutScale { get; private set; } = 1.0;
        public string Mode { get; private set; } = "";
        private readonly List<string> rawGameArgs = new();

        public static bool TryParse(string[] args, out RunnerOptions options, out string error)
        {
            options = new RunnerOptions();
            error = "";
            if (args.Length == 0)
            {
                error = "missing mode; expected build, session-ready, fixture-smoke, scenario, dry-run, or list-scenarios";
                return false;
            }

            int positionalCount = 0;
            string? verb = args[0].StartsWith("-", StringComparison.Ordinal) ? null : args[0].ToLowerInvariant();
            if (verb != null)
            {
                positionalCount = verb switch
                {
                    "scenario" => 2,
                    "build" or "session-ready" or "fixture-smoke" or "dry-run" or "list-scenarios" => 1,
                    _ => 0
                };
                if (verb == "dry-run" && args.Length > 1 &&
                    !args[1].StartsWith("-", StringComparison.Ordinal))
                {
                    positionalCount = 2;
                }
                if (positionalCount == 0)
                {
                    error = $"unknown mode: {args[0]}";
                    return false;
                }
                if (args.Length < positionalCount)
                {
                    error = "scenario requires a scenario path";
                    return false;
                }
            }

            if (!TryReadCommonOptions(args, positionalCount, options, out error))
            {
                return false;
            }
            try { options.GameArgs = GameLaunchArguments.WithDirectLoadTestSave(options.rawGameArgs, options.SkipMainMenu); }
            catch (ArgumentException invalid) { error = $"-GameArg: {invalid.Message}"; return false; }

            if (verb != null)
            {
                switch (verb)
                {
                    case "build":
                        options.Mode = "build";
                        options.DoBuild = true;
                        break;
                    case "fixture-smoke":
                        options.Mode = "fixture-smoke";
                        options.DoTest = true;
                        if (options.ScenarioPath == null)
                        {
                            options.ScenarioPath = "fixture-smoke.json";
                        }
                        break;
                    case "session-ready":
                        options.Mode = "session-ready";
                        options.DoTest = true;
                        break;
                    case "scenario":
                        options.Mode = "scenario";
                        options.DoTest = true;
                        options.ScenarioPath = args[1];
                        break;
                    case "dry-run":
                        options.Mode = "dry-run";
                        options.DryRunScenarios = true;
                        if (args.Length > 1 && !args[1].StartsWith("-", StringComparison.Ordinal))
                        {
                            options.ScenarioPath = args[1];
                        }
                        break;
                    case "list-scenarios":
                        options.Mode = "list-scenarios";
                        options.ListScenarios = true;
                        break;
                }
            }
            else if (!ResolveLegacyMode(options, out error))
            {
                return false;
            }

            if (options.LaunchMode.Equals("Steam", StringComparison.OrdinalIgnoreCase))
            {
                options.LaunchMode = "Foreground";
            }
            if (!new[] { "Background", "Foreground" }.Contains(options.LaunchMode, StringComparer.OrdinalIgnoreCase))
            {
                error = "-LaunchMode requires Background or Foreground (legacy alias: Steam)";
                return false;
            }
            options.LaunchMode = options.LaunchMode.Equals("Background", StringComparison.OrdinalIgnoreCase)
                ? "Background"
                : "Foreground";
            if (options.SkipMainMenu && (options.LaunchMode != "Background" || options.DryRunScenarios || options.ListScenarios || options.DoBuild && !options.DoTest))
            {
                error = "-SkipMainMenu requires a game-launching mode with Background launch (Steam URL argument encoding is not verified for Foreground)";
                return false;
            }
            if (options.GameArgs.Count != 0 && (options.LaunchMode != "Background" || options.DryRunScenarios || options.ListScenarios || options.DoBuild && !options.DoTest))
            {
                error = "-GameArg requires a game-launching mode with Background launch (Steam URL argument encoding is not verified for Foreground)";
                return false;
            }
            if (options.SessionProbeProject != null &&
                (options.Mode != "session-ready" || options.KeepGameOpen ||
                 !Path.IsPathFullyQualified(options.SessionProbeProject) ||
                 !options.SessionProbeProject.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ||
                 !File.Exists(options.SessionProbeProject) ||
                 string.IsNullOrWhiteSpace(options.ArtifactsDir) || !Path.IsPathFullyQualified(options.ArtifactsDir)))
            {
                error = "-SessionProbeProject requires session-ready, existing absolute .csproj, absolute -ArtifactsDir, and no -KeepGameOpen";
                return false;
            }
            if (options.HandoffOnFailure && (string.IsNullOrWhiteSpace(options.ArtifactsDir) || !Path.IsPathFullyQualified(options.ArtifactsDir)))
            { error = "-HandoffOnFailure requires absolute -ArtifactsDir"; return false; }
            if (options.GraphicsPreset != null && (options.GraphicsPreset != "minimal" || !options.GraphicsAllowWrite || options.KeepGameOpen || string.IsNullOrWhiteSpace(options.ArtifactsDir) || !Path.IsPathFullyQualified(options.ArtifactsDir)))
            { error = "-GraphicsPreset requires minimal, --allow-write, absolute -ArtifactsDir and no -KeepGameOpen"; return false; }
            if ((options.GraphicsSmoke || options.GraphicsInjectFailure) && (options.GraphicsPreset == null || options.Mode != "session-ready"))
            { error = "Graphics smoke/failure injection requires session-ready -GraphicsPreset minimal"; return false; }
            if (options.Mode == "session-ready" && !options.KeepGameOpen && options.SessionProbeProject == null && !options.GraphicsSmoke)
            {
                error = "session-ready requires -KeepGameOpen";
                return false;
            }
            return true;
        }

        public string DescribePlan()
        {
            var parts = new List<string>
            {
                $"mode={Mode}",
                $"build={DoBuild}",
                $"launch={LaunchMode}"
            };
            if (!string.IsNullOrWhiteSpace(ScenarioPath)) parts.Add($"scenario={ScenarioPath}");
            if (!string.IsNullOrWhiteSpace(ScenarioFilter)) parts.Add($"filter={ScenarioFilter}");
            if (!string.IsNullOrWhiteSpace(StatusPath)) parts.Add($"statusPath={StatusPath}");
            if (!GraphicsApi.Equals("Default", StringComparison.OrdinalIgnoreCase)) parts.Add($"graphics={GraphicsApi}");
            if (SkipMainMenu) parts.Add("skipMainMenu=true");
            if (GameArgs.Count != 0) parts.Add($"gameArgs=[{string.Join(" ", GameArgs)}]");
            if (KeepGameOpen) parts.Add("keepGameOpen=true");
            if (HandoffOnFailure) parts.Add("handoffOnFailure=true");
            if (GraphicsPreset != null) parts.Add($"quality={GraphicsPreset}, restore=finally");
            if (SessionProbeProject != null) parts.Add($"sessionProbeProject={SessionProbeProject}");
            if (RequireTargetPrepareCompletion) parts.Add("requireTargetPrepareCompletion=true");
            return string.Join(", ", parts);
        }

        public static string Usage =>
            "Usage:\n" +
            "  Shapez2AutomationRunner build\n" +
            "  Shapez2AutomationRunner session-ready [-Build] [-LaunchMode <Background|Foreground>] [-SkipMainMenu] [-GameArg <value> ...] -KeepGameOpen [-RequireTargetPrepareCompletion] [-StatusPath <absolute path>]\n" +
            "  Shapez2AutomationRunner session-ready -SessionProbeProject <absolute prebuilt .csproj> [-ArtifactsDir <path>] [-LaunchMode <Background|Foreground>]\n" +
            "  Shapez2AutomationRunner fixture-smoke [-Build] [-LaunchMode <Background|Foreground>]\n" +
            "  Shapez2AutomationRunner scenario <path> [-Build] [-LaunchMode <Background|Foreground>] [-GraphicsApi <Default|Vulkan|DirectX11|DirectX12>] [-KeepGameOpen]\n" +
            "  Shapez2AutomationRunner dry-run [path]\n" +
            "  Shapez2AutomationRunner list-scenarios [-ScenarioFilter <filter>] [-StatusPath <absolute path>]\n" +
            "  Default launch mode: Background on Windows, Foreground elsewhere (legacy alias: Steam).";

        private static bool ResolveLegacyMode(RunnerOptions options, out string error)
        {
            error = "";
            if (options.ListScenarios)
            {
                options.Mode = "list-scenarios";
                return true;
            }
            if (options.DryRunScenarios)
            {
                options.Mode = "dry-run";
                return true;
            }
            if (!string.IsNullOrWhiteSpace(options.ScenarioPath))
            {
                options.Mode = "scenario";
                options.DoTest = true;
                return true;
            }
            if (!string.IsNullOrWhiteSpace(options.ScenarioFilter))
            {
                options.Mode = "scenario-filter";
                options.DoTest = true;
                return true;
            }
            if (options.DoTest)
            {
                error = "-Test requires an explicit generic -Scenario; use fixture-smoke or session-ready";
                return false;
            }
            if (options.DoBuild)
            {
                options.Mode = "build";
                return true;
            }

            error = "no executable mode selected";
            return false;
        }

        private static bool TryReadCommonOptions(
            string[] args,
            int positionalCount,
            RunnerOptions options,
            out string error)
        {
            error = "";
            for (int i = positionalCount; i < args.Length; i++)
            {
                string arg = args[i];
                if (!arg.StartsWith("-", StringComparison.Ordinal))
                {
                    if (options.Mode == "dry-run" && options.ScenarioPath == null)
                    {
                        options.ScenarioPath = arg;
                        continue;
                    }
                    error = $"unexpected positional argument: {arg}";
                    return false;
                }
                if (!KnownOptions.Contains(arg))
                {
                    error = $"unknown option: {arg}";
                    return false;
                }

                if (arg.Equals("-Build", StringComparison.OrdinalIgnoreCase)) options.DoBuild = true;
                else if (arg.Equals("-Test", StringComparison.OrdinalIgnoreCase)) options.DoTest = true;
                else if (arg.Equals("-SkipMainMenu", StringComparison.OrdinalIgnoreCase)) options.SkipMainMenu = true;
                else if (arg.Equals("-RequireTargetPrepareCompletion", StringComparison.OrdinalIgnoreCase)) options.RequireTargetPrepareCompletion = true;
                else if (arg.Equals("-ListScenarios", StringComparison.OrdinalIgnoreCase)) options.ListScenarios = true;
                else if (arg.Equals("--allow-write", StringComparison.OrdinalIgnoreCase)) options.GraphicsAllowWrite = true;
                else if (arg.Equals("-GraphicsSmoke", StringComparison.OrdinalIgnoreCase)) options.GraphicsSmoke = true;
                else if (arg.Equals("-GraphicsInjectFailure", StringComparison.OrdinalIgnoreCase)) options.GraphicsInjectFailure = true;
                else if (arg.Equals("-KeepGameOpen", StringComparison.OrdinalIgnoreCase)) options.KeepGameOpen = true;
                else if (arg.Equals("-HandoffOnFailure", StringComparison.OrdinalIgnoreCase)) options.HandoffOnFailure = true;
                else if (arg.Equals("-DryRunScenarios", StringComparison.OrdinalIgnoreCase)) options.DryRunScenarios = true;
                else
                {
                    if (i + 1 >= args.Length)
                    {
                        error = $"missing value for {arg}";
                        return false;
                    }
                    string value = args[++i];
                    if (arg.Equals("-LaunchMode", StringComparison.OrdinalIgnoreCase)) options.LaunchMode = value;
                    else if (arg.Equals("-GameArg", StringComparison.OrdinalIgnoreCase)) options.rawGameArgs.Add(value);
                    else if (arg.Equals("-GraphicsPreset", StringComparison.OrdinalIgnoreCase)) options.GraphicsPreset = value;
                    else if (arg.Equals("-GraphicsApi", StringComparison.OrdinalIgnoreCase)) options.GraphicsApi = value;
                    else if (arg.Equals("-Scenario", StringComparison.OrdinalIgnoreCase)) options.ScenarioPath = value;
                    else if (arg.Equals("-ScenarioFilter", StringComparison.OrdinalIgnoreCase)) options.ScenarioFilter = value;
                    else if (arg.Equals("-ArtifactsDir", StringComparison.OrdinalIgnoreCase)) options.ArtifactsDir = value;
                    else if (arg.Equals("-StatusPath", StringComparison.OrdinalIgnoreCase)) options.StatusPath = value;
                    else if (arg.Equals("-SessionProbeProject", StringComparison.OrdinalIgnoreCase)) options.SessionProbeProject = value;
                    else if (arg.Equals("-SessionProbeTimeoutSeconds", StringComparison.OrdinalIgnoreCase)) {
                        if (!int.TryParse(value, out int seconds) || seconds < 1 || seconds > 600) { error = "-SessionProbeTimeoutSeconds must be 1..600"; return false; }
                        options.SessionProbeTimeoutSeconds = seconds;
                    }
                    else if (arg.Equals("-TimeoutScale", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double scale) || scale <= 0)
                        {
                            error = "-TimeoutScale must be a positive number";
                            return false;
                        }
                        options.TimeoutScale = scale;
                    }
                }
            }
            if (!new[] { "Default", "Vulkan", "DirectX11", "DirectX12" }
                    .Contains(options.GraphicsApi, StringComparer.OrdinalIgnoreCase))
            {
                error = "-GraphicsApi must be Default, Vulkan, DirectX11, or DirectX12";
                return false;
            }
            if (!string.IsNullOrWhiteSpace(options.StatusPath) && !Path.IsPathFullyQualified(options.StatusPath))
            {
                error = "-StatusPath must be an absolute path";
                return false;
            }
            return true;
        }
    }
}
