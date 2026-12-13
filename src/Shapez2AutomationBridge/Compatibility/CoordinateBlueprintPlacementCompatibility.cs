using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using Game.Core.Coordinates;
using Game.Interaction.EntitiesPlacement;
using Game.Placement.Data;
using Game.Placement.Processing;

namespace Shapez2AutomationBridge;

internal sealed class CoordinateBlueprintPlacementCompatibilityProfile
{
    internal const string CurrentProfileId = "shapez2-1.2.0-rc3-coordinate-placement-v1";
    internal const int ExpectedTrackerCount = 7;
    internal const int ExpectedProcessorCount = 14;

    internal string Id { get; }
    internal string GameVersion { get; }
    internal string ExecutableProductVersion { get; }
    internal CompatibilityFileIdentity Executable { get; }
    internal CompatibilityFileIdentity GameAssembly { get; }
    internal CompatibilityFileIdentity InteractionAssembly { get; }
    internal CompatibilityFileIdentity OrchestrationAssembly { get; }
    internal IReadOnlyList<string> TrackerTypes { get; }
    internal IReadOnlyList<string> ProcessorTypes { get; }

    internal static CoordinateBlueprintPlacementCompatibilityProfile Current { get; } =
        new CoordinateBlueprintPlacementCompatibilityProfile(
            CurrentProfileId,
            "1.2.0-rc3",
            "6000.3.19f1 (7689f4515d75)",
            new CompatibilityFileIdentity(
                667136,
                "BA0C61D2DD9A6EDC578998DCB4A86821B92903EEE417D73CE1EE67BC578F14EC"),
            new CompatibilityFileIdentity(
                2853376,
                "E29260FFF4ECF62E3DE244F956F14A1095F34E5B8A7D54F35ACAC1F8EF806A59"),
            new CompatibilityFileIdentity(
                154112,
                "4E2B02E027395251DD9FE4FA2528C64723818B8062917B431BCFE3A5EC9B9C5D"),
            new CompatibilityFileIdentity(
                471552,
                "D4760D581D8DD588B28C57BBADD865C29F89E211348B8D31A48DBB5CCAB4192F"),
            new[]
            {
                "MousePlacementTracker", "DisableViewportOtherLayerDuringDragTracker", "BlueprintRotatePlacementTracker",
                "BlueprintMirrorPlacementTracker", "ForcePlacementTracker", "CompletePlacementTracker", "CancelPlacementTracker",
            },
            new[]
            {
                "BlueprintCachedDataProcessor", "IslandBlueprintProcessor", "ReplacementRulesProcessor",
                "BlueprintCostPlacementProcessor", "BlueprintAdditionalDataSetup",
                "GeneralIslandPlacementRulesProcessor", "ChunkCostPlacementProcessor",
                "IslandWithinAvailableLayerBoundariesRulesProcessor", "TargetedIslandsPlacementRulesProcessor",
                "NeighborPathUpgradeProcessor", "NeighborPathUpgradeProcessor", "NeighborPathUpgradeProcessor",
                "BlueprintPlaceEventRaiser", "DowngradeBuildingAllowabilityFromContainingIsland",
            });

    private CoordinateBlueprintPlacementCompatibilityProfile(
        string id,
        string gameVersion,
        string executableProductVersion,
        CompatibilityFileIdentity executable,
        CompatibilityFileIdentity gameAssembly,
        CompatibilityFileIdentity interactionAssembly,
        CompatibilityFileIdentity orchestrationAssembly,
        IReadOnlyList<string> trackerTypes,
        IReadOnlyList<string> processorTypes)
    {
        Id = id;
        GameVersion = gameVersion;
        ExecutableProductVersion = executableProductVersion;
        Executable = executable;
        GameAssembly = gameAssembly;
        InteractionAssembly = interactionAssembly;
        OrchestrationAssembly = orchestrationAssembly;
        TrackerTypes = trackerTypes;
        ProcessorTypes = processorTypes;
    }
}

internal sealed class CompatibilityFileIdentity
{
    internal long Length { get; }
    internal string Sha256 { get; }

    internal CompatibilityFileIdentity(long length, string sha256)
    {
        Length = length;
        Sha256 = sha256;
    }
}

internal static class CoordinateBlueprintPlacementCompatibilityGate
{
    internal const string GameVersionFileName = "version";
    internal const string ExecutableFileName = "shapez 2.exe";

    internal static void VerifyRuntimeIdentity()
    {
        CoordinateBlueprintPlacementCompatibilityProfile profile =
            CoordinateBlueprintPlacementCompatibilityProfile.Current;
        string managedDirectory = Path.GetDirectoryName(typeof(IBlueprintInput<GlobalChunkCoordinate>).Assembly.Location);
        DirectoryInfo dataDirectory = managedDirectory == null ? null : Directory.GetParent(managedDirectory);
        DirectoryInfo gameDirectory = dataDirectory?.Parent;
        if (gameDirectory == null)
        {
            throw new InvalidOperationException(
                $"native placement compatibility profile '{profile.Id}' could not resolve the game directory");
        }

        VerifyTextFile(Path.Combine(gameDirectory.FullName, GameVersionFileName), profile.GameVersion, profile);
        string executable = Path.Combine(gameDirectory.FullName, ExecutableFileName);
        VerifyFile(executable, profile.Executable, profile);
        string productVersion = FileVersionInfo.GetVersionInfo(executable).ProductVersion;
        if (!string.Equals(productVersion, profile.ExecutableProductVersion, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"native placement compatibility profile '{profile.Id}' product version mismatch: {productVersion}");
        }

        VerifyFile(
            typeof(IBlueprintInput<GlobalChunkCoordinate>).Assembly.Location,
            profile.GameAssembly,
            profile);
        VerifyFile(typeof(IModularEntityPlacer).Assembly.Location, profile.InteractionAssembly, profile);
        VerifyFile(typeof(GameSessionOrchestrator).Assembly.Location, profile.OrchestrationAssembly, profile);
    }

    internal static void VerifyActivePlacerStructure(IModularEntityPlacer placer)
    {
        CoordinateBlueprintPlacementCompatibilityProfile profile =
            CoordinateBlueprintPlacementCompatibilityProfile.Current;
        if (placer == null)
        {
            throw new InvalidOperationException(
                $"native placement compatibility profile '{profile.Id}' received no active placer");
        }

        if (profile.TrackerTypes.Count != CoordinateBlueprintPlacementCompatibilityProfile.ExpectedTrackerCount ||
            profile.ProcessorTypes.Count != CoordinateBlueprintPlacementCompatibilityProfile.ExpectedProcessorCount)
        {
            throw new InvalidOperationException(
                $"native placement compatibility profile '{profile.Id}' has an invalid declared structure");
        }

        VerifySequence(placer.PlacementTrackers, profile.TrackerTypes, "tracker", profile);
        VerifySequence(placer.PlacementProcessors, profile.ProcessorTypes, "processor", profile);
    }

    internal static int FindCompletePlacementTrackerIndex(IReadOnlyList<IPlacementTracker> trackers)
    {
        for (int i = 0; i < trackers.Count; i++)
        {
            if (trackers[i].GetType().Name == "CompletePlacementTracker")
            {
                return i;
            }
        }

        throw new InvalidOperationException("complete placement tracker was not found");
    }

    private static void VerifySequence<T>(
        IReadOnlyList<T> actual,
        IReadOnlyList<string> expected,
        string kind,
        CoordinateBlueprintPlacementCompatibilityProfile profile)
    {
        if (actual == null || actual.Count != expected.Count)
        {
            throw new InvalidOperationException(
                $"native placement compatibility profile '{profile.Id}' found unexpected island blueprint {kind} count");
        }

        for (int i = 0; i < expected.Count; i++)
        {
            object candidate = actual[i];
            string name = candidate?.GetType().Name ?? string.Empty;
            if (!name.StartsWith(expected[i], StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"native placement compatibility profile '{profile.Id}' found unexpected island blueprint {kind} order at index {i}: {name}");
            }
        }
    }

    private static void VerifyTextFile(
        string path,
        string expectedValue,
        CoordinateBlueprintPlacementCompatibilityProfile profile)
    {
        if (!File.Exists(path))
        {
            throw new InvalidOperationException(
                $"native placement compatibility profile '{profile.Id}' is missing game version file: {path}");
        }

        string actualValue = File.ReadAllText(path).Trim();
        if (!string.Equals(actualValue, expectedValue, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"native placement compatibility profile '{profile.Id}' game version mismatch: {actualValue}");
        }
    }

    private static void VerifyFile(
        string path,
        CompatibilityFileIdentity expected,
        CoordinateBlueprintPlacementCompatibilityProfile profile)
    {
        if (!File.Exists(path))
        {
            throw new InvalidOperationException(
                $"native placement compatibility profile '{profile.Id}' is missing file: {path}");
        }

        FileInfo file = new FileInfo(path);
        if (file.Length != expected.Length)
        {
            throw new InvalidOperationException(
                $"native placement compatibility profile '{profile.Id}' length mismatch: {path}");
        }

        using SHA256 sha256 = SHA256.Create();
        using FileStream stream = File.OpenRead(path);
        string actualHash = BitConverter.ToString(sha256.ComputeHash(stream)).Replace("-", string.Empty);
        if (!string.Equals(actualHash, expected.Sha256, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"native placement compatibility profile '{profile.Id}' hash mismatch: {path}");
        }
    }
}
