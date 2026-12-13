namespace Shapez2AutomationBridge;

internal static class NativeBuildingEditCompatibility
{
    // Exact native SDK identities, audited 2026-10-28; upgrade by re-auditing.
    internal const string SessionModule = "abc00d58-e794-4590-86eb-7a4007737c67";
    internal const string ActionModule = "e28180c4-b9eb-451f-9843-74884d821060";
    internal static readonly (string TypeName, string Method, int ParameterCount, string Module)[] Methods = {
        ("GameSessionOrchestrator", "FinalizeLogicUpdate", 0, SessionModule),
        ("ActionModifyBuildings", "CreateReversePlacement", 1, ActionModule),
        ("PlayerActionManager", "TryExecuteActionImmediate", 1, ActionModule)
    };
}
