using System;
using System.Collections.Generic;
using System.Reflection;
using Game.Interaction;

namespace Shapez2AutomationBridge;

internal static class NativeBuildingEditContract
{
    private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    internal static void FinalizeUpdate(GameSessionOrchestrator session) => Finalizer().Invoke(session, null);
    internal static List<PlaceBuildingPayload> CaptureState(ActionModifyBuildings action, IReadOnlyList<DeleteBuildingPayload> delete)
        => (List<PlaceBuildingPayload>)Snapshotter().Invoke(action, new object[] { delete });
    internal static IInteractionMode Interaction(PlayerActionManager manager)
        => InteractionField().GetValue(manager) as IInteractionMode ?? throw new InvalidOperationException("native-player-interaction-mode-unavailable");

    private static MethodInfo Finalizer()
    {
        var method = typeof(GameSessionOrchestrator).GetMethod("FinalizeLogicUpdate", InstanceMembers, null, Type.EmptyTypes, null);
        if (method?.ReturnType != typeof(void) || method.Module.ModuleVersionId.ToString("D") != NativeBuildingEditCompatibility.SessionModule)
            throw new InvalidOperationException("building-edit-native-finalize-mismatch");
        return method;
    }
    private static MethodInfo Snapshotter()
    {
        var method = typeof(ActionModifyBuildings).GetMethod("CreateReversePlacement", InstanceMembers, null, new[] { typeof(IReadOnlyList<DeleteBuildingPayload>) }, null);
        if (method?.ReturnType != typeof(List<PlaceBuildingPayload>) || method.Module.ModuleVersionId.ToString("D") != NativeBuildingEditCompatibility.ActionModule)
            throw new InvalidOperationException("building-edit-native-state-snapshot-mismatch");
        return method;
    }
    private static FieldInfo InteractionField()
    {
        var field = typeof(PlayerActionManager).GetField("InteractionMode", InstanceMembers);
        if (field?.FieldType != typeof(IInteractionMode) || field.Module.ModuleVersionId.ToString("D") != NativeBuildingEditCompatibility.ActionModule)
            throw new InvalidOperationException("native-player-interaction-mode-mismatch");
        return field;
    }
}
