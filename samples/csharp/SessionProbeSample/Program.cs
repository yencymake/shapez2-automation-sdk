using Shapez2Automation;

if (args.Length < 1)
{
    Console.WriteLine("Usage: dotnet run -- <run-dir> [--allow-write]");
    return 2;
}

string runDir = Path.GetFullPath(args[0]);
bool allowWrite = args.Contains("--allow-write", StringComparer.OrdinalIgnoreCase);

await using AutomationSessionScope session = await AutomationSessionManager.PrepareScopeAsync(
    runDir,
    options: new SessionPrepareOptions(Launch: false, AllowWrite: allowWrite),
    closeOptions: new SessionCloseOptions(AllowWrite: true, Handoff: true));

AutomationSessionClient client = session.OpenClient(TimeSpan.FromSeconds(60), allowWrite);
Shapez2AutomationSdk sdk = client.AsSdk();

BridgeResponse ping = (await sdk.Meta.PingAsync()).EnsureSuccess();
Console.WriteLine($"session ping: {ping.Message}");

if (allowWrite)
{
    var batch = new FixtureBatchBuilder()
        .AddIsland("Foundation_1x1", new ChunkCoordinate(22040, 22000, 0), buildings: [
            new FixtureBuildingSpec("SandboxItemProducerDefaultInternalVariant", 4, 4, 0, 0, "CuCuCuCu"),
            new FixtureBuildingSpec("BeltDefaultForwardInternalVariant", 5, 4, 0, 0),
            new FixtureBuildingSpec("TrashDefaultInternalVariant", 6, 4, 0, 0),
        ]);

    AsyncOperationResult created = (await sdk.Islands.CreateFixtureBatchAndWaitAsync(batch, dryRun: false, confirmCreate: true)).RequireData();
    Console.WriteLine($"created islands: {string.Join(",", created.CreatedIslandIds)}");

    if (created.CreatedIslandIds.Count > 0)
    {
        long firstIsland = created.CreatedIslandIds[0];
        var layout = new LayoutPlanBuilder()
            .AddBuilding("extra-belt", firstIsland, "BeltDefaultForwardInternalVariant", 5, 5);
        BridgeResponse dryLayout = (await sdk.Buildings.ApplyLayoutAsync(layout, dryRun: true)).EnsureSuccess();
        Console.WriteLine($"layout dry-run ok={dryLayout.Ok}");

        BlueprintExportResult exported = (await sdk.Blueprints.ExportTypedAsync([firstIsland])).RequireData();
        BlueprintPlacementResult placed = (await sdk.Blueprints.PlaceAsync(
            new BlueprintPlacementRequest(null, exported.Code, 22044, 22000, 0))).RequireData();
        Console.WriteLine($"cloned island ids: {string.Join(",", placed.CreatedIslandIds)}");
    }
}

return 0;
