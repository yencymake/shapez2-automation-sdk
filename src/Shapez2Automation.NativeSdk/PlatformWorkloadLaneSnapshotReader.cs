using System;
using System.Reflection;
using Game.Core.Simulation;

namespace Shapez2Automation.NativeSdk;

internal sealed class PlatformWorkloadLaneSnapshot
{
    internal string Shape { get; init; }
    internal long ProgressRaw { get; init; }
    internal long? RateRaw { get; init; }
    internal long? DelayRaw { get; init; }
    internal long? MaxStepCacheRaw { get; init; }
    internal System.Collections.Generic.IReadOnlyList<PlatformWorkloadLaneSlotSnapshot> Slots { get; init; }
    internal int? PathCapacity { get; init; }
    internal bool? PathCanMoveUnsafe { get; init; }
    internal bool? PathHasBeenModifiedExternally { get; init; }
    internal long? PathLengthRaw { get; init; }
    internal long? PathSlotLengthRaw { get; init; }
}

internal sealed class PlatformWorkloadLaneSlotSnapshot
{
    internal string Shape { get; init; }
    internal long ProgressRaw { get; init; }
}

// Shared with the native SDK offline verifier so the exact reader used by the
// bridge is exercised against constructed SDK lane instances.
internal static class PlatformWorkloadLaneSnapshotReader
{
    private const string LaneMvid = "620d9886-07b7-4052-af05-21327d681c30";

    internal static PlatformWorkloadLaneSnapshot Capture(IItemLane lane, Func<IBeltItem, string> shapeCode)
    {
        if (lane == null || (lane is not BeltLane && lane is not DelayBeltLane && lane is not BeltPathLane) ||
            !string.Equals(lane.GetType().Module.ModuleVersionId.ToString("D"), LaneMvid, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("platform-workload-lane-type-or-module-not-audited");
        }

        FieldInfo stateField = lane.GetType().GetField("State", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        object stateValue = stateField?.GetValue(lane);
        if (stateField == null || stateValue == null ||
            !string.Equals(stateValue.GetType().Module.ModuleVersionId.ToString("D"), LaneMvid, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("platform-workload-state-type-or-module-not-audited");
        }

        var slots = new System.Collections.Generic.List<PlatformWorkloadLaneSlotSnapshot>();
        string shape = null;
        long progressRaw;
        if (lane is BeltPathLane pathLane)
        {
            if (stateValue is not BeltPathLaneState pathState || pathState.Slots == null || pathState.Slots.Count is < 1 or > 512)
            {
                throw new InvalidOperationException("platform-workload-audited-path-state-or-capacity-unavailable");
            }
            foreach (BeltSlotState slot in pathState.Slots)
            {
                string slotShape = slot.Item == null ? null : shapeCode?.Invoke(slot.Item);
                if (slot.Item != null && string.IsNullOrEmpty(slotShape))
                {
                    throw new InvalidOperationException("platform-workload-path-item-shape-unavailable");
                }
                slots.Add(new PlatformWorkloadLaneSlotSnapshot { Shape = slotShape, ProgressRaw = slot.Progress_S.Value });
            }
            progressRaw = 0;
            if (pathLane.GetType() != typeof(BeltPathLane))
            {
                throw new InvalidOperationException("platform-workload-path-runtime-type-not-exact");
            }
        }
        else
        {
            if (stateValue is not BeltLaneState state)
            {
                throw new InvalidOperationException("platform-workload-single-item-state-type-not-audited");
            }
            int itemCount = lane.ItemCount;
            if (itemCount < 0 || itemCount > 1)
            {
                throw new InvalidOperationException("platform-workload-single-item-lane-count-out-of-range");
            }
            shape = itemCount == 0 ? null : shapeCode?.Invoke(lane.GetItem(0));
            if (itemCount == 1 && string.IsNullOrEmpty(shape))
            {
                throw new InvalidOperationException("platform-workload-resident-item-shape-unavailable");
            }
            progressRaw = state.Progress_S.Value;
            slots.Add(new PlatformWorkloadLaneSlotSnapshot { Shape = shape, ProgressRaw = progressRaw });
        }

        long? rate = null;
        long? delay = null;
        long? maxStepCache = null;
        if (lane is BeltLane beltLane)
        {
            FieldInfo speedField = beltLane.GetType().GetField("Speed", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            object speedValue = speedField?.GetValue(beltLane);
            if (speedField == null || speedValue is not IBeltSpeed speed ||
                (speedValue.GetType().Name != "BeltSpeed" && speedValue.GetType().Name != "BuffableBeltSpeed"))
            {
                throw new InvalidOperationException("platform-workload-audited-belt-speed-unavailable");
            }
            rate = speed.StepsPerTick.Value;
            if (rate <= 0)
            {
                throw new InvalidOperationException("platform-workload-nonpositive-belt-rate");
            }

            FieldInfo cacheField = beltLane.GetType().GetField("_MaxStep_S", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (cacheField == null || cacheField.DeclaringType != beltLane.GetType() || cacheField.FieldType != typeof(Steps))
            {
                throw new InvalidOperationException("platform-workload-audited-max-step-cache-unavailable");
            }
            maxStepCache = ((Steps)cacheField.GetValue(beltLane)).Value;
        }
        else if (lane is DelayBeltLane delayLane)
        {
            delay = delayLane.Duration_T.Value;
            if (delay <= 0)
            {
                throw new InvalidOperationException("platform-workload-nonpositive-native-delay");
            }
        }
        else if (lane is BeltPathLane beltPath)
        {
            FieldInfo speedPropertyField = beltPath.GetType().GetField("BeltSpeed", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            object speedValue = speedPropertyField?.GetValue(beltPath);
            if (speedPropertyField == null || speedValue is not IBeltSpeed speed ||
                (speedValue.GetType().Name != "BeltSpeed" && speedValue.GetType().Name != "BuffableBeltSpeed"))
            {
                throw new InvalidOperationException("platform-workload-audited-path-speed-unavailable");
            }
            rate = speed.StepsPerTick.Value;
            if (rate <= 0) throw new InvalidOperationException("platform-workload-nonpositive-path-rate");
            FieldInfo cacheField = beltPath.GetType().GetField("_MaxStep_S", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (cacheField == null || cacheField.DeclaringType != beltPath.GetType() || cacheField.FieldType != typeof(Steps))
                throw new InvalidOperationException("platform-workload-audited-path-max-step-cache-unavailable");
            maxStepCache = ((Steps)cacheField.GetValue(beltPath)).Value;
        }

        int? pathCapacity = null;
        bool? pathCanMoveUnsafe = null;
        bool? pathModified = null;
        long? pathLength = null;
        long? pathSlotLength = null;
        if (lane is BeltPathLane physicalPath)
        {
            BeltPathLaneState pathState = (BeltPathLaneState)stateValue;
            FieldInfo canMove = physicalPath.GetType().GetField("_CanMoveUnsafe", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            PropertyInfo length = physicalPath.GetType().GetProperty("Length_S", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            PropertyInfo slotLength = physicalPath.GetType().GetProperty("SlotLength_S", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (canMove?.FieldType != typeof(bool) || canMove.DeclaringType != typeof(BeltPathLane) ||
                length?.PropertyType != typeof(Steps) || length.GetMethod == null ||
                slotLength?.PropertyType != typeof(Steps) || slotLength.GetMethod == null)
                throw new InvalidOperationException("platform-workload-audited-path-geometry-properties-unavailable");
            pathCapacity = pathState.Slots.Count;
            pathCanMoveUnsafe = (bool)canMove.GetValue(physicalPath);
            pathModified = pathState.HasBeenModifiedExternally;
            pathLength = ((Steps)length.GetValue(physicalPath, null)).Value;
            pathSlotLength = ((Steps)slotLength.GetValue(physicalPath, null)).Value;
        }

        return new PlatformWorkloadLaneSnapshot
        {
            Shape = shape,
            ProgressRaw = progressRaw,
            RateRaw = rate,
            DelayRaw = delay,
            MaxStepCacheRaw = maxStepCache,
            Slots = slots,
            PathCapacity = pathCapacity,
            PathCanMoveUnsafe = pathCanMoveUnsafe,
            PathHasBeenModifiedExternally = pathModified,
            PathLengthRaw = pathLength,
            PathSlotLengthRaw = pathSlotLength,
        };
    }
}
