using System;
using System.Linq;
using Game.Core.Blueprint;

namespace Shapez2AutomationBridge;

internal static class NativePlatformBlueprintContent
{
    // In the audited runtime IslandBlueprint.Entry is a reference type without
    // value equality. IslandBlueprint.Equals therefore rejects fresh imports.
    // Inspect content; do not reconstruct or normalize the game's blueprint.
    internal static void RequireEqual(IAnnotatedBlueprint expected, IAnnotatedBlueprint actual)
    {
        if (!(expected?.Blueprint is IslandBlueprint left) || !(actual?.Blueprint is IslandBlueprint right))
            throw new InvalidOperationException("Native blueprint content type is not a platform blueprint.");
        if (left.Entries.Length != right.Entries.Length || left.BuildingCount != right.BuildingCount || left.ChunksCost != right.ChunksCost)
            throw new InvalidOperationException("Native blueprint platform/building counts or chunk cost changed.");
        for (int i = 0; i < left.Entries.Length; i++)
        {
            var a = left.Entries[i];
            var b = right.Entries[i];
            if (a == null || b == null || a.Definition == null || b.Definition == null ||
                !object.Equals(a.Definition.Id, b.Definition.Id) || !a.Chunk_L.Equals(b.Chunk_L) || a.Rotation != b.Rotation)
                throw new InvalidOperationException("Native platform definition or relative transform changed at entry " + i + ".");
            if (a.Configuration == null ? b.Configuration != null :
                b.Configuration == null || !a.Configuration.SequenceEqual(b.Configuration))
                throw new InvalidOperationException("Native platform configuration bytes changed at entry " + i + ".");
            // BuildingBlueprint.Entry already has native value equality for
            // definition id, tile, rotation, and AdditionalConfigData bytes.
            if (a.BuildingBlueprint == null || b.BuildingBlueprint == null || !a.BuildingBlueprint.Equals(b.BuildingBlueprint))
                throw new InvalidOperationException("Native building definitions, transforms, or configurations changed at platform entry " + i + ".");
        }
    }
}
