namespace Shapez2AutomationBridge;

internal static class NativeBuildingEditCompatibility
{
    // Exact native SDK identities, audited 2026-12-17 (1.3.0-rc1); upgrade by re-auditing.
    internal const string SessionModule = "b3e944d8-9aba-4add-bf51-cc2b1dd5fbfd";
    internal const string ActionModule = "8fde1957-1b7d-40de-bb7f-3c181443af26";
    internal static readonly (string TypeName, string Method, int ParameterCount, string Module)[] Methods = {
        ("GameSessionOrchestrator", "FinalizeLogicUpdate", 0, SessionModule),
        ("ActionModifyBuildings", "CreateReversePlacement", 1, ActionModule),
        ("PlayerActionManager", "TryExecuteActionImmediate", 1, ActionModule)
    };
}
