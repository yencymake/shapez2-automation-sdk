using System;

namespace Shapez2AutomationBridge;

internal sealed class RuntimeConditionSample
{
    internal string BridgeInstanceId { get; set; } = string.Empty;
    internal int BridgeProcessId { get; set; }
    internal string SavegameInternalUuid { get; set; } = string.Empty;
    internal long MonotonicTimestamp { get; set; }
    internal long MonotonicFrequency { get; set; }
    internal int FrameCount { get; set; }
    internal long? SimulationTicks { get; set; }
    internal long? SimulationTicksPerSecond { get; set; }
    internal bool? ApplicationFocused { get; set; }
    internal bool? WindowVisible { get; set; }
    internal bool? WindowMinimized { get; set; }
    internal bool? WindowForeground { get; set; }
}

internal sealed class RuntimeConditionComparison
{
    internal string Status { get; set; } = string.Empty;
    internal string Policy { get; set; } = string.Empty;
    internal string Reason { get; set; } = string.Empty;
    internal double? WallSeconds { get; set; }
    internal long? FrameDelta { get; set; }
    internal double? FramesPerSecond { get; set; }
    internal string FrameRateReason { get; set; } = string.Empty;
    internal long? SimulationTickDelta { get; set; }
    internal double? SimulationSeconds { get; set; }
    internal double? SimulationTicksPerWallSecond { get; set; }
    internal string SimulationRateReason { get; set; } = string.Empty;
}

internal static class RuntimeConditionPolicy
{
    internal static RuntimeConditionComparison Compare(RuntimeConditionSample previous, RuntimeConditionSample current, string policy, bool useWindowsForeground = false)
    {
        string normalized = (policy ?? string.Empty).Trim().ToLowerInvariant();
        var result = new RuntimeConditionComparison { Policy = normalized };
        if (normalized is not ("focused" or "visible-unfocused" or "unrestricted"))
        {
            result.Status = "not-evaluated";
            result.Reason = string.IsNullOrEmpty(normalized) ? "performance-policy-not-selected" : "unknown-performance-policy";
            return result;
        }
        if (previous == null || current == null)
        {
            result.Status = "not-evaluated";
            result.Reason = "two-samples-required";
            return result;
        }
        if (previous.BridgeProcessId != current.BridgeProcessId || previous.BridgeInstanceId != current.BridgeInstanceId ||
            !string.Equals(previous.SavegameInternalUuid, current.SavegameInternalUuid, StringComparison.Ordinal))
        {
            result.Status = "not-comparable";
            result.Reason = "session-identity-changed";
            return result;
        }
        if (previous.MonotonicFrequency <= 0 || previous.MonotonicFrequency != current.MonotonicFrequency || current.MonotonicTimestamp <= previous.MonotonicTimestamp)
        {
            result.Status = "not-comparable";
            result.Reason = "monotonic-interval-unavailable";
            return result;
        }
        if (normalized == "focused" && current.ApplicationFocused != true)
        {
            result.Status = "not-comparable";
            result.Reason = current.ApplicationFocused == false ? "application-not-focused" : "application-focus-unavailable";
            return result;
        }
        if (normalized == "visible-unfocused")
        {
            string reason = VisibleUnfocusedRejection(current, useWindowsForeground);
            if (reason.Length == 0 && useWindowsForeground)
                reason = VisibleUnfocusedRejection(previous, useWindowsForeground);
            if (reason.Length != 0)
            {
                result.Status = "not-comparable";
                result.Reason = reason;
                return result;
            }
        }

        double elapsed = (double)(current.MonotonicTimestamp - previous.MonotonicTimestamp) / current.MonotonicFrequency;
        long frames = (long)current.FrameCount - previous.FrameCount;
        if (elapsed <= 0 || frames < 0)
        {
            result.Status = "not-comparable";
            result.Reason = frames < 0 ? "frame-counter-reset" : "monotonic-interval-unavailable";
            return result;
        }
        result.Status = "comparable";
        result.Reason = "same-session-valid-interval";
        result.WallSeconds = elapsed;
        result.FrameDelta = frames;
        if (frames > 0) result.FramesPerSecond = frames / elapsed;
        else result.FrameRateReason = "frame-counter-did-not-advance";

        if (!previous.SimulationTicks.HasValue || !current.SimulationTicks.HasValue ||
            !previous.SimulationTicksPerSecond.HasValue || previous.SimulationTicksPerSecond != current.SimulationTicksPerSecond ||
            current.SimulationTicksPerSecond <= 0)
        {
            result.SimulationRateReason = "simulation-time-unavailable-or-unit-changed";
            return result;
        }
        long ticks = current.SimulationTicks.Value - previous.SimulationTicks.Value;
        if (ticks < 0)
        {
            result.SimulationRateReason = "simulation-time-reset";
            return result;
        }
        result.SimulationTickDelta = ticks;
        if (ticks > 0)
        {
            result.SimulationSeconds = (double)ticks / current.SimulationTicksPerSecond.Value;
            result.SimulationTicksPerWallSecond = ticks / elapsed;
        }
        else result.SimulationRateReason = "simulation-time-did-not-advance";
        return result;
    }

    private static string VisibleUnfocusedRejection(RuntimeConditionSample sample, bool useWindowsForeground)
    {
        if (useWindowsForeground && sample.WindowForeground != false)
            return sample.WindowForeground == true ? "window-is-foreground" : "window-foreground-unavailable";
        if (!useWindowsForeground && sample.ApplicationFocused != false)
            return sample.ApplicationFocused == true ? "application-is-focused" : "application-focus-unavailable";
        if (sample.WindowVisible == null || sample.WindowMinimized == null) return "window-state-unavailable";
        if (sample.WindowMinimized == true) return "window-is-minimized";
        if (sample.WindowVisible == false) return "window-is-not-visible";
        return string.Empty;
    }
}
