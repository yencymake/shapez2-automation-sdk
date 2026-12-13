using System.Reflection;
using Core.Dependency;
using Game.Core.Blueprint.Exporter;
using Game.Core.Blueprint.Importer;
using Game.Orchestration;

namespace Shapez2AutomationBridge;

internal static class BlueprintRuntimeAuthority
{
    private const string DependencyContainerFieldName = "DependencyContainer";

    internal static bool TryResolve(
        GameSessionOrchestrator session,
        out IBlueprintImporter importer,
        out IBlueprintExporter exporter,
        out string error)
    {
        importer = null;
        exporter = null;
        error = null;
        if (session == null)
        {
            error = "Active GameSessionOrchestrator is unavailable for blueprint service resolution.";
            return false;
        }

        FieldInfo dependencyContainerField = typeof(GameSessionOrchestrator).GetField(
            DependencyContainerFieldName,
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (dependencyContainerField?.GetValue(session) is not IDependencyContainer dependencyContainer)
        {
            error = "GameSessionOrchestrator private DependencyContainer is unavailable for blueprint service resolution.";
            return false;
        }

        if (!dependencyContainer.TryResolve(out importer) || importer == null)
        {
            error = "GameSessionOrchestrator DependencyContainer could not resolve IBlueprintImporter.";
            return false;
        }
        if (!dependencyContainer.TryResolve(out exporter) || exporter == null)
        {
            error = "GameSessionOrchestrator DependencyContainer could not resolve IBlueprintExporter.";
            return false;
        }
        return true;
    }
}
