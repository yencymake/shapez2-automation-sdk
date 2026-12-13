namespace Shapez2AutomationBridge;

internal static class NativeGeneratorQuotaContract
{
    internal const string SimulationModule = "5f628619-12c5-4b3f-a02f-bb266ad3bc91";
    // Installed native Game.Content.dll IL, audited 2026-10-28. Re-audit instead
    // of substituting another generator algorithm when any signature changes.
    internal static readonly (string Type, string Method, int ParameterCount, string Sha256)[] Methods = {
        ("ItemProducerSimulation", "Update", 2, "b18745075ed9740aec920c0610eb4a47e6cf904dfd1cdc1abd8d9d1fd8350d4a"),
        ("FluidProducerSimulation", "Update", 2, "41472e2d09ec7d54422419b72350f873e4158a6364b4c68949a9b310de521d07"),
        ("FluidProducerSimulation", "CurrentSupply", 2, "555be3e9ecf0abaabd84b959354f86d5c4f310f0ff249aaf97843023778ee107"),
        ("FluidProducerSimulation", "CurrentSupply", 3, "a239e0cabc5dd5d44de032e26c72aa369268f196dec688eeb71a57fa5e4fb71a"),
        ("FluidProducerSimulation", "Take", 4, "6426874cea113cbe9c0c51b012b658de0646790a0b44602b71a410dc2c773f45")
    };
}
