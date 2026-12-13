// Conservative offline footprint sampled from the real native placement probe.
// Evidence: artifacts/building-acceptance-20261028/placement-diagnosis-01/placement-summary.json.
// Only even coordinates 4..16 on both axes were positively sampled; no geometry
// is inferred for unsampled cells or claimed as a full native-content replica.
internal static class AcceptanceFixtureGeometry
{
    internal const int ChunkTileWidth = 20;
    internal const int FirstSourceX = 4;
    internal const int FirstSourceY = 4;
    internal const int SecondSourceX = 8;
    internal const int QuotaRowY = 4;
    internal const int FluidSourceX = 14;
    internal const int SampledBuildableMin = 4;
    internal const int SampledBuildableMax = 16;
    internal const int SampledBuildableStep = 2;
    internal const int RejectedUnbuildableX = 2;
    internal const int RejectedUnbuildableY = 2;

    internal static bool[] CreateConservativeBuildableMask()
    {
        var cells = new bool[ChunkTileWidth * ChunkTileWidth];
        for (int y = SampledBuildableMin; y <= SampledBuildableMax; y += SampledBuildableStep)
            for (int x = SampledBuildableMin; x <= SampledBuildableMax; x += SampledBuildableStep)
                cells[y * ChunkTileWidth + x] = true;
        return cells;
    }
}
