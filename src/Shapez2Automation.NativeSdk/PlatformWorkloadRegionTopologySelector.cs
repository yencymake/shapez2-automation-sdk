using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game.Core.Simulation;

namespace Shapez2Automation.NativeSdk;

internal sealed class PlatformWorkloadRegionLaneOwner
{
    internal object Simulation { get; set; }
    internal int BuildingId { get; set; }
    internal string[] MemberPaths { get; set; } = Array.Empty<string>();
}

internal sealed class PlatformWorkloadRegionLaneCandidate
{
    internal object Lane { get; set; }
    internal string LaneType { get; set; }
    internal object NextReceiver { get; set; }
    internal bool NextReceiverReadComplete { get; set; }
    internal string NextReceiverError { get; set; }
    internal List<PlatformWorkloadRegionLaneOwner> Owners { get; } = new List<PlatformWorkloadRegionLaneOwner>();
}

internal sealed class PlatformWorkloadRegionSelection
{
    internal PlatformWorkloadRegionLaneCandidate Input { get; set; }
    internal PlatformWorkloadRegionLaneCandidate Processing { get; set; }
    internal PlatformWorkloadRegionLaneCandidate Output { get; set; }
    internal PlatformWorkloadRegionLaneCandidate SuccessorLane { get; set; }
    internal object SuccessorEndpoint { get; set; }
    internal List<PlatformWorkloadRegionLaneCandidate> Providers { get; } = new List<PlatformWorkloadRegionLaneCandidate>();
    internal List<PlatformWorkloadRegionLaneCandidate> CaptureLanes { get; } = new List<PlatformWorkloadRegionLaneCandidate>();
}

internal sealed class PlatformWorkloadJunctionLaneRoles
{
    internal IItemLane[] Inputs { get; init; } = Array.Empty<IItemLane>();
    internal IItemLane[] Outputs { get; init; } = Array.Empty<IItemLane>();
}

internal static class PlatformWorkloadRegionTopologySelector
{
    internal static bool TryReadSplitterNextLanes(IItemReceiver distributor, out IItemReceiver[] nextLanes, out string error)
    {
        nextLanes = null;
        error = string.Empty;
        if (distributor == null)
        {
            error = "splitter-distributor-unavailable";
            return false;
        }
        FieldInfo field = distributor.GetType().GetField("NextLanes", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (distributor.GetType() != typeof(SplittingItemDistributor) ||
            !string.Equals(distributor.GetType().Module.ModuleVersionId.ToString("D"), "bf489bf4-be05-445d-812a-5dae97f7b832", StringComparison.OrdinalIgnoreCase) ||
            field?.FieldType != typeof(IItemReceiver[]) || field.GetValue(distributor) is not IItemReceiver[] values || values.Length != 2)
        {
            error = "splitter-next-lanes-field-or-values-not-audited";
            return false;
        }
        nextLanes = values;
        return true;
    }

    internal static bool HasOnePhysicalSimulationOwner(IReadOnlyList<PlatformWorkloadRegionLaneOwner> owners)
    {
        if (owners == null || owners.Count == 0) return false;
        object simulation = owners[0].Simulation;
        return simulation != null && owners.All(owner => ReferenceEquals(owner.Simulation, simulation));
    }

    internal static bool HasSupportedDirectProvider(PlatformWorkloadRegionLaneCandidate provider, Func<string, bool> isSupported)
    {
        return provider != null && provider.Owners.Count == 1 && provider.Owners[0].Simulation != null && isSupported(provider.LaneType);
    }

    internal static bool TryValidateInputSource(object targetLane, IReadOnlyList<PlatformWorkloadRegionLaneCandidate> candidates,
        Func<object, bool> isSelectedLane, Func<string, bool> isSupported, out string error)
    {
        error = string.Empty;
        PlatformWorkloadRegionLaneCandidate[] sources = candidates?.Where(candidate =>
            candidate != null && ReferenceEquals(candidate.NextReceiver, targetLane) && !ReferenceEquals(candidate.Lane, targetLane)).ToArray()
            ?? Array.Empty<PlatformWorkloadRegionLaneCandidate>();
        if (sources.Length == 0)
        {
            error = "direct-input-provider-missing";
            return false;
        }
        foreach (PlatformWorkloadRegionLaneCandidate source in sources)
        {
            if (isSelectedLane(source.Lane)) continue;
            if (!HasSupportedDirectProvider(source, isSupported))
            {
                error = "direct-input-provider-unsupported-or-ambiguous:" + (source.LaneType ?? "unknown");
                return false;
            }
        }
        return true;
    }

    internal static bool TryReadJunctionLaneRoles(object simulation, string simulationType, out PlatformWorkloadJunctionLaneRoles roles, out string error)
    {
        roles = null;
        error = string.Empty;
        if (simulationType == "Splitter1To2Simulation" && simulation is SplitterSimulation<PrioritySplitterSimulationState> splitter && simulation.GetType().FullName == "Splitter1To2Simulation")
        {
            FieldInfo input = FindInstanceField(splitter.GetType(), "InputLane");
            FieldInfo outputs = FindInstanceField(splitter.GetType(), "_OutputLanes");
            if (input?.FieldType != typeof(BeltLane) || outputs?.FieldType != typeof(BeltLane[]) ||
                input.GetValue(splitter) is not IItemLane inputLane || outputs.GetValue(splitter) is not BeltLane[] outputLanes || outputLanes.Length != 2)
            {
                error = "splitter-lane-fields-or-values-not-audited";
                return false;
            }
            roles = new PlatformWorkloadJunctionLaneRoles { Inputs = new[] { inputLane }, Outputs = outputLanes.Cast<IItemLane>().ToArray() };
            return true;
        }
        if (simulationType == "MergerSimulation" && simulation is MergerSimulation merger)
        {
            FieldInfo inputs = FindInstanceField(merger.GetType(), "_InputLanes");
            FieldInfo output = FindInstanceField(merger.GetType(), "OutputLane");
            if (inputs?.FieldType != typeof(BeltLane[]) || output?.FieldType != typeof(BeltLane) ||
                inputs.GetValue(merger) is not BeltLane[] inputLanes || inputLanes.Length != 2 ||
                output.GetValue(merger) is not IItemLane outputLane)
            {
                error = "merger-lane-fields-or-values-not-audited";
                return false;
            }
            roles = new PlatformWorkloadJunctionLaneRoles { Inputs = inputLanes.Cast<IItemLane>().ToArray(), Outputs = new[] { outputLane } };
            return true;
        }
        error = "junction-lane-runtime-type-not-audited";
        return false;
    }

    private static FieldInfo FindInstanceField(Type type, string name)
    {
        for (Type cursor = type; cursor != null; cursor = cursor.BaseType)
        {
            FieldInfo field = cursor.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (field != null) return field;
        }
        return null;
    }

    private sealed class ObjectReferenceComparer : IEqualityComparer<object>
    {
        public new bool Equals(object left, object right) => ReferenceEquals(left, right);
        public int GetHashCode(object value) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);
    }
    private static readonly IEqualityComparer<object> ReferenceComparer = new ObjectReferenceComparer();

    internal static bool TrySelect(
        IReadOnlyList<PlatformWorkloadRegionLaneCandidate> lanes,
        bool islandEnumerationComplete,
        int selectedBuildingId,
        object selectedSimulation,
        Func<string, bool> isCaptureSupportedLaneType,
        Func<object, bool> isLaneReference,
        Func<object, bool> isCaptureSupportedEndpoint,
        Func<object, int> endpointOwnerCount,
        out PlatformWorkloadRegionSelection selection,
        out string error)
    {
        selection = null;
        error = null;
        if (!islandEnumerationComplete)
        {
            error = "island-lane-enumeration-incomplete";
            return false;
        }
        if (lanes == null || lanes.Count == 0 || selectedBuildingId <= 0 || selectedSimulation == null)
        {
            error = "selected-owner-or-lane-universe-unavailable";
            return false;
        }
        foreach (PlatformWorkloadRegionLaneCandidate lane in lanes)
        {
            if (lane.Lane == null || !lane.NextReceiverReadComplete)
            {
                error = "lane-next-receiver-not-audited:" + (lane.LaneType ?? "unknown") + ":" + (lane.NextReceiverError ?? "unavailable");
                return false;
            }
        }

        PlatformWorkloadRegionLaneCandidate FindSelected(string role)
        {
            string path = "RotatorSimulation::" + role;
            PlatformWorkloadRegionLaneCandidate[] matches = lanes.Where(candidate => candidate.Owners.Any(owner =>
                owner.BuildingId == selectedBuildingId && ReferenceEquals(owner.Simulation, selectedSimulation) &&
                owner.MemberPaths.Count(memberPath => string.Equals(memberPath, path, StringComparison.Ordinal)) == 1)).ToArray();
            if (matches.Length != 1 || matches[0].Owners.Count != 1 || matches[0].Owners.Count(owner =>
                    owner.BuildingId == selectedBuildingId && ReferenceEquals(owner.Simulation, selectedSimulation)) != 1 ||
                !isCaptureSupportedLaneType(matches[0].LaneType))
            {
                return null;
            }
            return matches[0];
        }

        var result = new PlatformWorkloadRegionSelection
        {
            Input = FindSelected("InputLane"),
            Processing = FindSelected("ProcessingLane"),
            Output = FindSelected("OutputLane"),
        };
        if (result.Input == null || result.Processing == null || result.Output == null ||
            ReferenceEquals(result.Input.Lane, result.Processing.Lane) ||
            ReferenceEquals(result.Input.Lane, result.Output.Lane) ||
            ReferenceEquals(result.Processing.Lane, result.Output.Lane))
        {
            error = "selected-rotator-three-lane-roles-not-unique-and-supported";
            return false;
        }

        foreach (PlatformWorkloadRegionLaneCandidate lane in lanes)
        {
            if (lane.NextReceiver != null && ReferenceEquals(lane.NextReceiver, result.Input.Lane) && !ReferenceEquals(lane.Lane, result.Input.Lane))
            {
                if (!isCaptureSupportedLaneType(lane.LaneType) || lane.Owners.Count != 1 || lane.Owners[0].Simulation == null)
                {
                    error = "direct-input-provider-unsupported-or-owner-ambiguous:" + lane.LaneType;
                    return false;
                }
                result.Providers.Add(lane);
            }
        }
        if (result.Providers.Count == 0)
        {
            error = "selected-rotator-input-provider-missing";
            return false;
        }

        if (result.Output.NextReceiver == null)
        {
            error = "selected-rotator-output-successor-missing";
            return false;
        }
        if (isLaneReference(result.Output.NextReceiver))
        {
            PlatformWorkloadRegionLaneCandidate[] targets = lanes.Where(candidate => ReferenceEquals(candidate.Lane, result.Output.NextReceiver)).ToArray();
            if (targets.Length != 1 || targets[0].Owners.Count != 1 || targets[0].Owners[0].Simulation == null || !isCaptureSupportedLaneType(targets[0].LaneType))
            {
                error = "direct-output-successor-unsupported-or-owner-ambiguous";
                return false;
            }
            result.SuccessorLane = targets[0];
        }
        else
        {
            if (!isCaptureSupportedEndpoint(result.Output.NextReceiver) || endpointOwnerCount(result.Output.NextReceiver) != 1)
            {
                error = "direct-output-endpoint-unsupported-or-owner-ambiguous";
                return false;
            }
            result.SuccessorEndpoint = result.Output.NextReceiver;
        }

        HashSet<object> selectedRefs = new HashSet<object>(ReferenceComparer)
        {
            result.Input.Lane, result.Processing.Lane, result.Output.Lane,
        };
        foreach (PlatformWorkloadRegionLaneCandidate selected in new[] { result.Input, result.Processing, result.Output })
        {
            if (selected.NextReceiver != null && !selectedRefs.Contains(selected.NextReceiver) &&
                !(ReferenceEquals(selected, result.Output) && ReferenceEquals(selected.NextReceiver, result.SuccessorLane?.Lane ?? result.SuccessorEndpoint)))
            {
                error = "selected-rotator-unexpected-external-edge";
                return false;
            }
        }

        result.CaptureLanes.AddRange(new[] { result.Input, result.Processing, result.Output });
        result.CaptureLanes.AddRange(result.Providers);
        if (result.SuccessorLane != null && !result.CaptureLanes.Any(candidate => ReferenceEquals(candidate.Lane, result.SuccessorLane.Lane)))
        {
            result.CaptureLanes.Add(result.SuccessorLane);
        }
        selection = result;
        return true;
    }
}
