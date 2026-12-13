using System.Text.Json.Nodes;

internal sealed record IslandBatchSnapshot(uint IslandId, JsonArray Layout, string LocalLayoutSha256);

internal static class IslandBatchSnapshotContract
{
    internal static IslandBatchSnapshot ParseSingle(JsonObject data, uint expectedIslandId, int expectedBuildingCount)
    {
        JsonArray items = data["items"] as JsonArray ?? throw new InvalidDataException("island batch snapshot has no items array");
        if (items.Count != 1 || items[0] is not JsonObject item) throw new InvalidDataException("island batch snapshot must contain exactly one item");
        if (item["island"]?["id"]?.GetValue<uint>() != expectedIslandId) throw new InvalidDataException("island batch snapshot item ID does not match the requested island");
        if (item["layout"] is not JsonArray layout || layout.Count != expectedBuildingCount) throw new InvalidDataException("island batch snapshot building layout count is unexpected");
        if (item["localLayoutSha256"]?.GetValue<string>() is not string hash || string.IsNullOrWhiteSpace(hash))
            throw new InvalidDataException("island batch snapshot item has no local layout hash");
        return new IslandBatchSnapshot(expectedIslandId, (JsonArray)layout.DeepClone(), hash);
    }

    internal static void RequireEquivalent(IslandBatchSnapshot source, IslandBatchSnapshot clone)
    {
        if (!JsonNode.DeepEquals(source.Layout, clone.Layout) || !string.Equals(source.LocalLayoutSha256, clone.LocalLayoutSha256, StringComparison.Ordinal))
            throw new InvalidDataException("native blueprint clone layout/configuration differs from the source snapshot");
    }
}
