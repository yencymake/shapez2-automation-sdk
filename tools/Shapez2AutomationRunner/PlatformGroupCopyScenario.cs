using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text.Json;

namespace Shapez2AutomationRunner
{
    partial class Program
    {
        private const int PlatformGroupCopyTimeoutSeconds = 30;

        static void ValidatePlatformGroupCopyScenario(AutomationScenario scenario, string path)
        {
            PlatformGroupCopyScenario config = scenario.PlatformGroupCopy ??
                throw new Exception($"platform-group-copy scenario has no platformGroupCopy configuration: {path}");
            if (config.Rotation != 0 || config.Sources.Count != 5 || config.TargetOffsets.Count == 0 ||
                config.Sources.Any(source => string.IsNullOrWhiteSpace(source.Definition) ||
                    string.IsNullOrWhiteSpace(source.Rotation) || source.Buildings < 0) ||
                config.TargetOffsets.Any(offset => offset.X == 0 && offset.Y == 0 && offset.Z == 0))
            {
                throw new Exception($"platform-group-copy scenario is incomplete or requests unsupported rotation: {path}");
            }
            CreateConfirmationPlan(config.ConfirmationMode);

            var uniqueOrigins = new HashSet<string>(config.Sources.Select(source => $"{source.X},{source.Y},{source.Z}"));
            if (uniqueOrigins.Count != config.Sources.Count)
            {
                throw new Exception($"platform-group-copy source origins must be distinct: {path}");
            }
        }

        static void RunPlatformGroupCopyScenario(string bridgeRoot, string scenarioPath, AutomationScenario scenario)
        {
            ValidatePlatformGroupCopyScenario(scenario, scenarioPath);
            PlatformGroupCopyScenario config = scenario.PlatformGroupCopy!;
            ConfirmationPlan confirmationPlan = CreateConfirmationPlan(config.ConfirmationMode);
            List<int> sourceIds = ResolveAndAssertGroupSources(bridgeRoot, config);
            List<GroupTarget> targets = config.TargetOffsets
                .SelectMany(offset => config.Sources.Select(source => new GroupTarget(source, offset)))
                .ToList();

            foreach (GroupTarget target in targets)
            {
                if (FindIslandIdAt(bridgeRoot, target.X, target.Y, target.Z, limit: 500).HasValue)
                {
                    throw new Exception($"configured platform-group-copy target is occupied: ({target.X}, {target.Y}, {target.Z})");
                }
            }

            string islandIds = string.Join(",", sourceIds.OrderBy(value => value));
            RunBridgeCommand(bridgeRoot, "select exact platform group", "select_islands",
                new Dictionary<string, string> { { "allowWrite", "true" }, { "islandIds", islandIds } }, 10).Dispose();
            string blueprintToken;
            using (JsonDocument copied = RunBridgeCommand(bridgeRoot, "copy selected platform group once", "copy_selection",
                new Dictionary<string, string> { { "allowWrite", "true" } }, 10))
            {
                blueprintToken = copied.RootElement.GetProperty("data").GetProperty("blueprintToken").GetString() ??
                    throw new InvalidOperationException("Native platform copy returned no blueprint token.");
                if (string.IsNullOrWhiteSpace(blueprintToken))
                    throw new InvalidOperationException("Native platform copy returned an empty blueprint token.");
            }

            int confirmedPlacementActions = 0;
            Exception? primaryFailure = null;
            try
            {
                foreach (GroupOffset offset in config.TargetOffsets)
                {
                    if (offset != config.TargetOffsets[0])
                    {
                        RunBridgeCommand(bridgeRoot, "paste selected platform group", "paste_selection",
                            new Dictionary<string, string> { { "allowWrite", "true" }, { "blueprintToken", blueprintToken } }, 10).Dispose();
                    }
                    AssertIslandBlueprintPlacement(bridgeRoot, "after native copy or paste");
                    if (confirmationPlan.RequiresFocus)
                    {
                        FocusPlatformGroupTarget(bridgeRoot, offset);
                        AssertIslandBlueprintPlacement(bridgeRoot, "after focusing native platform group target");
                    }
                    RunBridgeCommand(bridgeRoot, confirmationPlan.Description, confirmationPlan.Command,
                        new Dictionary<string, string>
                        {
                            { "allowWrite", "true" }, { "x", offset.AnchorX.ToString() }, { "y", offset.AnchorY.ToString() },
                            { "z", offset.AnchorZ.ToString() }, { "rotation", "0" }
                        }, 10).Dispose();
                    confirmedPlacementActions++;

                    foreach (GroupSource source in config.Sources)
                    {
                        AssertExactIslandAt(bridgeRoot, source, offset);
                    }
                }
            }
            catch (Exception exception)
            {
                primaryFailure = exception;
            }

            Exception? cleanupFailure = null;
            try
            {
                CleanupPlatformGroupCopy(bridgeRoot, targets, confirmedPlacementActions);
            }
            catch (Exception exception)
            {
                cleanupFailure = exception;
                Console.Error.WriteLine("platform-group-copy cleanup failed: " + exception.Message);
            }

            if (primaryFailure != null)
            {
                ExceptionDispatchInfo.Capture(primaryFailure).Throw();
                throw new InvalidOperationException("unreachable");
            }
            if (cleanupFailure != null)
            {
                ExceptionDispatchInfo.Capture(cleanupFailure).Throw();
                throw new InvalidOperationException("unreachable");
            }
        }

        static void FocusPlatformGroupTarget(string bridgeRoot, GroupOffset offset)
        {
            RunBridgeCommand(bridgeRoot, "focus native platform group target", "focus_chunk",
                new Dictionary<string, string>
                {
                    { "x", offset.AnchorX.ToString() }, { "y", offset.AnchorY.ToString() }, { "z", offset.AnchorZ.ToString() },
                    { "zoom", InteractionCameraZoom.ToString() }
                }, 10).Dispose();
        }

        static void CleanupPlatformGroupCopy(string bridgeRoot, IReadOnlyList<GroupTarget> targets, int confirmedPlacementActions)
        {
            using (JsonDocument status = RunBridgeCommand(bridgeRoot, "inspect native platform group placement state", "status",
                new Dictionary<string, string>(), 10))
            {
                foreach (PlacementCleanupAction action in CreatePlacementCleanupPlan(
                    ReadPlacementKind(status.RootElement), confirmedPlacementActions))
                {
                    if (action == PlacementCleanupAction.CancelIslandBlueprint)
                    {
                        RunBridgeCommand(bridgeRoot, "cancel native platform group preview", "stop_blueprint",
                            new Dictionary<string, string> { { "allowWrite", "true" } }, 10).Dispose();
                    }
                }
            }

            foreach (PlacementCleanupAction action in CreatePlacementCleanupPlan(ReadPlacementKind(bridgeRoot), confirmedPlacementActions))
            {
                if (action == PlacementCleanupAction.UndoConfirmedPlacement)
                {
                    RunBridgeCommand(bridgeRoot, "undo placed platform group", "undo_player_action",
                        new Dictionary<string, string> { { "allowWrite", "true" } }, 10).Dispose();
                }
            }
            foreach (GroupTarget target in targets)
            {
                WaitForIslandAbsent(bridgeRoot, target.X, target.Y, target.Z, PlatformGroupCopyTimeoutSeconds);
            }
        }

        static void AssertIslandBlueprintPlacement(string bridgeRoot, string phase)
        {
            string kind = ReadPlacementKind(bridgeRoot);
            if (!string.Equals(kind, "island-blueprint", StringComparison.Ordinal))
            {
                throw new Exception("platform-group-copy expected island-blueprint placement " + phase + ", got " + kind);
            }
        }

        static string ReadPlacementKind(string bridgeRoot)
        {
            using JsonDocument status = RunBridgeCommand(bridgeRoot, "inspect native platform group placement state", "status",
                new Dictionary<string, string>(), 10);
            return ReadPlacementKind(status.RootElement);
        }

        static string ReadPlacementKind(JsonElement response)
        {
            JsonElement placement = response.GetProperty("data").GetProperty("placement");
            bool available = placement.GetProperty("available").GetBoolean();
            bool hasActivePlacer = placement.GetProperty("hasActivePlacer").GetBoolean();
            string kind = placement.GetProperty("kind").GetString() ?? string.Empty;
            bool valid = kind switch
            {
                "unavailable" => !available && !hasActivePlacer,
                "none" => available && !hasActivePlacer,
                "island-blueprint" => available && hasActivePlacer,
                "other" => available && hasActivePlacer,
                _ => false
            };
            if (!valid)
            {
                throw new Exception("invalid placement state contract: " + kind);
            }
            return kind;
        }

        internal static void RunPlacementStateRegression()
        {
            var omittedConfirmationMode = new PlatformGroupCopyScenario();
            AssertConfirmationModeRejected(omittedConfirmationMode.ConfirmationMode);
            AssertConfirmationModeRejected("ui");
            AssertConfirmationPlan("coordinate-controller", "coordinate-controller", requiresFocus: false,
                "confirm_blueprint_placement_at_coordinate");
            AssertConfirmationModeRejected("UI");
            AssertConfirmationModeRejected("coordinate_controller");
            AssertConfirmationModeRejected(string.Empty);
            AssertConfirmationModeRejected(null);

            AssertCleanupPlan("none", 0, Array.Empty<PlacementCleanupAction>());
            AssertCleanupPlan("none", 2, PlacementCleanupAction.UndoConfirmedPlacement, PlacementCleanupAction.UndoConfirmedPlacement);
            AssertCleanupPlan("island-blueprint", 1, PlacementCleanupAction.CancelIslandBlueprint, PlacementCleanupAction.UndoConfirmedPlacement);
            AssertPlacementKindRejected("unavailable");
            AssertPlacementKindRejected("other");
        }

        static void AssertCleanupPlan(string kind, int confirms, params PlacementCleanupAction[] expected)
        {
            PlacementCleanupAction[] actual = CreatePlacementCleanupPlan(kind, confirms).ToArray();
            if (!actual.SequenceEqual(expected))
            {
                throw new InvalidOperationException("placement cleanup regression did not preserve action order.");
            }
        }

        static void AssertConfirmationPlan(string? mode, string expectedMode, bool requiresFocus, string expectedCommand)
        {
            ConfirmationPlan actual = CreateConfirmationPlan(mode);
            if (!string.Equals(actual.Mode, expectedMode, StringComparison.Ordinal) ||
                actual.RequiresFocus != requiresFocus ||
                !string.Equals(actual.Command, expectedCommand, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("platform-group-copy confirmation regression did not preserve the selected plan.");
            }
        }

        static void AssertConfirmationModeRejected(string? mode)
        {
            try
            {
                CreateConfirmationPlan(mode);
            }
            catch (InvalidOperationException)
            {
                return;
            }
            throw new InvalidOperationException("platform-group-copy confirmation regression accepted an unsupported mode.");
        }

        static ConfirmationPlan CreateConfirmationPlan(string? mode)
        {
            if (string.Equals(mode, "ui", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "platform-group-copy UI confirmation is disabled because the bridge never sends operating-system input; use coordinate-controller.");
            }
            if (string.Equals(mode, "coordinate-controller", StringComparison.Ordinal))
            {
                return new ConfirmationPlan("coordinate-controller", requiresFocus: false,
                    "confirm native platform group placement at coordinate", "confirm_blueprint_placement_at_coordinate");
            }
            throw new InvalidOperationException("platform-group-copy confirmationMode must be explicitly coordinate-controller.");
        }

        static void AssertPlacementKindRejected(string kind)
        {
            try
            {
                CreatePlacementCleanupPlan(kind, 0).ToArray();
            }
            catch (InvalidOperationException)
            {
                return;
            }
            throw new InvalidOperationException("placement cleanup regression accepted " + kind + ".");
        }

        static IEnumerable<PlacementCleanupAction> CreatePlacementCleanupPlan(string placementKind, int confirmedPlacementActions)
        {
            if (confirmedPlacementActions < 0)
            {
                throw new InvalidOperationException("confirmed placement action count cannot be negative.");
            }
            if (string.Equals(placementKind, "island-blueprint", StringComparison.Ordinal))
            {
                yield return PlacementCleanupAction.CancelIslandBlueprint;
            }
            else if (!string.Equals(placementKind, "none", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("platform-group-copy cleanup requires placement kind none or island-blueprint, got " + placementKind);
            }
            for (int undoIndex = confirmedPlacementActions; undoIndex > 0; undoIndex--)
            {
                yield return PlacementCleanupAction.UndoConfirmedPlacement;
            }
        }

        private enum PlacementCleanupAction
        {
            CancelIslandBlueprint,
            UndoConfirmedPlacement
        }

        private sealed class ConfirmationPlan
        {
            public ConfirmationPlan(string mode, bool requiresFocus, string description, string command)
            {
                Mode = mode;
                RequiresFocus = requiresFocus;
                Description = description;
                Command = command;
            }

            public string Mode { get; }
            public bool RequiresFocus { get; }
            public string Description { get; }
            public string Command { get; }
        }

        static List<int> ResolveAndAssertGroupSources(string bridgeRoot, PlatformGroupCopyScenario config)
        {
            using JsonDocument response = RunBridgeCommand(bridgeRoot, "read configured platform-group-copy sources", "list_islands",
                new Dictionary<string, string> { { "limit", "500" } }, 10);
            JsonElement items = response.RootElement.GetProperty("data").GetProperty("items");
            var ids = new List<int>();
            foreach (GroupSource source in config.Sources)
            {
                JsonElement match = items.EnumerateArray().FirstOrDefault(item =>
                    item.GetProperty("x").GetInt32() == source.X && item.GetProperty("y").GetInt32() == source.Y &&
                    item.GetProperty("z").GetInt32() == source.Z);
                if (match.ValueKind == JsonValueKind.Undefined ||
                    !string.Equals(GetStringOrEmpty(match, "definition"), source.Definition, StringComparison.Ordinal) ||
                    !string.Equals(GetStringOrEmpty(match, "rotation"), source.Rotation, StringComparison.Ordinal) ||
                    match.GetProperty("buildings").GetInt32() != source.Buildings)
                {
                    throw new Exception($"configured source mismatch at ({source.X}, {source.Y}, {source.Z}); expected {source.Definition}/{source.Rotation}/{source.Buildings}");
                }
                ids.Add(match.GetProperty("id").GetInt32());
            }
            return ids;
        }

        static void AssertExactIslandAt(string bridgeRoot, GroupSource source, GroupOffset offset)
        {
            int islandId = WaitForIslandAt(bridgeRoot, source.X + offset.X, source.Y + offset.Y, source.Z + offset.Z,
                definitionMatches: null, timeoutSeconds: PlatformGroupCopyTimeoutSeconds, expectedBuildingCount: source.Buildings);
            using JsonDocument response = RunBridgeCommand(bridgeRoot, "verify translated platform group island", "list_islands",
                new Dictionary<string, string> { { "limit", "500" } }, 10);
            JsonElement match = response.RootElement.GetProperty("data").GetProperty("items").EnumerateArray()
                .First(item => item.GetProperty("id").GetInt32() == islandId);
            if (!string.Equals(GetStringOrEmpty(match, "definition"), source.Definition, StringComparison.Ordinal) ||
                !string.Equals(GetStringOrEmpty(match, "rotation"), source.Rotation, StringComparison.Ordinal))
            {
                throw new Exception($"translated island {islandId} mismatch at ({source.X + offset.X}, {source.Y + offset.Y}, {source.Z + offset.Z})");
            }
        }

        private sealed class PlatformGroupCopyScenario
        {
            public int Rotation { get; set; }
            public string? ConfirmationMode { get; set; }
            public List<GroupSource> Sources { get; set; } = new List<GroupSource>();
            public List<GroupOffset> TargetOffsets { get; set; } = new List<GroupOffset>();
        }

        private sealed class GroupSource
        {
            public string Name { get; set; } = string.Empty;
            public string Definition { get; set; } = string.Empty;
            public string Rotation { get; set; } = string.Empty;
            public int Buildings { get; set; }
            public int X { get; set; }
            public int Y { get; set; }
            public int Z { get; set; }
        }

        private sealed class GroupOffset
        {
            public int X { get; set; }
            public int Y { get; set; }
            public int Z { get; set; }
            public int AnchorX { get; set; }
            public int AnchorY { get; set; }
            public int AnchorZ { get; set; }
        }

        private sealed class GroupTarget
        {
            public GroupTarget(GroupSource source, GroupOffset offset) { X = source.X + offset.X; Y = source.Y + offset.Y; Z = source.Z + offset.Z; }
            public int X { get; }
            public int Y { get; }
            public int Z { get; }
        }
    }
}
