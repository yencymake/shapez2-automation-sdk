namespace Shapez2Automation.Sdk.Tests;

internal static class RuntimeConditionFixtures
{
    internal static int Verify()
    {
        int assertions = 0;
        void Require(bool value, string message) { assertions++; if (!value) throw new InvalidOperationException(message); }
        RuntimeConditionSample Sample(long time, int frame, long? ticks, bool? focused, bool? visible, bool? minimized, int pid = 100, string bridge = "bridge", string save = "save", bool? foreground = null) => new()
        {
            BridgeInstanceId = bridge, BridgeProcessId = pid, SavegameInternalUuid = save,
            MonotonicTimestamp = time, MonotonicFrequency = 1000, FrameCount = frame,
            SimulationTicks = ticks, SimulationTicksPerSecond = 1000,
            ApplicationFocused = focused, WindowVisible = visible, WindowMinimized = minimized, WindowForeground = foreground
        };

        RuntimeConditionComparison first = RuntimeConditionPolicy.Compare(null!, Sample(1000, 10, 500, true, true, false), "focused");
        Require(first.Status == "not-evaluated" && first.Reason == "two-samples-required", "one isolated sample must not claim a performance comparison");

        RuntimeConditionComparison focused = RuntimeConditionPolicy.Compare(Sample(1000, 10, 500, true, true, false), Sample(3000, 70, 500, true, true, false), "focused");
        Require(focused.Status == "comparable" && focused.FramesPerSecond == 30 && focused.SimulationTickDelta == 0 &&
            focused.SimulationTicksPerWallSecond == null && focused.SimulationRateReason == "simulation-time-did-not-advance",
            "same-identity focused samples report measured frame rate but no guessed simulation rate when ticks do not advance");

        RuntimeConditionComparison unfocused = RuntimeConditionPolicy.Compare(Sample(1000, 10, 500, false, true, false), Sample(2000, 40, 600, false, true, false), "visible-unfocused");
        Require(unfocused.Status == "comparable" && unfocused.SimulationSeconds == 0.1, "visible and unfocused samples remain comparable");

        RuntimeConditionComparison minimized = RuntimeConditionPolicy.Compare(Sample(1000, 10, 500, false, true, false), Sample(2000, 40, 600, false, true, true), "visible-unfocused");
        Require(minimized.Status == "not-comparable" && minimized.Reason == "window-is-minimized", "minimized window is explicitly not comparable");

        RuntimeConditionComparison unavailable = RuntimeConditionPolicy.Compare(Sample(1000, 10, 500, false, null, null), Sample(2000, 40, 600, false, null, null), "visible-unfocused");
        Require(unavailable.Status == "not-comparable" && unavailable.Reason == "window-state-unavailable", "unobservable window state is not treated as hidden or visible");

        RuntimeConditionSample background = Sample(1000, 10, 500, true, true, false, foreground: false);
        RuntimeConditionSample stillBackground = Sample(2000, 40, 600, true, true, false, foreground: false);
        RuntimeConditionComparison windowsBackground = RuntimeConditionPolicy.Compare(background, stillBackground, "visible-unfocused", useWindowsForeground: true);
        Require(windowsBackground.Status == "comparable" && windowsBackground.FramesPerSecond == 30,
            "an observed Windows background window remains comparable despite Unity reporting focused");

        RuntimeConditionSample foreground = Sample(2000, 40, 600, false, true, false, foreground: true);
        Require(RuntimeConditionPolicy.Compare(background, foreground, "visible-unfocused", useWindowsForeground: true).Reason == "window-is-foreground",
            "an actual Windows foreground window is rejected despite Unity reporting unfocused");

        RuntimeConditionSample missingForeground = Sample(2000, 40, 600, false, true, false);
        Require(RuntimeConditionPolicy.Compare(background, missingForeground, "visible-unfocused", useWindowsForeground: true).Reason == "window-foreground-unavailable",
            "an unobserved Windows foreground owner cannot certify an interval");

        RuntimeConditionSample previouslyForeground = Sample(1000, 10, 500, false, true, false, foreground: true);
        Require(RuntimeConditionPolicy.Compare(previouslyForeground, stillBackground, "visible-unfocused", useWindowsForeground: true).Reason == "window-is-foreground",
            "changing from Windows foreground to background makes the first interval incomparable");

        RuntimeConditionSample windowsMinimized = Sample(2000, 40, 600, true, true, true, foreground: false);
        Require(RuntimeConditionPolicy.Compare(background, windowsMinimized, "visible-unfocused", useWindowsForeground: true).Reason == "window-is-minimized",
            "a Windows background window must be unminimized for comparison");

        Require(RuntimeConditionPolicy.Compare(background, stillBackground, "focused", useWindowsForeground: true).Status == "comparable",
            "the focused policy continues to use Unity focus");

        RuntimeConditionComparison identity = RuntimeConditionPolicy.Compare(Sample(1000, 10, 500, true, true, false), Sample(2000, 40, 600, true, true, false, pid: 101), "focused");
        Require(identity.Status == "not-comparable" && identity.Reason == "session-identity-changed", "different game identity prevents comparison");

        RuntimeConditionComparison notFocused = RuntimeConditionPolicy.Compare(Sample(1000, 10, 500, true, true, false), Sample(2000, 40, 600, false, true, false), "focused");
        Require(notFocused.Status == "not-comparable" && notFocused.Reason == "application-not-focused", "focused policy rejects an unfocused sample");

        RuntimeConditionComparison unrestricted = RuntimeConditionPolicy.Compare(Sample(1000, 10, 500, true, true, false), Sample(2000, 40, 600, false, null, null), "unrestricted");
        Require(unrestricted.Status == "comparable", "unrestricted policy does not require observable focus or window state");

        BridgeCommandException denied = BridgeCommandFailures.WriteNotAuthorized();
        BridgeCommandException busy = BridgeCommandFailures.NativeBusy("native busy");
        BridgeCommandException refused = BridgeCommandFailures.NativeRefused("native refused");
        Require(denied.Code == "write_not_authorized" && denied.WriteOutcome == "not-dispatched" && denied.Retryable == false,
            "write denial carries a stable reason and proven no-dispatch outcome");
        Require(busy.Code == "native_busy" && busy.WriteOutcome == "not-dispatched" && refused.Code == "native_refused" && refused.WriteOutcome == "rejected",
            "native busy and refusal are explicit typed categories with distinct outcomes");
        Console.WriteLine($"PASS runtime condition and typed failure contracts: {assertions} assertions");
        return 0;
    }
}
