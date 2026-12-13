using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Game.Core.Blueprint;
using Game.Core.Blueprint.Exporter;
using Game.Core.Blueprint.Importer;
using Game.Core.Content.Islands;
using Game.Core.Coordinates;
using Game.Core.Map.Simulation;
using Game.Core.Simulation;
using Game.Content.Features.SpacePaths.IslandIO;
using Game.Content.Features.Fluids;
using Game.Interaction;
using Game.Interaction.EntitiesPlacement;
using Unity.Mathematics;
using UnityEngine;
using ILogger = Core.Logging.ILogger;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private struct MetadataCacheEntry
    {
        public System.DateTime LastChange;
        public SerializedSavegameMetadata Metadata;
    }
    private readonly System.Collections.Generic.Dictionary<string, MetadataCacheEntry> metadataCache =
        new System.Collections.Generic.Dictionary<string, MetadataCacheEntry>();


    private string OpenTestSave(MainMenuOrchestrator menu, string id, string op)
    {
        RequireMainMenu(menu);
        SavegameEntryInfo entry = DiscoverSavegames(menu)
           .Where(candidate => string.Equals(candidate.Name, RequiredTestSaveName, StringComparison.Ordinal))
           .OrderByDescending(candidate => candidate.Reference.LastChange)
           .FirstOrDefault();

        if (entry == null)
        {
            return BuildResponseJson(
                id,
                op,
                ok: false,
                message: $"savegame not found: {RequiredTestSaveName}",
                dataJson: BuildMainMenuJson(menu));
        }

        menu.ContinueExistingGame(entry.Reference, entry.Metadata);
        return BuildResponseJson(
            id,
            op,
            ok: true,
            message: "opening savegame",
            dataJson: FormatSavegameEntryJson(entry));
    }


    private string BuildCapabilitiesJson()
    {
        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "protocolVersion", ProtocolVersion, trailingComma: true);
        AppendJsonProperty(builder, "bridge", BridgeName, trailingComma: true);
        AppendJsonProperty(builder, "root", rootDirectory, trailingComma: true);
        AppendJsonProperty(builder, "requiredTestSaveName", RequiredTestSaveName, trailingComma: true);
        AppendJsonProperty(builder, "coordinatePlacementProfileId", CoordinateBlueprintPlacementCompatibilityProfile.CurrentProfileId, trailingComma: true);
        AppendJsonProperty(builder, "commandCount", CommandRegistry.Length, trailingComma: true);
        AppendJsonProperty(builder, "buildProfile", BuildProfile, trailingComma: true);
        builder.Append("\"commands\":[");
        AppendJoined(builder, CommandRegistry.Select(command => command.ToJson()));
        builder.Append(']');
        builder.Append('}');
        return builder.ToString();
    }

    private string BuildSessionDoctorJson(GameSessionOrchestrator session)
    {
        bool sessionReady =
            session != null &&
            session.IsInitialized &&
            session.LocalPlayer != null &&
            session.MapModel != null &&
            session.Mode != null;
        bool targetTestSaveLoaded = IsRequiredTestSession(session);
        bool writeCommandsAllowed = sessionReady && targetTestSaveLoaded;
        string savegameName = sessionReady && session.Savegame != null ? session.Savegame.Name : string.Empty;
        string phase = targetTestSaveLoaded
            ? "target-session-ready"
            : sessionReady
                ? "game-session-ready"
                : "game-session-loading";

        var recommendations = new List<string>();
        if (!sessionReady)
        {
            recommendations.Add("Wait for the game session to finish initializing before sending session commands.");
        }
        else if (RequiredTestSaveName.Length == 0)
        {
            recommendations.Add($"Write the exact target test save name into {Path.Combine(rootDirectory, TestSaveProfile.FileName)} and restart the game; write commands remain locked until configured.");
        }
        else if (!targetTestSaveLoaded)
        {
            recommendations.Add($"Current savegame is not {RequiredTestSaveName}; write commands will be rejected.");
            recommendations.Add("Return to the main menu and run open-test-save --allow-write, or open the fixed test save manually.");
        }
        else
        {
            recommendations.Add("Fixed test save is active; write commands with allowWrite=true are allowed.");
            recommendations.Add("After rebuilding the bridge DLL, verify full lifecycle behavior via the canonical Runner.");
        }

        return BuildDoctorJson(
            phase,
            sessionReady,
            mainMenuReady: false,
            targetTestSaveLoaded,
            writeCommandsAllowed,
            savegameName,
            recommendations,
            BuildStateJson(session));
    }

    private string BuildMainMenuDoctorJson(MainMenuOrchestrator menu)
    {
        bool mainMenuReady = menu != null && menu.IsInitialized && menu.SaveGames != null;
        IReadOnlyList<SavegameEntryInfo> savegames = mainMenuReady
            ? DiscoverSavegames(menu)
            : Array.Empty<SavegameEntryInfo>();
        bool targetSaveAvailable = savegames.Any(
            entry => string.Equals(entry.Name, RequiredTestSaveName, StringComparison.Ordinal));
        string phase = mainMenuReady ? "main-menu-ready" : "main-menu-initializing";

        var recommendations = new List<string>();
        if (!mainMenuReady)
        {
            recommendations.Add("Wait for HUDMenuMainState on the main menu before running open-test-save.");
        }
        else if (!targetSaveAvailable)
        {
            recommendations.Add($"Fixed test save not found: {RequiredTestSaveName}.");
        }
        else
        {
            recommendations.Add("Run open-test-save --allow-write to open the fixed test save.");
        }

        return BuildDoctorJson(
            phase,
            sessionReady: false,
            mainMenuReady,
            targetTestSaveLoaded: false,
            writeCommandsAllowed: false,
            savegameName: string.Empty,
            recommendations,
            BuildMainMenuJson(menu));
    }

    private string BuildDoctorJson(
        string phase,
        bool sessionReady,
        bool mainMenuReady,
        bool targetTestSaveLoaded,
        bool writeCommandsAllowed,
        string savegameName,
        IEnumerable<string> recommendations,
        string stateJson)
    {
        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "protocolVersion", ProtocolVersion, trailingComma: true);
        AppendJsonProperty(builder, "bridge", BridgeName, trailingComma: true);
        AppendJsonProperty(builder, "phase", phase, trailingComma: true);
        AppendJsonProperty(builder, "sessionReady", sessionReady, trailingComma: true);
        AppendJsonProperty(builder, "mainMenuReady", mainMenuReady, trailingComma: true);
        AppendJsonProperty(builder, "requiredTestSaveName", RequiredTestSaveName, trailingComma: true);
        AppendJsonProperty(builder, "savegameName", savegameName, trailingComma: true);
        AppendJsonProperty(builder, "targetTestSaveLoaded", targetTestSaveLoaded, trailingComma: true);
        AppendJsonProperty(builder, "writeCommandsAllowed", writeCommandsAllowed, trailingComma: true);
        builder.Append("\"filesystem\":");
        builder.Append(BuildBridgeFileSystemJson());
        builder.Append(',');
        builder.Append("\"recommendations\":[");
        AppendJoined(builder, recommendations.Select(Quote));
        builder.Append("],");
        builder.Append("\"state\":");
        builder.Append(string.IsNullOrWhiteSpace(stateJson) ? "{}" : stateJson);
        builder.Append('}');
        return builder.ToString();
    }

    private string BuildBridgeFileSystemJson()
    {
        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "root", rootDirectory, trailingComma: true);
        AppendJsonProperty(builder, "inbox", inboxDirectory, trailingComma: true);
        AppendJsonProperty(builder, "outbox", outboxDirectory, trailingComma: true);
        AppendJsonProperty(builder, "processed", processedDirectory, trailingComma: true);
        AppendJsonProperty(builder, "inboxCommandCount", CountFilesSafe(inboxDirectory, "*.cmd"), trailingComma: true);
        AppendJsonProperty(builder, "outboxResponseCount", CountFilesSafe(outboxDirectory, "*.json"), trailingComma: true);
        AppendJsonProperty(builder, "processedCommandCount", CountFilesSafe(processedDirectory, "*.cmd"), trailingComma: false);
        builder.Append('}');
        return builder.ToString();
    }

    private static int CountFilesSafe(string directory, string pattern)
    {
        try
        {
            return Directory.Exists(directory)
                ? Directory.GetFiles(directory, pattern).Length
                : 0;
        }
        catch
        {
            return -1;
        }
    }

    private string BuildLatestFailureJson(IReadOnlyDictionary<string, string> command)
    {
        int limit = Math.Max(1, Math.Min(GetInt(command, "limit", 20), 200));
        FileInfo failure = null;
        string failureText = string.Empty;
        try
        {
            if (Directory.Exists(outboxDirectory))
            {
                foreach (FileInfo file in new DirectoryInfo(outboxDirectory)
                             .GetFiles("*.json")
                             .OrderByDescending(file => file.LastWriteTimeUtc)
                             .Take(limit))
                {
                    string text = File.ReadAllText(file.FullName, Encoding.UTF8);
                    if (text.IndexOf("\"ok\":false", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        failure = file;
                        failureText = text;
                        break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            failureText = $"error:{ex.GetType().Name}:{ex.Message}";
        }

        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "scannedLimit", limit, trailingComma: true);
        AppendJsonProperty(builder, "found", failure != null, trailingComma: true);
        AppendJsonProperty(builder, "path", failure != null ? failure.FullName : string.Empty, trailingComma: true);
        AppendJsonProperty(
            builder,
            "lastWriteUnixMs",
            failure != null ? new DateTimeOffset(failure.LastWriteTimeUtc).ToUnixTimeMilliseconds() : 0,
            trailingComma: true);
        AppendJsonProperty(builder, "response", failureText, trailingComma: false);
        builder.Append('}');
        return builder.ToString();
    }

    private string CleanupBridgeFiles(string id, string op, IReadOnlyDictionary<string, string> command)
    {
        if (!GetBool(command, "confirmCleanup", fallback: false))
        {
            return BuildResponseJson(
                id,
                op,
                ok: false,
                message: "cleanup command requires confirmCleanup=true",
                dataJson: "{}");
        }

        double maxAgeHours = Math.Max(0.1f, Math.Min(GetFloat(command, "maxAgeHours", 24.0f), 720.0f));
        DateTime cutoffUtc = DateTime.UtcNow.AddHours(-maxAgeHours);
        int deletedOutbox = DeleteOldFilesSafe(outboxDirectory, "*.json", cutoffUtc);
        int deletedProcessed = DeleteOldFilesSafe(processedDirectory, "*.cmd", cutoffUtc);

        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "maxAgeHours", (float)maxAgeHours, trailingComma: true);
        AppendJsonProperty(builder, "cutoffUnixMs", new DateTimeOffset(cutoffUtc).ToUnixTimeMilliseconds(), trailingComma: true);
        AppendJsonProperty(builder, "deletedOutboxResponses", deletedOutbox, trailingComma: true);
        AppendJsonProperty(builder, "deletedProcessedCommands", deletedProcessed, trailingComma: true);
        builder.Append("\"filesystem\":");
        builder.Append(BuildBridgeFileSystemJson());
        builder.Append('}');

        return BuildResponseJson(id, op, ok: true, message: "cleanup completed", dataJson: builder.ToString());
    }

    private static int DeleteOldFilesSafe(string directory, string pattern, DateTime cutoffUtc)
    {
        int deleted = 0;
        try
        {
            if (!Directory.Exists(directory))
            {
                return 0;
            }

            foreach (FileInfo file in new DirectoryInfo(directory).GetFiles(pattern))
            {
                if (file.LastWriteTimeUtc >= cutoffUtc)
                {
                    continue;
                }

                file.Delete();
                deleted++;
            }
        }
        catch
        {
            return -1;
        }

        return deleted;
    }

    private string BuildStateJson(GameSessionOrchestrator session)
    {
        bool sessionReady =
            session != null &&
            session.IsInitialized &&
            session.LocalPlayer != null &&
            session.MapModel != null &&
            session.Mode != null;
        string savegameName = sessionReady && session.Savegame != null ? session.Savegame.Name : string.Empty;
        string savegameInternalUuid = sessionReady && session.Savegame != null ? session.Savegame.InternalUuid : string.Empty;
        bool targetTestSaveLoaded = IsRequiredTestSession(session);

        var builder = new StringBuilder();
        builder.Append('{');
        AppendBridgeRuntimeProperties(
            builder,
            targetTestSaveLoaded
                ? "target-session-ready"
                : sessionReady
                    ? "game-session-ready"
                    : "game-session-loading");
        AppendJsonProperty(builder, "sessionReady", sessionReady, trailingComma: true);
        AppendJsonProperty(builder, "mainMenuReady", false, trailingComma: true);
        AppendJsonProperty(builder, "requiredTestSaveName", RequiredTestSaveName, trailingComma: true);
        AppendJsonProperty(builder, "savegameName", savegameName, trailingComma: true);
        AppendJsonProperty(builder, "savegameInternalUuid", savegameInternalUuid, trailingComma: true);
        AppendJsonProperty(builder, "targetTestSaveLoaded", targetTestSaveLoaded, trailingComma: true);
        AppendJsonProperty(builder, "writeCommandsAllowed", sessionReady && targetTestSaveLoaded, trailingComma: true);
        builder.Append("\"runtimeConditions\":");
        builder.Append(BuildRuntimeConditionsJson(session, null));
        builder.Append(',');
        AppendJsonProperty(builder, "unixMs", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), trailingComma: true);

        if (sessionReady)
        {
            AppendJsonProperty(builder, "islandCount", session.MapModel.IslandCount, trailingComma: true);
            AppendJsonProperty(builder, "buildingCount", session.MapModel.BuildingCount, trailingComma: true);
            AppendJsonProperty(builder, "selectedIslandCount", session.LocalPlayer.InteractionState.IslandSelection.Count, trailingComma: true);
            AppendPlacementStateJson(builder, InspectPlacementState(session), trailingComma: true);
            builder.Append("\"selectedIslands\":[");
            AppendJoined(
                builder,
                session.LocalPlayer.InteractionState.IslandSelection.Select(FormatIslandJson));
            builder.Append(']');
        }
        else
        {
            AppendJsonProperty(builder, "islandCount", 0, trailingComma: true);
            AppendJsonProperty(builder, "buildingCount", 0, trailingComma: true);
            AppendJsonProperty(builder, "selectedIslandCount", 0, trailingComma: true);
            AppendPlacementStateJson(builder, PlacementStateSnapshot.Unavailable, trailingComma: true);
            builder.Append("\"selectedIslands\":[]");
        }

        builder.Append('}');
        return builder.ToString();
    }

    private string BuildMainMenuJson(MainMenuOrchestrator menu)
    {
        bool mainMenuReady = menu != null && menu.IsInitialized && menu.SaveGames != null;
        string currentState = menu != null && menu.StateManager != null && menu.StateManager.CurrentState != null
            ? menu.StateManager.CurrentState.GetType().Name
            : string.Empty;
        string backgroundSaveName =
            menu != null &&
            menu.BackgroundGameOrchestrator != null &&
            menu.BackgroundGameOrchestrator.Savegame != null
                ? menu.BackgroundGameOrchestrator.Savegame.Name
                : string.Empty;
        IReadOnlyList<SavegameEntryInfo> savegames = mainMenuReady
            ? DiscoverSavegames(menu)
            : Array.Empty<SavegameEntryInfo>();
        bool targetSaveAvailable = savegames.Any(
            entry => string.Equals(entry.Name, RequiredTestSaveName, StringComparison.Ordinal));

        var builder = new StringBuilder();
        builder.Append('{');
        AppendBridgeRuntimeProperties(builder, mainMenuReady ? "main-menu-ready" : "main-menu-initializing");
        AppendJsonProperty(builder, "sessionReady", false, trailingComma: true);
        AppendJsonProperty(builder, "mainMenuReady", mainMenuReady, trailingComma: true);
        AppendJsonProperty(builder, "currentMainMenuState", currentState, trailingComma: true);
        AppendJsonProperty(builder, "backgroundSavegameName", backgroundSaveName, trailingComma: true);
        AppendJsonProperty(builder, "requiredTestSaveName", RequiredTestSaveName, trailingComma: true);
        AppendJsonProperty(builder, "targetTestSaveAvailable", targetSaveAvailable, trailingComma: true);
        AppendJsonProperty(builder, "savegameCount", savegames.Count, trailingComma: true);
        builder.Append("\"savegames\":[");
        AppendJoined(builder, savegames.Select(FormatSavegameEntryJson));
        builder.Append(']');
        builder.Append('}');
        return builder.ToString();
    }

    private string BuildStartupStateJson()
    {
        var builder = new StringBuilder();
        builder.Append('{');
        AppendBridgeRuntimeProperties(builder, "mod-loaded");
        AppendJsonProperty(builder, "requiredTestSaveName", RequiredTestSaveName, trailingComma: true);
        AppendJsonProperty(builder, "sessionReady", false, trailingComma: true);
        AppendJsonProperty(builder, "mainMenuReady", false, trailingComma: true);
        AppendJsonProperty(builder, "targetTestSaveLoaded", false, trailingComma: true);
        AppendJsonProperty(builder, "writeCommandsAllowed", false, trailingComma: true);
        builder.Append("\"runtimeConditions\":");
        builder.Append(BuildRuntimeConditionsJson(null, null));
        builder.Append(',');
        AppendJsonProperty(builder, "unixMs", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), trailingComma: false);
        builder.Append('}');
        return builder.ToString();
    }

    internal void PublishDirectLoadStartingState(string saveName, string saveUid, string savePath)
    {
        PublishDirectLoadState(
            phase: "game-session-loading",
            directLoadActive: true,
            saveName: saveName,
            saveUid: saveUid,
            savePath: savePath,
            failureReason: null);
    }

    internal void PublishDirectLoadFailedState(string reason)
    {
        PublishDirectLoadState(
            phase: "mod-loaded",
            directLoadActive: false,
            saveName: null,
            saveUid: null,
            savePath: null,
            failureReason: reason ?? "unknown");
    }

    private void PublishDirectLoadState(
        string phase,
        bool directLoadActive,
        string saveName,
        string saveUid,
        string savePath,
        string failureReason)
    {
        var builder = new StringBuilder();
        builder.Append('{');
        AppendBridgeRuntimeProperties(builder, phase);
        AppendJsonProperty(builder, "requiredTestSaveName", RequiredTestSaveName, trailingComma: true);
        if (saveName != null) AppendJsonProperty(builder, "savegameName", saveName, trailingComma: true);
        AppendJsonProperty(builder, "sessionReady", false, trailingComma: true);
        AppendJsonProperty(builder, "mainMenuReady", false, trailingComma: true);
        AppendJsonProperty(builder, "directLoadActive", directLoadActive, trailingComma: true);
        if (saveUid != null) AppendJsonProperty(builder, "directLoadSaveUid", saveUid, trailingComma: true);
        if (savePath != null) AppendJsonProperty(builder, "directLoadSavePath", savePath, trailingComma: true);
        if (failureReason != null) AppendJsonProperty(builder, "directLoadFailureReason", failureReason, trailingComma: true);
        AppendJsonProperty(builder, "targetTestSaveLoaded", false, trailingComma: true);
        AppendJsonProperty(builder, "writeCommandsAllowed", false, trailingComma: true);
        builder.Append("\"runtimeConditions\":");
        builder.Append(BuildRuntimeConditionsJson(null, null));
        builder.Append(',');
        AppendJsonProperty(builder, "unixMs", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), trailingComma: false);
        builder.Append('}');
        WriteTextAtomic(statePath, builder.ToString());
    }

    private string BuildMainMenuStateJson(MainMenuOrchestrator menu)
    {
        bool mainMenuReady = menu != null && menu.IsInitialized && menu.SaveGames != null;
        string currentState = menu != null && menu.StateManager != null && menu.StateManager.CurrentState != null
            ? menu.StateManager.CurrentState.GetType().Name
            : string.Empty;

        var builder = new StringBuilder();
        builder.Append('{');
        AppendBridgeRuntimeProperties(builder, mainMenuReady ? "main-menu-ready" : "main-menu-initializing");
        AppendJsonProperty(builder, "requiredTestSaveName", RequiredTestSaveName, trailingComma: true);
        AppendJsonProperty(builder, "sessionReady", false, trailingComma: true);
        AppendJsonProperty(builder, "mainMenuReady", mainMenuReady, trailingComma: true);
        AppendJsonProperty(builder, "currentMainMenuState", currentState, trailingComma: true);
        AppendJsonProperty(builder, "targetTestSaveLoaded", false, trailingComma: true);
        AppendJsonProperty(builder, "writeCommandsAllowed", false, trailingComma: true);
        builder.Append("\"runtimeConditions\":");
        builder.Append(BuildRuntimeConditionsJson(null, null));
        builder.Append(',');
        AppendJsonProperty(builder, "unixMs", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), trailingComma: false);
        builder.Append('}');
        return builder.ToString();
    }

    private void AppendBridgeRuntimeProperties(StringBuilder builder, string phase)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        AppendJsonProperty(builder, "bridge", BridgeName, trailingComma: true);
        AppendJsonProperty(builder, "bridgeInstanceId", bridgeInstanceId, trailingComma: true);
        AppendJsonProperty(builder, "buildProfile", BuildProfile, trailingComma: true);
        AppendJsonProperty(builder, "bridgeProcessId", bridgeProcessId, trailingComma: true);
        AppendJsonProperty(builder, "bridgeStartedUnixMs", bridgeStartedUnixMs, trailingComma: true);
        AppendJsonProperty(builder, "phase", phase, trailingComma: true);
        AppendJsonProperty(builder, "heartbeatUnixMs", now, trailingComma: true);
        AppendJsonProperty(builder, "root", rootDirectory, trailingComma: true);
    }

    private bool WasMainMenuTickedRecently()
    {
        return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - lastMainMenuTickUnixMs <= 2000;
    }

    private string BuildIslandsJson(GameSessionOrchestrator session, int limit, int offset)
    {
        RequireSession(session);
        int safeLimit = Math.Max(1, Math.Min(limit, 500));
        if (offset < 0 || offset > session.MapModel.IslandCount)
        {
            throw new InvalidOperationException($"island offset is outside the map: {offset}");
        }
        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "limit", safeLimit, trailingComma: true);
        AppendJsonProperty(builder, "total", session.MapModel.IslandCount, trailingComma: true);
        builder.Append("\"items\":[");
        AppendJoined(builder, session.MapModel.Islands.Skip(offset).Take(safeLimit).Select(FormatIslandJson));
        builder.Append(']');
        builder.Append('}');
        return builder.ToString();
    }


    private bool IsRequiredTestSession(GameSessionOrchestrator session)
    {
        return RequiredTestSaveName.Length > 0 && session != null &&
               session.IsInitialized &&
               session.Savegame != null &&
               string.Equals(session.Savegame.Name, RequiredTestSaveName, StringComparison.Ordinal);
    }

    private IReadOnlyList<SavegameEntryInfo> DiscoverSavegames(MainMenuOrchestrator menu)
    {
        if (menu == null || menu.SaveGames == null)
        {
            return Array.Empty<SavegameEntryInfo>();
        }

        var result = new List<SavegameEntryInfo>();
        IReadOnlyDictionary<Type, Game.Core.Serialization.IDataSerializer> serializers =
            menu.BackgroundGameOrchestrator != null
                ? menu.BackgroundGameOrchestrator.DataSerializers
                : null;

        foreach (SavegameReference reference in menu.SaveGames.DiscoverAllSavegames())
        {
            SerializedSavegameMetadata metadata = null;
            if (reference != null)
            {
                string key = reference.FullPath;
                System.DateTime lastChange = reference.LastChange;
                if (metadataCache.TryGetValue(key, out MetadataCacheEntry cacheEntry) && cacheEntry.LastChange == lastChange)
                {
                    metadata = cacheEntry.Metadata;
                }
                else
                {
                    metadata = TryReadMetadata(reference, serializers);
                    metadataCache[key] = new MetadataCacheEntry { LastChange = lastChange, Metadata = metadata };
                }
            }

            string name = metadata != null && metadata.Parameters != null
                ? metadata.Parameters.SavegameName
                : string.Empty;
            result.Add(new SavegameEntryInfo(reference, metadata, name));
        }

        return result
           .OrderByDescending(entry => entry.Reference.LastChange)
           .ToArray();
    }

    private SerializedSavegameMetadata TryReadMetadata(
        SavegameReference reference,
        IReadOnlyDictionary<Type, Game.Core.Serialization.IDataSerializer> serializers)
    {
        if (reference == null || serializers == null)
        {
            return null;
        }

        try
        {
            var accessor = new SaveFileAccessor(logger);
            return accessor.ReadMetadataOnly(reference.FullPath, serializers).Metadata;
        }
        catch (Exception ex)
        {
            logger.Warning?.Log(
                $"Shapez2AutomationBridge: savegame_metadata_read_failed Uid={reference.Uid}, Error={ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    private static string FormatSavegameEntryJson(SavegameEntryInfo entry)
    {
        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "uid", entry.Reference.Uid, trailingComma: true);
        AppendJsonProperty(builder, "name", entry.Name, trailingComma: true);
        AppendJsonProperty(builder, "path", entry.Reference.FullPath, trailingComma: true);
        AppendJsonProperty(builder, "snapshotIndex", entry.Reference.SnapshotIndex, trailingComma: true);
        AppendJsonProperty(builder, "lastChangeUnixMs", new DateTimeOffset(entry.Reference.LastChange).ToUnixTimeMilliseconds(), trailingComma: false);
        builder.Append('}');
        return builder.ToString();
    }

    private static string FormatIslandJson(IslandModel island)
    {
        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "id", island.Id.Id, trailingComma: true);
        AppendJsonProperty(builder, "definition", island.DefinitionId.ToString(), trailingComma: true);
        AppendJsonProperty(builder, "x", island.Position.x, trailingComma: true);
        AppendJsonProperty(builder, "y", island.Position.y, trailingComma: true);
        AppendJsonProperty(builder, "z", island.Position.z, trailingComma: true);
        AppendJsonProperty(builder, "rotation", island.Rotation.ToString(), trailingComma: true);
        AppendJsonProperty(builder, "buildings", island.BuildingsCount, trailingComma: true);
        builder.Append("\"chunks\":[");
        AppendJoined(builder, island.Chunks.Select(chunk => Quote(chunk.ToString())));
        builder.Append(']');
        builder.Append('}');
        return builder.ToString();
    }


    private sealed class SavegameEntryInfo
    {
        public SavegameEntryInfo(
            SavegameReference reference,
            SerializedSavegameMetadata metadata,
            string name)
        {
            Reference = reference;
            Metadata = metadata;
            Name = name ?? string.Empty;
        }

        public SavegameReference Reference { get; }

        public SerializedSavegameMetadata Metadata { get; }

        public string Name { get; }
    }

}
