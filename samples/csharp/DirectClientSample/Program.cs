using Shapez2Automation;

bool allowWrite = args.Contains("--allow-write", StringComparer.OrdinalIgnoreCase);

Shapez2AutomationSdk sdk = Shapez2AutomationSdk
    .ConnectDefault(defaultTimeout: TimeSpan.FromSeconds(10), allowWrite: allowWrite)
    .WithTelemetry(t => Console.WriteLine($"[telemetry] {t.Operation} ok={t.Ok} elapsed={t.Elapsed.TotalMilliseconds:F1}ms"));

DoctorReport doctor = (await sdk.Meta.GetDoctorAsync()).RequireData();
Console.WriteLine($"phase={doctor.Phase}, targetTestSave={doctor.TargetTestSaveLoaded}, writeAllowed={doctor.WriteCommandsAllowed}");

CapabilityCatalog catalog = (await sdk.Meta.GetCapabilitiesAsync()).RequireData();
Console.WriteLine($"capabilities={catalog.Commands.Count}, ping={catalog.Find("ping")?.Stability}");

IReadOnlyList<IslandSummary> islands = await sdk.Islands.ListAllAsync();
Console.WriteLine($"islands={islands.Count}");

if (allowWrite && doctor.TargetTestSaveLoaded && doctor.WriteCommandsAllowed)
{
    await using GraphicsSettingsScope gfx = await sdk.Graphics.EnterMinimalScopeAsync();
    Console.WriteLine($"Applied minimal graphics token={gfx.SnapshotToken}; exiting scope restores automatically.");
}
