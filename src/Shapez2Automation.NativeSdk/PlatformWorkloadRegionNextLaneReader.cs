using System;
using System.Reflection;
using Game.Core.Simulation;

namespace Shapez2Automation.NativeSdk;

internal static class PlatformWorkloadRegionNextLaneReader
{
    private const string LaneMvid = "620d9886-07b7-4052-af05-21327d681c30";
    private const string FastLaneFullName = "Game.Core.Belts.BeltPath.FastBeltPathLane";

    internal static bool TryRead(IItemLane lane, out IItemReceiver receiver, out string error)
    {
        receiver = null;
        error = null;
        if (lane == null || !string.Equals(lane.GetType().Module.ModuleVersionId.ToString("D"), LaneMvid, StringComparison.OrdinalIgnoreCase))
        {
            error = "lane-type-or-module-not-audited";
            return false;
        }
        Type laneType = lane.GetType();
        bool fast = string.Equals(laneType.FullName, FastLaneFullName, StringComparison.Ordinal);
        if (!fast && laneType.Name != "BeltLane" && laneType.Name != "BeltPathLane" && laneType.Name != "DelayBeltLane")
        {
            error = "lane-type-not-audited:" + (laneType.FullName ?? laneType.Name);
            return false;
        }
        PropertyInfo property = laneType.GetProperty("NextLane", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        MethodInfo getter = property?.GetMethod;
        string expectedDeclaringType = fast ? FastLaneFullName : laneType.Name == "BeltPathLane" ? "BeltPathLane" : "SingleItemLane";
        bool declaringTypeMatches = fast
            ? getter?.DeclaringType == laneType
            : getter?.DeclaringType?.Name == expectedDeclaringType;
        if (property == null || property.GetIndexParameters().Length != 0 || getter == null || getter.IsStatic ||
            !declaringTypeMatches || getter.ReturnType != typeof(IItemReceiver) ||
            !string.Equals(getter.Module.ModuleVersionId.ToString("D"), LaneMvid, StringComparison.OrdinalIgnoreCase))
        {
            error = "unaudited-next-lane-getter:" + (laneType.FullName ?? laneType.Name);
            return false;
        }
        try
        {
            receiver = property.GetValue(lane, null) as IItemReceiver;
            return true;
        }
        catch (Exception exception)
        {
            receiver = null;
            error = "next-lane-getter-threw:" + exception.GetType().Name;
            return false;
        }
    }
}
