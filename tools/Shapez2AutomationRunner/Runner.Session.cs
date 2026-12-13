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
        private static TargetSaveIdentity? s_openedTestSave;
        private static string? s_scenarioFilter;
        private static string? s_artifactsDir;
        private static bool s_keepGameOpen;
        private static double s_timeoutScale = 1.0;
        private const int InteractionCameraZoom = 180;

        static void WaitForGameProcessesGone(double timeoutSeconds)
        {
            DateTime deadline = CreateDeadline(timeoutSeconds);
            int stableSamples = 0;
            while (DateTime.UtcNow < deadline)
            {
                if (Process.GetProcessesByName("shapez 2").Length == 0)
                {
                    stableSamples++;
                    if (stableSamples >= 3)
                    {
                        Console.WriteLine("Shapez 2 process exit is stable.");
                        return;
                    }
                }
                else
                {
                    stableSamples = 0;
                }

                Thread.Sleep(200);
            }

            throw new Exception("timed out waiting for Shapez 2 processes to exit");
        }

        static void CloseTrackedGameProcess(Process? gameProcess, string phase)
        {
            if (gameProcess == null)
            {
                throw new InvalidOperationException($"Cannot close Shapez 2 during {phase}: no tracked process identity is available.");
            }
            if (gameProcess.HasExited)
            {
                Console.WriteLine($"Tracked Shapez 2 pid={gameProcess.Id} already exited during {phase}.");
                return;
            }
            Console.WriteLine($"Closing tracked Shapez 2 pid={gameProcess.Id} during {phase}...");
            gameProcess.CloseMainWindow();
            if (!gameProcess.WaitForExit(5000))
            {
                Console.WriteLine($"Force killing tracked Shapez 2 pid={gameProcess.Id} during {phase}...");
                gameProcess.Kill(entireProcessTree: true);
                if (!gameProcess.WaitForExit(5000))
                {
                    throw new InvalidOperationException($"Tracked Shapez 2 pid={gameProcess.Id} did not exit after forced kill during {phase}.");
                }
            }
            Console.WriteLine($"Tracked Shapez 2 pid={gameProcess.Id} exited during {phase}.");
        }

        static string FindShapez2Executable()
        {
            return Shapez2Automation.GameInstallationPaths.FindGameExecutable()
                ?? throw new Exception("shapez 2.exe was not found for background launch");
        }

        static Process? StartGame(string launchMode, string graphicsApi, IReadOnlyList<string> gameArgs)
        {
            string graphicsArgument = graphicsApi.ToLowerInvariant() switch
            {
                "vulkan" => "-force-vulkan",
                "directx11" => "-force-d3d11",
                "directx12" => "-force-d3d12",
                _ => ""
            };

            if (launchMode.Equals("Background", StringComparison.OrdinalIgnoreCase))
            {
                return BackgroundGameLaunch.Start(graphicsArgument, gameArgs, FindShapez2Executable);
            }

            if (launchMode.Equals("Foreground", StringComparison.OrdinalIgnoreCase) ||
                launchMode.Equals("Steam", StringComparison.OrdinalIgnoreCase))
            {
                if (gameArgs.Count != 0)
                    throw new ArgumentException("Game arguments are supported only with Background launch; Steam URL argument encoding is not verified.");
                string uri = string.IsNullOrWhiteSpace(graphicsArgument)
                    ? "steam://rungameid/2162800"
                    : $"steam://run/2162800//{graphicsArgument}/";
                Console.WriteLine(
                    string.IsNullOrWhiteSpace(graphicsArgument)
                        ? "Starting via Steam app id 2162800 in foreground mode..."
                        : $"Starting via Steam app id 2162800 in foreground mode with {graphicsArgument}...");
                Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
                return null;
            }

            throw new ArgumentException($"Unsupported launch mode '{launchMode}'. Expected Background or Foreground.");
        }

        static void VerifyRequestedGraphicsApi(
            string logPath,
            string requestedGraphicsApi,
            ref string detectedGraphicsApi)
        {
            if (!string.IsNullOrWhiteSpace(detectedGraphicsApi) || !File.Exists(logPath))
            {
                return;
            }

            string log;
            try
            {
                using var stream = new FileStream(
                    logPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                log = reader.ReadToEnd();
            }
            catch (IOException)
            {
                return;
            }
            if (log.IndexOf("Vulkan:", StringComparison.OrdinalIgnoreCase) >= 0 ||
                log.IndexOf("Vulkan API", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                detectedGraphicsApi = "Vulkan";
            }
            else if (Regex.IsMatch(log, @"Direct3D:\s*\r?\n\s*Version:\s*Direct3D 12", RegexOptions.IgnoreCase))
            {
                detectedGraphicsApi = "DirectX12";
            }
            else if (Regex.IsMatch(log, @"Direct3D:\s*\r?\n\s*Version:\s*Direct3D 11", RegexOptions.IgnoreCase))
            {
                detectedGraphicsApi = "DirectX11";
            }
            else
            {
                return;
            }

            Console.WriteLine($"Detected graphics API from Player.log: {detectedGraphicsApi}");
            if (!requestedGraphicsApi.Equals("Default", StringComparison.OrdinalIgnoreCase) &&
                !requestedGraphicsApi.Equals(detectedGraphicsApi, StringComparison.OrdinalIgnoreCase))
            {
                throw new Exception(
                    $"Graphics API mismatch: requested {requestedGraphicsApi}, detected {detectedGraphicsApi}");
            }
        }

        static void WaitForTargetTestSaveAvailable(
            string bridgeRoot,
            string phaseLabel,
            double timeoutSeconds)
        {
            Console.WriteLine($"Waiting for target test save to become available ({phaseLabel})...");
            DateTime deadline = CreateDeadline(timeoutSeconds);
            DateTime nextProgressUtc = DateTime.UtcNow.AddSeconds(10);
            string lastMenuState = "not observed";

            while (DateTime.UtcNow < deadline)
            {
                string cmdId = WriteCommand(bridgeRoot, "menu_status", new Dictionary<string, string>());
                using JsonDocument response = WaitResponse(bridgeRoot, cmdId, 5);
                JsonElement root = response.RootElement;
                if (root.GetProperty("ok").GetBoolean() &&
                    root.TryGetProperty("data", out JsonElement data))
                {
                    lastMenuState = GetStringOrEmpty(data, "currentMainMenuState");
                    if (GetBoolOrFalse(data, "targetTestSaveAvailable") &&
                        string.Equals(lastMenuState, "HUDMenuMainState", StringComparison.Ordinal))
                    {
                        Console.WriteLine($"Target test save available ({phaseLabel}).");
                        return;
                    }
                }

                if (DateTime.UtcNow >= nextProgressUtc)
                {
                    nextProgressUtc = DateTime.UtcNow.AddSeconds(10);
                    Console.WriteLine(
                        $"Still waiting for target test save ({phaseLabel}): menuState={lastMenuState}");
                }
                Thread.Sleep(250);
            }

            throw new Exception(
                $"timed out waiting for target test save availability ({phaseLabel}); menuState={lastMenuState}");
        }

        static int? FindIslandIdAt(string bridgeRoot, int x, int y, int z, int limit)
        {
            JsonDocument response = RunBridgeCommand(
                bridgeRoot,
                "list islands",
                "list_islands",
                new Dictionary<string, string> { { "limit", limit.ToString() } },
                timeoutSeconds: 10);
            foreach (JsonElement item in response.RootElement.GetProperty("data").GetProperty("items").EnumerateArray())
            {
                if (item.GetProperty("x").GetInt32() == x &&
                    item.GetProperty("y").GetInt32() == y &&
                    item.GetProperty("z").GetInt32() == z)
                {
                    return item.GetProperty("id").GetInt32();
                }
            }

            return null;
        }

        static IReadOnlyList<FixtureOperationExpectation> GetExpectedOperationRequirements(
            AlignmentFixtureTemplate fixture)
        {
            if (fixture.ExpectedOperations.Count > 0)
            {
                return fixture.ExpectedOperations;
            }

            if (!string.IsNullOrWhiteSpace(fixture.ExpectedOperationKind))
            {
                return new[]
                {
                    new FixtureOperationExpectation
                    {
                        Kind = fixture.ExpectedOperationKind,
                        Ratio = fixture.ExpectedRatio
                    }
                };
            }

            return Array.Empty<FixtureOperationExpectation>();
        }

        static void OpenTargetTestSave(string bridgeRoot, string phaseLabel)
        {
            s_openedTestSave=null;
            Console.WriteLine($"Loading test save game ({phaseLabel})...");
            var openSaveVals = new Dictionary<string, string> { { "allowWrite", "true" } };
            string openSaveCmd = WriteCommand(bridgeRoot, "open_test_save", openSaveVals);
            using JsonDocument openSaveResp = WaitResponse(bridgeRoot, openSaveCmd, 10.0);
            JsonElement root = openSaveResp.RootElement;
            bool ok = root.GetProperty("ok").GetBoolean();
            string message = root.TryGetProperty("message", out JsonElement messageProp)
                ? messageProp.GetString() ?? ""
                : "";
            if (!ok)
            {
                throw new Exception($"Failed to send open-test-save command ({phaseLabel}): {message}");
            }

            if (root.TryGetProperty("data", out JsonElement data))
            {
                string name = GetStringOrEmpty(data, "name");
                string path = GetStringOrEmpty(data, "path");
                s_openedTestSave=TargetSaveIdentity.FromOpenResult(name,path);
                int snapshot = data.TryGetProperty("snapshotIndex", out JsonElement snapshotProp) &&
                    snapshotProp.TryGetInt32(out int parsedSnapshot)
                        ? parsedSnapshot
                        : -1;
                Console.WriteLine(
                    $"Open-test-save accepted ({phaseLabel}): message={message}, name={name}, " +
                    $"snapshotIndex={snapshot}, path={path}");
            }
            else
            {
                Console.WriteLine($"Open-test-save accepted ({phaseLabel}): message={message}");
            }
        }

        static void WaitForTargetTestSession(
            string bridgeRoot,
            string logPath,
            ref long logStartByte,
            Action pumpGameWindow,
            string phaseLabel,
            int maxSeconds,
            bool requireTargetPrepareCompletion = false)
        {
            Console.WriteLine($"Waiting for target test session ({phaseLabel})...");
            DateTime deadline = CreateDeadline(maxSeconds);
            DateTime nextStatusProbeUtc = DateTime.MinValue;
            DateTime? firstWrongSessionUtc = null;
            DateTime? targetPrepareCompletedUtc = null;
            DateTime? legacyTargetInitStartedUtc = null;
            DateTime? legacyTargetInitCompletedUtc = null;
            TargetSaveIdentity target=s_openedTestSave ?? throw new InvalidOperationException("accepted-test-save-identity-required");
            string requiredSaveName=target.Name;
            var prepareTracker = new TargetPrepareCompletionTracker(target.Name,target.Id);
            BridgeStateSnapshot? lastPrintedState = null;
            int failCount = 0;
            DateTime lastOpenAttemptUtc = DateTime.UtcNow;
            int openRetryCount = 0;

            while (DateTime.UtcNow < deadline)
            {
                if (Process.GetProcessesByName("shapez 2").Length == 0)
                {
                    throw new Exception($"Game process terminated unexpectedly during session loading ({phaseLabel}).");
                }

                if (File.Exists(logPath) && new FileInfo(logPath).Length < logStartByte)
                {
                    prepareTracker.ResetForLogRotation();
                    targetPrepareCompletedUtc = null;
                }
                string newLogContent = ReadPlayerLogDeltaAndScanFatal(logPath, ref logStartByte);
                if (!string.IsNullOrEmpty(newLogContent))
                {
                    bool wasStarted = prepareTracker.TargetInitializationStarted;
                    bool wasCompleted = prepareTracker.TargetPrepareCompleted;
                    prepareTracker.Feed(newLogContent);
                    if (!wasStarted && prepareTracker.TargetInitializationStarted)
                    {
                        Console.WriteLine($"Player.log ({phaseLabel}): target test save initialization started.");
                    }
                    if (!wasCompleted && prepareTracker.TargetPrepareCompleted)
                    {
                        targetPrepareCompletedUtc = DateTime.UtcNow;
                        Console.WriteLine($"Player.log ({phaseLabel}): target test save Prepare completed.");
                    }
                    if (!requireTargetPrepareCompletion)
                    {
                        if (legacyTargetInitStartedUtc == null &&
                            newLogContent.Contains("Core:: Stage 4 - Init existing savegame", StringComparison.OrdinalIgnoreCase) &&
                            (newLogContent.Contains(requiredSaveName, StringComparison.OrdinalIgnoreCase) || newLogContent.Contains(target.Id,StringComparison.OrdinalIgnoreCase)))
                        {
                            legacyTargetInitStartedUtc = DateTime.UtcNow;
                            Console.WriteLine($"Player.log ({phaseLabel}): target test save initialization started.");
                        }
                        if (legacyTargetInitStartedUtc != null && legacyTargetInitCompletedUtc == null &&
                            newLogContent.Contains("GameSessionOrchestrator::Init took", StringComparison.OrdinalIgnoreCase))
                        {
                            legacyTargetInitCompletedUtc = DateTime.UtcNow;
                            Console.WriteLine($"Player.log ({phaseLabel}): target test save initialization completed.");
                        }
                    }
                }

                pumpGameWindow();

                BridgeStateSnapshot? state = ReadBridgeStateSnapshot(bridgeRoot);
                if (state != null)
                {
                    if (!BridgeStateSnapshot.EqualsForLogging(lastPrintedState, state))
                    {
                        Console.WriteLine(
                            $"State ({phaseLabel}): phase={state.Phase}, mainMenuReady={state.MainMenuReady}, " +
                            $"currentMainMenuState={state.CurrentMainMenuState}, sessionReady={state.SessionReady}, " +
                            $"savegameName={state.SavegameName}, targetTestSaveLoaded={state.TargetTestSaveLoaded}, " +
                            $"writeCommandsAllowed={state.WriteCommandsAllowed}");
                        lastPrintedState = state;
                    }

                    if (prepareTracker.IsQualifiedReady(state.SessionReady, state.TargetTestSaveLoaded,
                            state.WriteCommandsAllowed, requireTargetPrepareCompletion))
                    {
                        Console.WriteLine($"Target test session ready ({phaseLabel}).");
                        return;
                    }

                    if (state.SessionReady && !state.TargetTestSaveLoaded)
                    {
                        bool targetInitializationInProgress = requireTargetPrepareCompletion
                            ? prepareTracker.TargetInitializationStarted && !prepareTracker.TargetPrepareCompleted
                            : legacyTargetInitStartedUtc != null && legacyTargetInitCompletedUtc == null;
                        if (targetInitializationInProgress)
                        {
                            firstWrongSessionUtc = null;
                        }
                        else
                        {
                            firstWrongSessionUtc ??= DateTime.UtcNow;
                            TimeSpan wrongSessionAge = DateTime.UtcNow - firstWrongSessionUtc.Value;
                            if (wrongSessionAge > TimeSpan.FromSeconds(ScaleTimeout(60)))
                            {
                                throw new Exception(
                                    $"Loaded a non-target session while waiting for test save ({phaseLabel}): " +
                                    $"savegameName={state.SavegameName}, phase={state.Phase}.");
                            }
                        }
                    }
                    else
                    {
                        firstWrongSessionUtc = null;
                    }

                }

                DateTime? completedUtc = requireTargetPrepareCompletion
                    ? targetPrepareCompletedUtc
                    : legacyTargetInitCompletedUtc;
                if (completedUtc != null &&
                    DateTime.UtcNow - completedUtc.Value > TimeSpan.FromSeconds(ScaleTimeout(120)) &&
                    (state == null || !state.SessionReady || !state.TargetTestSaveLoaded || !state.WriteCommandsAllowed))
                {
                    throw new Exception(
                        $"Target test save Prepare completed, but automation bridge did not become command-ready ({phaseLabel}).");
                }

                bool shouldProbeMenu =
                    state != null &&
                    state.MainMenuReady &&
                    !state.SessionReady &&
                    // The persisted menu state remains stale while the main
                    // thread initializes a large save. Keep observing log/state
                    // under the existing deadline instead of accumulating menu
                    // request timeouts and aborting an evidenced initialization.
                    (requireTargetPrepareCompletion
                        ? !prepareTracker.TargetInitializationStarted || prepareTracker.TargetPrepareCompleted
                        : legacyTargetInitStartedUtc == null || legacyTargetInitCompletedUtc != null);
                bool shouldProbeStatus =
                    !shouldProbeMenu &&
                    (requireTargetPrepareCompletion
                        ? prepareTracker.TargetPrepareCompleted || (state != null && state.SessionReady)
                        : legacyTargetInitCompletedUtc != null || (state != null && state.SessionReady));
                bool menuStuckInMainState =
                    shouldProbeMenu &&
                    string.Equals(state?.CurrentMainMenuState, "HUDMenuMainState", StringComparison.Ordinal) &&
                    !prepareTracker.TargetInitializationStarted &&
                    legacyTargetInitStartedUtc == null;
                if (menuStuckInMainState && openRetryCount < 5 && DateTime.UtcNow - lastOpenAttemptUtc >= TimeSpan.FromSeconds(5))
                {
                    openRetryCount++;
                    lastOpenAttemptUtc = DateTime.UtcNow;
                    Console.WriteLine($"Main menu remained in HUDMenuMainState without fading out ({phaseLabel}); retrying open_test_save ({openRetryCount}/5)...");
                    OpenTargetTestSave(bridgeRoot, $"{phaseLabel}-retry-{openRetryCount}");
                    nextStatusProbeUtc = DateTime.UtcNow.AddSeconds(5);
                }
                if ((shouldProbeMenu || shouldProbeStatus) && DateTime.UtcNow >= nextStatusProbeUtc)
                {
                    nextStatusProbeUtc = DateTime.UtcNow.AddSeconds(10);
                    try
                    {
                        string op = shouldProbeMenu ? "menu_status" : "status";
                        string cmdId = WriteCommand(bridgeRoot, op, new Dictionary<string, string>());
                        using JsonDocument response = WaitResponse(bridgeRoot, cmdId, 5.0);
                        failCount = 0;

                        if (response.RootElement.GetProperty("ok").GetBoolean() &&
                            response.RootElement.TryGetProperty("data", out JsonElement data))
                        {
                            if (shouldProbeMenu)
                            {
                                Console.WriteLine(
                                    $"Menu status ({phaseLabel}): currentMainMenuState={GetStringOrEmpty(data, "currentMainMenuState")}, " +
                                    $"backgroundSavegameName={GetStringOrEmpty(data, "backgroundSavegameName")}, " +
                                    $"targetTestSaveAvailable={GetBoolOrFalse(data, "targetTestSaveAvailable")}");
                            }
                            else
                            {
                                bool sessReady = GetBoolOrFalse(data, "sessionReady");
                                string saveName = GetStringOrEmpty(data, "savegameName");
                                bool testLoaded = GetBoolOrFalse(data, "targetTestSaveLoaded");
                                bool writeAllowed = GetBoolOrFalse(data, "writeCommandsAllowed");
                                Console.WriteLine(
                                    $"Status ({phaseLabel}): sessionReady={sessReady}, savegameName={saveName}, " +
                                    $"targetTestSaveLoaded={testLoaded}, writeCommandsAllowed={writeAllowed}");
                                if (prepareTracker.IsQualifiedReady(sessReady, testLoaded, writeAllowed,
                                        requireTargetPrepareCompletion))
                                {
                                    Console.WriteLine($"Target test session ready via status ({phaseLabel}).");
                                    return;
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Query status returned exception ({phaseLabel}): {ex.Message}");
                        failCount++;
                        if (failCount > 6)
                        {
                            throw new Exception(
                                $"Automation bridge failed to respond during session loading ({phaseLabel}). {ex.Message}");
                        }
                    }
                }
            }

            throw new Exception($"Timed out waiting for target test save session ({phaseLabel}).");
        }

        static void WaitForDirectLoadTargetSession(
            string bridgeRoot,
            string logPath,
            ref long logStartByte,
            ref Process? gameProcess,
            BackgroundGameLaunch? backgroundWindow,
            RunnerExecutionStatus? executionStatus,
            bool backgroundLaunch,
            string graphicsApi,
            ref string detectedGraphicsApi,
            string phaseLabel,
            int maxSeconds,
            bool requireTargetPrepareCompletion)
        {
            DateTime deadline = CreateDeadline(maxSeconds);
            DateTime gameProcessStartDeadline = CreateDeadline(GameProcessStartTimeoutSeconds);
            DateTime nextStatusProbeUtc = DateTime.MinValue;
            DateTime nextStartupProgressUtc = DateTime.MinValue;
            DateTime? firstWrongSessionUtc = null;
            DateTime? targetPrepareCompletedUtc = null;
            bool gameProcessStarted = gameProcess != null;
            int missingProcessPolls = 0;
            bool bridgeStateSeen = false;
            int failCount = 0;
            string? observedSaveName = null;
            string? observedSavePath = null;
            var pendingLogFragment = new StringBuilder();
            var bufferedLogLines = new List<string>();
            TargetPrepareCompletionTracker? prepareTracker = null;
            BridgeStateSnapshot? lastPrintedState = null;

            while (DateTime.UtcNow < deadline)
            {
                var running = Process.GetProcessesByName("shapez 2");
                if (running.Length > 0)
                {
                    gameProcessStarted = true;
                    if (gameProcess == null || gameProcess.HasExited || gameProcess.Id != running[0].Id)
                    {
                        gameProcess = running[0];
                        executionStatus?.SetTrackedGameProcess(gameProcess);
                    }
                    missingProcessPolls = 0;
                }

                if (gameProcessStarted && running.Length == 0)
                {
                    missingProcessPolls++;
                    if (missingProcessPolls >= 5)
                    {
                        throw new Exception($"Game process remained absent during direct session loading ({phaseLabel}).");
                    }
                }
                else if (!gameProcessStarted && DateTime.UtcNow >= gameProcessStartDeadline)
                {
                    throw new Exception(
                        $"Shapez 2 process did not appear within {GameProcessStartTimeoutSeconds} seconds after launch.");
                }

                bool windowBehindForeground = backgroundWindow?.KeepBehindForeground(gameProcess) == true;

                if (gameProcessStarted)
                {
                    if (File.Exists(logPath) && new FileInfo(logPath).Length < logStartByte)
                    {
                        bufferedLogLines.Clear();
                        pendingLogFragment.Clear();
                        prepareTracker?.ResetForLogRotation();
                        targetPrepareCompletedUtc = null;
                    }

                    string newLogContent = ReadPlayerLogDeltaAndScanFatal(logPath, ref logStartByte);
                    VerifyRequestedGraphicsApi(logPath, graphicsApi, ref detectedGraphicsApi);
                    if (!string.IsNullOrEmpty(newLogContent))
                    {
                        foreach (string line in DrainCompleteLines(pendingLogFragment, newLogContent))
                        {
                            if (line.Contains(DirectTestSaveBootPolicy.RejectedLogPrefix, StringComparison.Ordinal) ||
                                line.Contains(DirectTestSaveBootPolicy.FailedLogPrefix, StringComparison.Ordinal))
                            {
                                throw new Exception($"Direct test save boot failed ({phaseLabel}): {line}");
                            }

                            if (DirectTestSaveBootPolicy.TryParseStartingLog(line, out string logSaveName, out _, out string logSavePath))
                            {
                                observedSaveName ??= logSaveName;
                                observedSavePath ??= logSavePath;
                            }

                            if (prepareTracker == null)
                            {
                                bufferedLogLines.Add(line);
                            }
                            else
                            {
                                FeedTrackerLine(prepareTracker, line, phaseLabel, ref targetPrepareCompletedUtc);
                            }
                        }
                    }
                }

                BridgeStateSnapshot? state = ReadBridgeStateSnapshot(bridgeRoot);
                if (state != null)
                {
                    bridgeStateSeen = true;
                    if (!BridgeStateSnapshot.EqualsForLogging(lastPrintedState, state))
                    {
                        Console.WriteLine(
                            $"State ({phaseLabel}): phase={state.Phase}, mainMenuReady={state.MainMenuReady}, " +
                            $"currentMainMenuState={state.CurrentMainMenuState}, sessionReady={state.SessionReady}, " +
                            $"savegameName={state.SavegameName}, directLoadActive={state.DirectLoadActive}, " +
                            $"targetTestSaveLoaded={state.TargetTestSaveLoaded}, writeCommandsAllowed={state.WriteCommandsAllowed}");
                        lastPrintedState = state;
                    }

                    if (!string.IsNullOrWhiteSpace(state.DirectLoadFailureReason))
                    {
                        throw new Exception(
                            $"Direct test save boot failed ({phaseLabel}): reason={state.DirectLoadFailureReason}, phase={state.Phase}");
                    }

                    if (state.MainMenuReady ||
                        !string.IsNullOrEmpty(state.CurrentMainMenuState) ||
                        string.Equals(state.Phase, "main-menu-initializing", StringComparison.Ordinal) ||
                        string.Equals(state.Phase, "main-menu-ready", StringComparison.Ordinal))
                    {
                        throw new Exception(
                            $"Direct test save boot fell back to main menu ({phaseLabel}): phase={state.Phase}, " +
                            $"mainMenuReady={state.MainMenuReady}, currentMainMenuState={state.CurrentMainMenuState}");
                    }

                    if (!string.IsNullOrWhiteSpace(state.SavegameName) && !string.IsNullOrWhiteSpace(state.DirectLoadSavePath))
                    {
                        observedSaveName ??= state.SavegameName;
                        observedSavePath ??= state.DirectLoadSavePath;
                    }
                }

                if (prepareTracker == null &&
                    !string.IsNullOrWhiteSpace(observedSaveName) &&
                    !string.IsNullOrWhiteSpace(observedSavePath))
                {
                    TargetSaveIdentity target = TargetSaveIdentity.FromOpenResult(observedSaveName, observedSavePath);
                    s_openedTestSave = target;
                    prepareTracker = new TargetPrepareCompletionTracker(target.Name, target.Id);
                    Console.WriteLine(
                        $"Direct load target save accepted ({phaseLabel}): name={target.Name}, id={target.Id}, path={observedSavePath}");
                    if (bufferedLogLines.Count > 0)
                    {
                        foreach (string bufferedLine in bufferedLogLines)
                        {
                            FeedTrackerLine(prepareTracker, bufferedLine, phaseLabel, ref targetPrepareCompletedUtc);
                        }
                        bufferedLogLines.Clear();
                    }
                }

                if (state != null &&
                    prepareTracker != null &&
                    prepareTracker.IsQualifiedReady(state.SessionReady, state.TargetTestSaveLoaded, state.WriteCommandsAllowed,
                        requireTargetPrepareCompletion))
                {
                    if (VerifyReadyViaStatus(bridgeRoot, phaseLabel, prepareTracker, requireTargetPrepareCompletion, ref failCount))
                    {
                        Console.WriteLine($"Target test session ready via direct load ({phaseLabel}).");
                        return;
                    }
                }

                if (state != null && state.SessionReady && !state.TargetTestSaveLoaded)
                {
                    bool targetInitializationInProgress =
                        prepareTracker != null &&
                        prepareTracker.TargetInitializationStarted &&
                        !prepareTracker.TargetPrepareCompleted;
                    if (targetInitializationInProgress)
                    {
                        firstWrongSessionUtc = null;
                    }
                    else
                    {
                        firstWrongSessionUtc ??= DateTime.UtcNow;
                        if (DateTime.UtcNow - firstWrongSessionUtc.Value > TimeSpan.FromSeconds(ScaleTimeout(60)))
                        {
                            throw new Exception(
                                $"Loaded a non-target session while waiting for direct test save ({phaseLabel}): " +
                                $"savegameName={state.SavegameName}, phase={state.Phase}.");
                        }
                    }
                }
                else
                {
                    firstWrongSessionUtc = null;
                }

                if (targetPrepareCompletedUtc != null &&
                    DateTime.UtcNow - targetPrepareCompletedUtc.Value > TimeSpan.FromSeconds(ScaleTimeout(120)) &&
                    (state == null || !state.SessionReady || !state.TargetTestSaveLoaded || !state.WriteCommandsAllowed))
                {
                    throw new Exception(
                        $"Target test save Prepare completed, but automation bridge did not become command-ready ({phaseLabel}).");
                }

                if (DateTime.UtcNow >= nextStartupProgressUtc)
                {
                    nextStartupProgressUtc = DateTime.UtcNow.AddSeconds(15);
                    long playerLogLength = File.Exists(logPath) ? new FileInfo(logPath).Length : 0;
                    Console.WriteLine(
                        $"Direct startup progress: processStarted={gameProcessStarted}, bridgeStateSeen={bridgeStateSeen}, " +
                        $"targetIdentified={prepareTracker != null}, playerLogBytes={playerLogLength}");
                }

                bool shouldProbeStatus =
                    state != null &&
                    prepareTracker != null &&
                    (prepareTracker.TargetPrepareCompleted || state.SessionReady);
                if (shouldProbeStatus && DateTime.UtcNow >= nextStatusProbeUtc)
                {
                    nextStatusProbeUtc = DateTime.UtcNow.AddSeconds(10);
                    if (VerifyReadyViaStatus(bridgeRoot, phaseLabel, prepareTracker!, requireTargetPrepareCompletion, ref failCount))
                    {
                        Console.WriteLine($"Target test session ready via direct load status ({phaseLabel}).");
                        return;
                    }
                }

                Thread.Sleep(backgroundLaunch && !windowBehindForeground ? BackgroundGameLaunch.WindowPollMilliseconds : 250);
            }

            throw new Exception($"Timed out waiting for direct test save session ({phaseLabel}).");
        }

        private static List<string> DrainCompleteLines(StringBuilder pendingFragment, string delta)
        {
            var lines = new List<string>();
            foreach (char ch in delta)
            {
                if (ch == '\n')
                {
                    lines.Add(pendingFragment.ToString().TrimEnd('\r'));
                    pendingFragment.Clear();
                }
                else
                {
                    pendingFragment.Append(ch);
                }
            }
            return lines;
        }

        private static void FeedTrackerLine(
            TargetPrepareCompletionTracker tracker,
            string line,
            string phaseLabel,
            ref DateTime? targetPrepareCompletedUtc)
        {
            bool wasStarted = tracker.TargetInitializationStarted;
            bool wasCompleted = tracker.TargetPrepareCompleted;
            tracker.Feed(line + "\n");
            if (!wasStarted && tracker.TargetInitializationStarted)
            {
                Console.WriteLine($"Player.log ({phaseLabel}): target test save initialization started.");
            }
            if (!wasCompleted && tracker.TargetPrepareCompleted)
            {
                targetPrepareCompletedUtc = DateTime.UtcNow;
                Console.WriteLine($"Player.log ({phaseLabel}): target test save Prepare completed.");
            }
        }

        private static bool VerifyReadyViaStatus(
            string bridgeRoot,
            string phaseLabel,
            TargetPrepareCompletionTracker prepareTracker,
            bool requireTargetPrepareCompletion,
            ref int failCount)
        {
            try
            {
                string cmdId = WriteCommand(bridgeRoot, "status", new Dictionary<string, string>());
                using JsonDocument response = WaitResponse(bridgeRoot, cmdId, 5.0);
                failCount = 0;

                if (response.RootElement.GetProperty("ok").GetBoolean() &&
                    response.RootElement.TryGetProperty("data", out JsonElement data))
                {
                    bool sessReady = GetBoolOrFalse(data, "sessionReady");
                    string saveName = GetStringOrEmpty(data, "savegameName");
                    bool testLoaded = GetBoolOrFalse(data, "targetTestSaveLoaded");
                    bool writeAllowed = GetBoolOrFalse(data, "writeCommandsAllowed");
                    Console.WriteLine(
                        $"Status ({phaseLabel}): sessionReady={sessReady}, savegameName={saveName}, " +
                        $"targetTestSaveLoaded={testLoaded}, writeCommandsAllowed={writeAllowed}");
                    return prepareTracker.IsQualifiedReady(sessReady, testLoaded, writeAllowed, requireTargetPrepareCompletion);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Query status returned exception ({phaseLabel}): {ex.Message}");
                failCount++;
                if (failCount > 6)
                {
                    throw new Exception(
                        $"Automation bridge failed to respond during direct session loading ({phaseLabel}). {ex.Message}");
                }
            }

            return false;
        }

        static BridgeStateSnapshot? ReadBridgeStateSnapshot(string bridgeRoot)
        {
            if (!TryReadAutomationState(bridgeRoot, out JsonDocument? doc) || doc == null)
            {
                return null;
            }

            using (doc)
            {
                JsonElement root = doc.RootElement;
                return new BridgeStateSnapshot
                {
                    Phase = GetStringOrEmpty(root, "phase"),
                    MainMenuReady = GetBoolOrFalse(root, "mainMenuReady"),
                    CurrentMainMenuState = GetStringOrEmpty(root, "currentMainMenuState"),
                    SessionReady = GetBoolOrFalse(root, "sessionReady"),
                    SavegameName = GetStringOrEmpty(root, "savegameName"),
                    DirectLoadActive = GetBoolOrFalse(root, "directLoadActive"),
                    DirectLoadSaveUid = GetStringOrEmpty(root, "directLoadSaveUid"),
                    DirectLoadSavePath = GetStringOrEmpty(root, "directLoadSavePath"),
                    DirectLoadFailureReason = GetStringOrEmpty(root, "directLoadFailureReason"),
                    TargetTestSaveLoaded = GetBoolOrFalse(root, "targetTestSaveLoaded"),
                    WriteCommandsAllowed = GetBoolOrFalse(root, "writeCommandsAllowed")
                };
            }
        }

        sealed class BridgeStateSnapshot
        {
            public string Phase { get; set; } = string.Empty;
            public bool MainMenuReady { get; set; }
            public string CurrentMainMenuState { get; set; } = string.Empty;
            public bool SessionReady { get; set; }
            public string SavegameName { get; set; } = string.Empty;
            public bool DirectLoadActive { get; set; }
            public string DirectLoadSaveUid { get; set; } = string.Empty;
            public string DirectLoadSavePath { get; set; } = string.Empty;
            public string DirectLoadFailureReason { get; set; } = string.Empty;
            public bool TargetTestSaveLoaded { get; set; }
            public bool WriteCommandsAllowed { get; set; }

            public static bool EqualsForLogging(BridgeStateSnapshot? left, BridgeStateSnapshot? right)
            {
                if (left == null || right == null)
                {
                    return left == right;
                }

                return string.Equals(left.Phase, right.Phase, StringComparison.Ordinal) &&
                       left.MainMenuReady == right.MainMenuReady &&
                       string.Equals(left.CurrentMainMenuState, right.CurrentMainMenuState, StringComparison.Ordinal) &&
                       left.SessionReady == right.SessionReady &&
                       string.Equals(left.SavegameName, right.SavegameName, StringComparison.Ordinal) &&
                       left.DirectLoadActive == right.DirectLoadActive &&
                       string.Equals(left.DirectLoadSaveUid, right.DirectLoadSaveUid, StringComparison.Ordinal) &&
                       string.Equals(left.DirectLoadSavePath, right.DirectLoadSavePath, StringComparison.Ordinal) &&
                       string.Equals(left.DirectLoadFailureReason, right.DirectLoadFailureReason, StringComparison.Ordinal) &&
                       left.TargetTestSaveLoaded == right.TargetTestSaveLoaded &&
                       left.WriteCommandsAllowed == right.WriteCommandsAllowed;
            }
        }

        static void ClearAutomationBridgeState(string root)
        {
            Console.WriteLine($"Clearing automation bridge transient state under {root}...");
            foreach (string directoryName in new[] { "inbox", "outbox" })
            {
                string directory = Path.Combine(root, directoryName);
                if (!Directory.Exists(directory))
                {
                    continue;
                }

                foreach (string file in Directory.GetFiles(directory))
                {
                    try
                    {
                        File.Delete(file);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Warning: failed to delete transient automation file {file}: {ex.Message}");
                    }
                }
            }

            string statePath = Path.Combine(root, "state.json");
            if (File.Exists(statePath))
            {
                try
                {
                    File.Delete(statePath);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Warning: failed to delete stale automation state {statePath}: {ex.Message}");
                }
            }
        }

        static bool TryReadAutomationState(string root, out JsonDocument? state)
        {
            state = null;
            string statePath = Path.Combine(root, "state.json");
            if (!File.Exists(statePath))
            {
                return false;
            }

            try
            {
                string text = File.ReadAllText(statePath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(text))
                {
                    return false;
                }

                state = JsonDocument.Parse(text);
                return true;
            }
            catch
            {
                state?.Dispose();
                state = null;
                return false;
            }
        }
    }
}
