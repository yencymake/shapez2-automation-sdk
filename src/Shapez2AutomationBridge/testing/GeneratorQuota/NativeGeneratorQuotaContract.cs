namespace Shapez2AutomationBridge;

internal static class NativeGeneratorQuotaContract
{
    internal const string SimulationModule = "bf489bf4-be05-445d-812a-5dae97f7b832";
    // Installed native Game.Content.dll IL, audited 2026-12-17 (1.3.0-rc1). Re-audit instead
    // of substituting another generator algorithm when any signature changes.
    internal static readonly (string Type, string Method, int ParameterCount, string Sha256)[] Methods = {
        ("ItemProducerSimulation", "Update", 2, "7ec162fea7be7150f4058da29a11a70621f6f6b72e5f8ea4ed25697d40ef840f"),
        ("FluidProducerSimulation", "Update", 2, "928bfe22b31eaac087e9e0b566a6770b094a97eeca0850e8863fbe4e203e15b4"),
        ("FluidProducerSimulation", "CurrentSupply", 2, "5c5c5010337621e0f5ecd0a5dc9af3dec535cea314ecbaec9f0cacddb99ee433"),
        ("FluidProducerSimulation", "CurrentSupply", 3, "c8af927c54315f64cb02361b13c66679efdd8e85c5976bbc0d9904d6ef6d9332"),
        ("FluidProducerSimulation", "Take", 4, "ec04a3e54f237399689adbd98e2f8e4195cee181d7bbcdf0a948c0f4ea3251b9")
    };
}
