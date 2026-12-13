using System.Reflection;
using Core.Dependency;
using Game.Content.Features;
using Game.Orchestration;

namespace Shapez2AutomationBridge;

internal static class FixtureShapeItemAuthority
{
    private const string DependencyContainerFieldName = "DependencyContainer";

    internal static bool TryConfigureItemProducer(
        GameSessionOrchestrator session,
        object buildingConfiguration,
        string shapeHash,
        out string resolvedShapeHash,
        out string error)
    {
        resolvedShapeHash = string.Empty;
        error = string.Empty;

        if (buildingConfiguration is not ItemProducerConfiguration itemProducerConfiguration)
        {
            error = $"resourceItemCode requires ItemProducerConfiguration, got {buildingConfiguration?.GetType().FullName ?? "null"}";
            return false;
        }

        if (!TryResolveShapeItem(session, shapeHash, out ShapeItem shapeItem, out error)) return false;
        itemProducerConfiguration.ResourceItem = shapeItem;
        resolvedShapeHash = shapeItem.Definition.Hash ?? string.Empty;
        return true;
    }

    internal static bool TryResolveShapeItem(GameSessionOrchestrator session, string shapeHash, out ShapeItem shapeItem, out string error)
    {
        shapeItem = null;
        error = string.Empty;
        FieldInfo dependencyContainerField = typeof(GameSessionOrchestrator).GetField(
            DependencyContainerFieldName,
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (session == null ||
            dependencyContainerField?.GetValue(session) is not IDependencyContainer dependencyContainer)
        {
            error = "active GameSessionOrchestrator DependencyContainer is unavailable for shape item configuration";
            return false;
        }

        if (!dependencyContainer.TryResolve(out IShapeDefinitionFactory shapeDefinitionFactory) ||
            shapeDefinitionFactory == null)
        {
            error = "GameSessionOrchestrator DependencyContainer could not resolve IShapeDefinitionFactory";
            return false;
        }
        if (!dependencyContainer.TryResolve(out IShapeRegistry shapeRegistry) || shapeRegistry == null)
        {
            error = "GameSessionOrchestrator DependencyContainer could not resolve IShapeRegistry";
            return false;
        }
        if (!shapeDefinitionFactory.TryCreateShapeDefinition(shapeHash, out ShapeDefinition shapeDefinition) ||
            shapeDefinition == null)
        {
            error = $"invalid resourceItemCode shape hash: {shapeHash}";
            return false;
        }

        shapeItem = shapeRegistry.GetItem(shapeDefinition.Id);
        if (shapeItem?.Definition == null)
        {
            error = $"shape registry returned no item for resourceItemCode: {shapeHash}";
            return false;
        }

        return true;
    }
}
