using System;
using System.Reflection;

namespace Shapez2Automation.NativeSdk;

internal sealed class PlatformWorkloadJunctionState
{
    internal byte? Priority { get; init; }
    internal short? Current { get; init; }
    internal byte? Preferred { get; init; }
}

// Shared by the bridge capture and the offline suite so the actual SDK State
// field, content MVID, and junction arbitration members are checked identically.
internal static class PlatformWorkloadJunctionStateReader
{
    private const string ContentMvid = "5f628619-12c5-4b3f-a02f-bb266ad3bc91";

    internal static bool TryRead(object simulation, string simulationType, out PlatformWorkloadJunctionState result, out string error)
    {
        result = null;
        error = string.Empty;
        if (simulation == null || (simulationType != "Splitter1To2Simulation" && simulationType != "MergerSimulation"))
        {
            error = "junction-simulation-type-not-audited";
            return false;
        }

        bool expectedRuntimeType = simulationType == "Splitter1To2Simulation"
            ? simulation is SplitterSimulation<PrioritySplitterSimulationState> && simulation.GetType().FullName == "Splitter1To2Simulation"
            : simulation.GetType() == typeof(MergerSimulation);
        if (!expectedRuntimeType)
        {
            error = "junction-runtime-simulation-type-mismatch";
            return false;
        }

        FieldInfo stateField = null;
        for (Type simulationCursor = simulation.GetType(); simulationCursor != null && stateField == null; simulationCursor = simulationCursor.BaseType)
        {
            stateField = simulationCursor.GetField("State", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        }
        if (stateField == null || stateField.FieldType.Module.ModuleVersionId.ToString("D") != ContentMvid)
        {
            error = "junction-state-field-or-module-not-audited";
            return false;
        }

        object state = stateField.GetValue(simulation);
        if (state == null || state.GetType().Module.ModuleVersionId.ToString("D") != ContentMvid)
        {
            error = "junction-state-instance-or-module-not-audited";
            return false;
        }
        if (simulationType == "Splitter1To2Simulation")
        {
            if (state.GetType() != typeof(PrioritySplitterSimulationState))
            {
                error = "splitter-state-runtime-type-mismatch";
                return false;
            }
            FieldInfo priority = state.GetType().GetField("PrioritizedIndex", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (priority?.FieldType != typeof(byte))
            {
                error = "splitter-priority-field-not-audited";
                return false;
            }
            result = new PlatformWorkloadJunctionState { Priority = (byte)priority.GetValue(state) };
            return true;
        }

        if (state.GetType() != typeof(MergerSimulationState))
        {
            error = "merger-state-runtime-type-mismatch";
            return false;
        }
        FieldInfo current = state.GetType().GetField("CurrentInputIndex", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        FieldInfo preferred = state.GetType().GetField("PreferredInputIndex", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (current?.FieldType != typeof(short) || preferred?.FieldType != typeof(byte))
        {
            error = "merger-arbitration-fields-not-audited";
            return false;
        }
        result = new PlatformWorkloadJunctionState { Current = (short)current.GetValue(state), Preferred = (byte)preferred.GetValue(state) };
        return true;
    }
}
