using System;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private static JObject BuildingPreservedStateSnapshot(GameSessionOrchestrator session, BuildingModel building)
    {
        var action = new ActionModifyBuildings(session.MapModel, session.LocalPlayer,
            new ModifyBuildingsPayload(new[] { new DeleteBuildingPayload(building, false) }), false);
        var payload = NativeBuildingEditContract.CaptureState(action, new[] { new DeleteBuildingPayload(building, false) });
        if (payload.Count != 1) throw new InvalidOperationException("building-state-snapshot-count-mismatch");
        byte[] bytes = payload[0].SerializedState;
        using var sha = SHA256.Create();
        var result = new JObject {
            ["serializedBytes"] = bytes.Length,
            ["sha256"] = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(),
            ["nativeVersion"] = payload[0].AdditionalDataSavegameVersion.ToString()
        };
        if (building.State.Is<ItemProducerSimulationState>(out var state)) {
            result["type"] = nameof(ItemProducerSimulationState);
            result["itemShape"] = (state.OutputLaneState.Item as ShapeItem)?.Definition.Hash;
            result["progressRaw"] = state.OutputLaneState.Progress_S.Value;
        }
        return result;
    }
}
