using System.Text;
using Game.Core;
using Game.Core.Coordinates;
using Game.Interaction.EntitiesPlacement;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private static PlacementStateSnapshot InspectPlacementState(GameSessionOrchestrator session)
    {
        EntityPlacementRunner placementRunner = session?.PlayerInteractionOrchestrator?.EntityPlacementRunner;
        if (placementRunner == null)
        {
            return PlacementStateSnapshot.Unavailable;
        }

        if (!placementRunner.TryGetCurrentPlacer(out IEntityPlacer currentPlacer))
        {
            return PlacementStateSnapshot.None;
        }

        return currentPlacer.PlacementInput.TryAs(out IBlueprintInput<GlobalChunkCoordinate> _)
            ? PlacementStateSnapshot.IslandBlueprint
            : PlacementStateSnapshot.Other;
    }

    private static void AppendPlacementStateJson(StringBuilder builder, PlacementStateSnapshot state, bool trailingComma)
    {
        builder.Append("\"placement\":{");
        AppendJsonProperty(builder, "available", state.Available, trailingComma: true);
        AppendJsonProperty(builder, "hasActivePlacer", state.HasActivePlacer, trailingComma: true);
        AppendJsonProperty(builder, "kind", state.Kind, trailingComma: false);
        builder.Append('}');
        if (trailingComma)
        {
            builder.Append(',');
        }
    }

    private readonly struct PlacementStateSnapshot
    {
        internal static readonly PlacementStateSnapshot Unavailable = new PlacementStateSnapshot(false, false, "unavailable");
        internal static readonly PlacementStateSnapshot None = new PlacementStateSnapshot(true, false, "none");
        internal static readonly PlacementStateSnapshot IslandBlueprint = new PlacementStateSnapshot(true, true, "island-blueprint");
        internal static readonly PlacementStateSnapshot Other = new PlacementStateSnapshot(true, true, "other");

        internal PlacementStateSnapshot(bool available, bool hasActivePlacer, string kind)
        {
            Available = available;
            HasActivePlacer = hasActivePlacer;
            Kind = kind;
        }

        internal bool Available { get; }
        internal bool HasActivePlacer { get; }
        internal string Kind { get; }
    }
}
