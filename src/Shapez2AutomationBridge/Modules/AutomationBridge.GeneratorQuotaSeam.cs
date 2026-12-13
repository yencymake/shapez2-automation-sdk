using System;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
#if BRIDGE_FIXTURE_EXTENSIONS
    private const string BuildProfile = "fixture-extensions";
    private bool HasGeneratorQuotas => generatorQuotas != null;

    private void DisposeGeneratorQuotas()
    {
        if (generatorQuotaSession != null) FinalizeGeneratorQuotaOwner(generatorQuotaSession);
        ClearGeneratorQuotas();
    }
#else
    private const string BuildProfile = "bridge";
    private bool HasGeneratorQuotas => false;

    private void ObserveGeneratorQuotaSession(GameSessionOrchestrator session) { }

    private void DisposeGeneratorQuotas() { }

    private void ClearGeneratorQuotas() { }

    private void RequireNoGeneratorQuota(int buildingId) { }

    private string GeneratorQuota(GameSessionOrchestrator session, string id, string op, System.Collections.Generic.IReadOnlyDictionary<string, string> command)
        => throw new InvalidOperationException("test-build-required:generator-quota");

    private string QuotaAcceptance(GameSessionOrchestrator session, string id, string op, System.Collections.Generic.IReadOnlyDictionary<string, string> command)
        => throw new InvalidOperationException("test-build-required:generator-quota-probe");
#endif
}
