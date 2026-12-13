using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Game.Core.Serialization;
using Game.Orchestration;
using MonoMod.RuntimeDetour;
using ILogger = Core.Logging.ILogger;

namespace Shapez2AutomationBridge;

internal sealed class DirectTestSaveBoot : IDisposable
{
    private static DirectTestSaveBoot activeBoot;
    private static int attemptCount;

    private readonly ILogger logger;
    private readonly AutomationBridge bridge;
    private readonly Hook loadMainMenuHook;
    private bool disposed;

    private DirectTestSaveBoot(ILogger logger, AutomationBridge bridge, Hook loadMainMenuHook)
    {
        this.logger = logger;
        this.bridge = bridge;
        this.loadMainMenuHook = loadMainMenuHook;
    }

    public static DirectTestSaveBoot CreateIfRequested(
        ILogger logger,
        AutomationBridge bridge,
        IEnumerable<string> commandLineArgs)
    {
        if (!DirectTestSaveBootPolicy.IsRequested(commandLineArgs))
        {
            return null;
        }

        if (logger == null) throw new ArgumentNullException(nameof(logger));
        if (bridge == null) throw new ArgumentNullException(nameof(bridge));

        MethodInfo target = typeof(GameOrchestrator).GetMethod(
            nameof(GameOrchestrator.LoadMainMenu),
            BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException("DirectTestSaveBoot: GameOrchestrator.LoadMainMenu not found");

        MethodInfo detour = typeof(DirectTestSaveBoot).GetMethod(
            nameof(Detour_LoadMainMenu),
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("DirectTestSaveBoot: detour method not found");

        Interlocked.Exchange(ref attemptCount, 0);
        var instance = new DirectTestSaveBoot(logger, bridge, null);
        activeBoot = instance;
        Hook hook = new Hook(target, detour);
        var armed = new DirectTestSaveBoot(logger, bridge, hook);
        activeBoot = armed;
        logger.Info?.Log(
            $"Shapez2AutomationBridge: direct_load_test_save_armed Flag={DirectTestSaveBootPolicy.DirectLoadFlag} Target={bridge.RequiredTestSaveNameValue}");
        return armed;
    }

    private static Task Detour_LoadMainMenu(Func<GameOrchestrator, Task> original, GameOrchestrator self)
    {
        if (Interlocked.Exchange(ref attemptCount, 1) != 0)
        {
            return original(self);
        }

        DirectTestSaveBoot boot = activeBoot;
        AutomationBridge bridge = boot?.bridge;
        ILogger logger = boot?.logger;
        if (boot == null || boot.disposed || bridge == null || self == null)
        {
            return original(self);
        }

        string requiredSaveName = bridge.RequiredTestSaveNameValue;
        if (string.IsNullOrWhiteSpace(requiredSaveName))
        {
            const string reason = "required-test-save-not-configured";
            logger?.Warning?.Log($"{DirectTestSaveBootPolicy.RejectedLogPrefix}Reason={reason}");
            bridge.PublishDirectLoadFailedState(reason);
            return original(self);
        }

        try
        {
            GlobalsData globals = self.InitializationDependencyContainer?.Resolve<GlobalsData>();
            if (globals == null || globals.Savegames == null)
            {
                const string reason = "savegame-manager-unavailable";
                logger?.Warning?.Log($"{DirectTestSaveBootPolicy.FailedLogPrefix}Reason={reason}");
                bridge.PublishDirectLoadFailedState(reason);
                return original(self);
            }

            var emptySerializers = new Dictionary<Type, IDataSerializer>();
            var accessor = new SaveFileAccessor(logger);
            SavegameReference selectedReference = null;
            SerializedSavegameMetadata selectedMetadata = null;

            foreach (SavegameReference candidate in globals.Savegames.DiscoverAllSavegames()
                .Where(item => item != null)
                .OrderByDescending(item => item.LastChange))
            {
                SerializedSavegameMetadata metadata = null;
                try
                {
                    metadata = accessor.ReadMetadataOnly(candidate.FullPath, emptySerializers)?.Metadata;
                }
                catch (Exception ex)
                {
                    logger?.Warning?.Log(
                        $"Shapez2AutomationBridge: direct_load_metadata_scan_skipped Uid={candidate.Uid}, Message={ex.Message}");
                }

                if (metadata?.Parameters != null &&
                    string.Equals(metadata.Parameters.SavegameName, requiredSaveName, StringComparison.Ordinal))
                {
                    selectedReference = candidate;
                    selectedMetadata = metadata;
                    break;
                }
            }

            if (selectedReference == null)
            {
                const string reason = "savegame-not-found";
                logger?.Warning?.Log($"{DirectTestSaveBootPolicy.FailedLogPrefix}Reason={reason} Target={requiredSaveName}");
                bridge.PublishDirectLoadFailedState(reason);
                return original(self);
            }

            if (!DirectTestSaveBootPolicy.IsVersionSupported((int)selectedMetadata.Version, (int)GameVersion.UpdateConverterProgression))
            {
                const string reason = "savegame-version-below-minimum";
                logger?.Warning?.Log(
                    $"{DirectTestSaveBootPolicy.RejectedLogPrefix}Reason={reason} Version={(int)selectedMetadata.Version} Minimum={(int)GameVersion.UpdateConverterProgression}");
                bridge.PublishDirectLoadFailedState(reason);
                return original(self);
            }

            SavegameBlobReader reader = accessor.Read(selectedReference.FullPath, emptySerializers);
            IGameStartOptions options = new GameStartOptionsContinueExisting(reader, menuMode: false, selectedReference.Uid);
            bridge.PublishDirectLoadStartingState(requiredSaveName, selectedReference.Uid, selectedReference.FullPath);
            logger?.Info?.Log(DirectTestSaveBootPolicy.FormatStartingLog(
                requiredSaveName,
                selectedReference.Uid,
                selectedReference.SnapshotIndex,
                selectedReference.FullPath));
            return self.LoadSession(options);
        }
        catch (Exception ex)
        {
            logger?.Error?.Log($"{DirectTestSaveBootPolicy.FailedLogPrefix}Error={ex.GetType().Name}: {ex.Message}");
            bridge.PublishDirectLoadFailedState("exception");
            return original(self);
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        loadMainMenuHook?.Dispose();
        if (ReferenceEquals(activeBoot, this))
        {
            activeBoot = null;
        }
        Interlocked.Exchange(ref attemptCount, 0);
    }
}
