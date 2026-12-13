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

        static int Main(string[] args)
        {
            try { return Run(args); }
            catch (Exception error)
            {
                Console.Error.WriteLine($"Runner failed: {error.Message}");
                return 1;
            }
        }

        static int Run(string[] args)
        {
            if (!RunnerOptions.TryParse(args, out RunnerOptions options, out string optionsError))
            {
                Console.Error.WriteLine($"Error: {optionsError}");
                Console.Error.WriteLine(RunnerOptions.Usage);
                return 1;
            }

            bool doBuild = options.DoBuild;
            bool doTest = options.DoTest;
            TargetPrepareCompletionTracker.RunRegression();
            bool listScenarios = options.ListScenarios;
            string launchMode = options.LaunchMode;
            bool backgroundLaunch = launchMode.Equals("Background", StringComparison.OrdinalIgnoreCase);
            string graphicsApi = options.GraphicsApi;
            string? scenarioPath = options.ScenarioPath;
            s_scenarioFilter = options.ScenarioFilter;
            s_artifactsDir = options.ArtifactsDir;
            s_keepGameOpen = options.KeepGameOpen;
            s_dryRunScenarios = options.DryRunScenarios;
            s_timeoutScale = options.TimeoutScale;
            RunnerExecutionStatus? executionStatus = RunnerExecutionStatus.Create(
                options.StatusPath,
                options.DescribePlan(),
                options.Mode,
                options.GameArgs);

            Console.OutputEncoding = Encoding.UTF8;
            Console.WriteLine("Shapez2 C# Automation Runner started.");
            Console.WriteLine($"Execution plan: {options.DescribePlan()}");
            RunPlacementStateRegression();
            Console.WriteLine("Target-prepare completion tracker regression passed.");
            GraphicsSettingsScope.RunRegression();
            GraphicsEffectiveStateRegression.Run();
            Console.WriteLine("Graphics actual-state and restoration regressions passed.");

            if (listScenarios)
            {
                executionStatus?.SetPhase("offline-list-scenarios");
                ListScenarios(s_scenarioFilter);
                executionStatus?.Succeed("completed");
                return 0;
            }

            if (s_dryRunScenarios)
            {
                executionStatus?.SetPhase("offline-dry-run");
                try { ValidateScenarioFilesNoGame(scenarioPath, s_scenarioFilter); }
                catch (Exception error) { executionStatus?.Fail("offline-dry-run", error); throw; }
                executionStatus?.Succeed("completed");
                return 0;
            }

            // 1. Resolve environment paths
            Shapez2Automation.Shapez2EnvironmentPaths envPaths;
            try
            {
                envPaths = Shapez2Automation.GameInstallationPaths.ResolveAndApplyBuildEnvironment();
            }
            catch (InvalidOperationException error)
            {
                Console.Error.WriteLine($"Error: Missing Shapez 2 modding environment paths ({error.Message}). Please check Steam library installation.");
                executionStatus?.Fail("startup", error);
                return 1;
            }

            Console.WriteLine($"SPZ2_PATH: {envPaths.ManagedDirectory}");
            Console.WriteLine($"SPZ2_PERSISTENT: {envPaths.PersistentDataDirectory}");
            Console.WriteLine($"SPZ2_SHIFTER: {envPaths.ShapezShifterDllPath}");
            Console.WriteLine($"SPZ2_WORKSHOP_CONTENT: {envPaths.WorkshopContentDirectory}");

            // 2. dotnet build
            if (doBuild)
            {
                executionStatus?.SetPhase("build");
                Console.WriteLine("Building projects...");
                string slnDir = AppDomain.CurrentDomain.BaseDirectory;
                while (!string.IsNullOrEmpty(slnDir))
                {
                    if (Directory.Exists(Path.Combine(slnDir, "src")) && Directory.Exists(Path.Combine(slnDir, "tools")))
                    {
                        break;
                    }
                    var parent = Path.GetDirectoryName(slnDir);
                    if (parent == null || parent == slnDir)
                    {
                        slnDir = Directory.GetCurrentDirectory();
                        break;
                    }
                    slnDir = parent;
                }
                string[] projects = new[]
                {
                    Path.Combine(slnDir, "src", "Shapez2AutomationBridge", "Shapez2AutomationBridge.csproj")
                }
                .Where(File.Exists)
                .ToArray();

                if (projects.Length == 0)
                {
                    Console.Error.WriteLine($"No buildable projects found under {slnDir}");
                    executionStatus?.Fail("build", new InvalidOperationException("No buildable projects found."));
                    return 1;
                }

                foreach (var proj in projects)
                {
                    Console.WriteLine($"Running: dotnet build \"{proj}\"");
                    var psi = new ProcessStartInfo("dotnet", $"build \"{proj}\"")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    var buildProcess = Process.Start(psi);
                    if (buildProcess == null)
                    {
                        Console.Error.WriteLine($"dotnet build failed to start for {proj}");
                        executionStatus?.Fail("build", new InvalidOperationException($"dotnet build failed to start for {proj}"));
                        return 1;
                    }

                    if (!buildProcess.WaitForExit(300000))
                    {
                        try
                        {
                            buildProcess.Kill(entireProcessTree: true);
                        }
                        catch
                        {
                            // Ignore kill failures and fall through to the timeout error.
                        }

                        Console.Error.WriteLine($"dotnet build timed out after 5 minutes for {proj}");
                        executionStatus?.Fail("build", new TimeoutException($"dotnet build timed out for {proj}"));
                        return 1;
                    }

                    if (buildProcess.ExitCode != 0)
                    {
                        Console.Error.WriteLine($"dotnet build failed for {proj}");
                        executionStatus?.Fail("build", new InvalidOperationException($"dotnet build failed for {proj}"));
                        return 1;
                    }
                }
                Console.WriteLine("Build succeeded; candidate is isolated under artifacts/build-candidate. Install explicitly before launching it.");
            }

            if (!doTest)
            {
                executionStatus?.Succeed("completed");
                return 0;
            }

            // 3. Close existing game processes
            Console.WriteLine("Closing existing shapez 2 processes...");
            var existingProcesses = Process.GetProcessesByName("shapez 2");
            if (backgroundLaunch && existingProcesses.Length != 0)
                throw new InvalidOperationException("Background launch requires Shapez 2 to be closed.");
            foreach (var p in existingProcesses)
            {
                Console.WriteLine($"Closing shapez 2 pid={p.Id}...");
                p.CloseMainWindow();
                if (!p.WaitForExit(5000))
                {
                    Console.WriteLine($"Force killing shapez 2 pid={p.Id}...");
                    p.Kill();
                }
            }

            WaitForGameProcessesGone(timeoutSeconds: 15);

            string bridgeRoot = Path.Combine(envPaths.PersistentDataDirectory, "Shapez2AutomationBridge");
            ClearAutomationBridgeState(bridgeRoot);
            double liveRunTimeoutMinutes = LiveRunTimeoutMinutes * s_timeoutScale;
            s_liveDeadlineUtc = DateTime.UtcNow.AddMinutes(liveRunTimeoutMinutes);
            Console.WriteLine(
                $"Live run deadline: {s_liveDeadlineUtc.Value:O} " +
                $"({liveRunTimeoutMinutes:F1} minutes from launch preparation; timeoutScale={s_timeoutScale:F2}).");

            // 4. Set up Player.log monitoring
            string logPath = Path.Combine(envPaths.PersistentDataDirectory, "Player.log");
            long logStartByte = 0;
            if (File.Exists(logPath))
            {
                logStartByte = new FileInfo(logPath).Length;
            }
            Exception? terminalFailure = null;

            // 5. Start Shapez 2
            executionStatus?.SetPhase("launch-request");
            Console.WriteLine("Launching shapez 2...");
            GraphicsSettingsScope? graphicsScope = null;
            using BackgroundGameLaunch? backgroundWindow = backgroundLaunch
                ? new(executionStatus == null ? null : executionStatus.AddWarning)
                : null;
            Process? gameProcess = StartGame(launchMode, graphicsApi, options.GameArgs);
            executionStatus?.SetTrackedGameProcess(gameProcess);

            // 6. Observe startup and fixed-save readiness.
            int testExit = 1;
            try
            {
                bool gameProcessStarted = false;
                int missingProcessPolls = 0;
                DateTime gameProcessStartDeadline = CreateDeadline(GameProcessStartTimeoutSeconds);
                DateTime nextGameLaunchRetryUtc = DateTime.UtcNow.AddSeconds(15);
                int gameLaunchAttempts = 1;

                void PumpGameWindow()
                {
                    backgroundWindow?.KeepBehindForeground(gameProcess);
                    Thread.Sleep(1000);
                }

                if (options.DirectLoadTestSave)
                {
                    executionStatus?.SetPhase("waiting-direct-session");
                    Console.WriteLine("Waiting for direct test save load (skipping main menu)...");
                    string detectedGraphicsApi = "";
                    WaitForDirectLoadTargetSession(
                        bridgeRoot,
                        logPath,
                        ref logStartByte,
                        ref gameProcess,
                        backgroundWindow,
                        executionStatus,
                        backgroundLaunch,
                        graphicsApi,
                        ref detectedGraphicsApi,
                        "initial launch",
                        maxSeconds: 300,
                        requireTargetPrepareCompletion: options.RequireTargetPrepareCompletion);
                }
                else
                {
                    // 6a. Wait for main menu
                    executionStatus?.SetPhase("waiting-main-menu");
                    Console.WriteLine("Waiting for the game to reach main menu...");
                    DateTime menuDeadline = CreateDeadline(300);
                    bool menuReady = false;
                    int failCount = 0;
                    DateTime nextMenuProbeUtc = DateTime.MinValue;
                    DateTime nextStartupProgressUtc = DateTime.MinValue;
                    bool bridgeStateSeen = false;
                    string detectedGraphicsApi = "";

                    while (DateTime.UtcNow < menuDeadline)
                    {
                        var running = Process.GetProcessesByName("shapez 2");
                        if (running.Length > 0)
                        {
                            gameProcessStarted = true;
                            gameProcess = running[0];
                            executionStatus?.SetTrackedGameProcess(gameProcess);
                            missingProcessPolls = 0;
                        }

                        if (gameProcessStarted && running.Length == 0)
                        {
                            missingProcessPolls++;
                            if (missingProcessPolls >= 5)
                            {
                                throw new Exception("Game process remained absent during main menu wait.");
                            }
                        }
                        else if (!gameProcessStarted && DateTime.UtcNow >= gameProcessStartDeadline)
                        {
                            throw new Exception(
                                $"Shapez 2 process did not appear within {GameProcessStartTimeoutSeconds} seconds after launch.");
                        }
                        else if (!backgroundLaunch && !gameProcessStarted && DateTime.UtcNow >= nextGameLaunchRetryUtc)
                        {
                            gameLaunchAttempts++;
                            Console.WriteLine(
                                $"Shapez 2 process is still absent; retrying launch request (attempt {gameLaunchAttempts}).");
                            gameProcess = StartGame(launchMode, graphicsApi, options.GameArgs);
                            nextGameLaunchRetryUtc = DateTime.UtcNow.AddSeconds(15);
                        }

                        bool windowBehindForeground = backgroundWindow?.KeepBehindForeground(gameProcess) == true;

                        // Scan Player.log for fatal exceptions
                        if (gameProcessStarted)
                        {
                            ScanPlayerLogForErrors(logPath, ref logStartByte);
                            VerifyRequestedGraphicsApi(logPath, graphicsApi, ref detectedGraphicsApi);
                        }

                        if (!backgroundLaunch) Thread.Sleep(250);

                        bool stateSawMenuReady = false;
                        if (TryReadAutomationState(bridgeRoot, out JsonDocument? stateDoc) && stateDoc != null)
                        {
                            bridgeStateSeen = true;
                            using (stateDoc)
                            {
                                JsonElement state = stateDoc.RootElement;
                                bool stateMenuReady =
                                    state.TryGetProperty("mainMenuReady", out JsonElement mainMenuReadyProp) &&
                                    mainMenuReadyProp.GetBoolean();
                                stateSawMenuReady = stateMenuReady;
                                string currentMenuState =
                                    state.TryGetProperty("currentMainMenuState", out JsonElement menuStateProp)
                                        ? menuStateProp.GetString() ?? ""
                                        : "";
                                Console.WriteLine($"State: mainMenuReady={stateMenuReady}, currentMainMenuState={currentMenuState}");
                                if (stateMenuReady && currentMenuState == "HUDMenuMainState")
                                {
                                    menuReady = true;
                                    break;
                                }
                            }
                        }

                        if (DateTime.UtcNow >= nextStartupProgressUtc)
                        {
                            nextStartupProgressUtc = DateTime.UtcNow.AddSeconds(15);
                            long playerLogLength = File.Exists(logPath) ? new FileInfo(logPath).Length : 0;
                            Console.WriteLine(
                                $"Startup progress: processStarted={gameProcessStarted}, bridgeStateSeen={bridgeStateSeen}, " +
                                $"playerLogBytes={playerLogLength}");
                        }

                        if (!bridgeStateSeen || !stateSawMenuReady)
                        {
                            Thread.Sleep(backgroundLaunch && !windowBehindForeground ? BackgroundGameLaunch.WindowPollMilliseconds : 250);
                            continue;
                        }

                        if (DateTime.UtcNow < nextMenuProbeUtc)
                        {
                            Thread.Sleep(250);
                            continue;
                        }

                        nextMenuProbeUtc = DateTime.UtcNow.AddSeconds(10);
                        try
                        {
                            var values = new Dictionary<string, string>();
                            string cmdId = WriteCommand(bridgeRoot, "menu_status", values);
                            var response = WaitResponse(bridgeRoot, cmdId, 5.0);
                            failCount = 0;

                            if (response.RootElement.GetProperty("ok").GetBoolean())
                            {
                                var data = response.RootElement.GetProperty("data");
                                if (data.TryGetProperty("currentMainMenuState", out var stateProp) &&
                                    stateProp.GetString() == "HUDMenuMainState")
                                {
                                    menuReady = true;
                                    break;
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"Query menu-status returned exception: {ex.Message}");
                            failCount++;
                            if (failCount > 12)
                            {
                                throw new Exception(
                                    $"Automation bridge state exists but commands failed repeatedly. " +
                                    $"Game might be stuck on an error/mod-load-failure screen. {ex.Message}");
                            }
                        }
                    }

                    if (!menuReady)
                    {
                        throw new Exception("Timed out waiting for main menu.");
                    }

                    // 6b. Open test save game
                    WaitForTargetTestSaveAvailable(bridgeRoot, "initial launch", timeoutSeconds: 60);
                    OpenTargetTestSave(bridgeRoot, "initial launch");

                    // 6c. Wait for session loading
                    WaitForTargetTestSession(
                        bridgeRoot,
                        logPath,
                        ref logStartByte,
                        PumpGameWindow,
                        "initial launch",
                        maxSeconds: 300,
                        requireTargetPrepareCompletion: options.RequireTargetPrepareCompletion);
                }
                executionStatus?.SetPhase("target-session-ready");
                if (options.GraphicsPreset != null)
                {
                    graphicsScope = CreateGraphicsScope(bridgeRoot);
                    graphicsScope.Begin();
                    if (options.GraphicsSmoke) graphicsScope.CheckRejections();
                    if (options.GraphicsInjectFailure) throw new InvalidOperationException("graphics-smoke injected failure after verified minimal state");
                }

                backgroundWindow?.FinishStartup(gameProcess);

                if (string.Equals(options.Mode, "session-ready", StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine("Fixed test save is loaded; session-ready mode is ready.");
                    if (options.SessionProbeProject != null)
                        RunSessionProbe(options.SessionProbeProject, gameProcess, bridgeRoot, options.SessionProbeTimeoutSeconds);
                    graphicsScope?.Restore();
                    testExit = 0;
                    return testExit;
                }

                executionStatus?.SetPhase("live-steps");
                if (!string.IsNullOrWhiteSpace(scenarioPath))
                    RunScenarioFile(bridgeRoot, ResolveScenarioPath(scenarioPath));
                else if (!string.IsNullOrWhiteSpace(s_scenarioFilter))
                    RunScenarioFilter(bridgeRoot, s_scenarioFilter);
                else
                    throw new InvalidOperationException("A generic scenario or session-ready mode is required.");
                graphicsScope?.Restore();
                testExit = 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Error occurred during test execution: {ex.Message}");
                terminalFailure = ex;
                CaptureAutomaticFailureBundle(bridgeRoot, options.Mode);
                testExit = 1;
            }
            finally
            {
                executionStatus?.SetPhase("cleanup");
                backgroundWindow?.Dispose();
                if (graphicsScope != null)
                {
                    try { graphicsScope.Restore(); }
                    catch (Exception restoreError)
                    {
                        Console.Error.WriteLine($"Graphics restoration failed: {restoreError.Message}");
                        terminalFailure = terminalFailure == null ? restoreError : new AggregateException(terminalFailure, restoreError);
                        testExit = 1;
                    }
                }
                // Restore candidates folder if backup exists
                Console.WriteLine($"Cleaning up test environment (exit code: {testExit})...");
                if (s_keepGameOpen || options.HandoffOnFailure && testExit != 0)
                {
                    Console.WriteLine("Keeping the tracked game open under the explicit retention policy.");
                    if (options.HandoffOnFailure && testExit != 0) {
                        try { WriteFailureHandoff(gameProcess, bridgeRoot); }
                        catch (Exception handoffError) { terminalFailure = terminalFailure == null ? handoffError : new AggregateException(terminalFailure, handoffError); }
                    }
                }
                else
                {
                    if (options.GraphicsSmoke) CloseGraphicsSmokeWithoutSaving(gameProcess);
                    else CloseTrackedGameProcess(gameProcess, "final cleanup");
                }

                if (string.Equals(options.Mode, "session-ready", StringComparison.OrdinalIgnoreCase) && testExit == 0)
                {
                    executionStatus?.Succeed("session-ready");
                }
            }

            if (testExit == 0)
            {
                executionStatus?.Succeed("completed");
            }
            else
            {
                executionStatus?.Fail("failed", terminalFailure ?? new InvalidOperationException("Runner failed without a captured exception."));
            }
            return testExit;
        }
    }
}
