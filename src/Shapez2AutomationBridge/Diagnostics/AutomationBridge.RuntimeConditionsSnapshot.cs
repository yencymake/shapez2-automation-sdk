using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Game.Core.Simulation;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private RuntimeConditionSample previousRuntimeConditionSample;

    private string BuildRuntimeConditionsJson(GameSessionOrchestrator session, string policy)
    {
        bool isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        WindowObservation window = isWindows ? ObserveCurrentWindow() : WindowObservation.Unavailable("unsupported-platform");
        long? simulationTicks = session?.MapModel?.Simulator == null ? (long?)null : session.MapModel.Simulator.SimulationTime.Value;
        long nativeTicksPerSecond = Ticks.FromMilliSeconds(1000).Value;
        var sample = new RuntimeConditionSample
        {
            BridgeInstanceId = bridgeInstanceId,
            BridgeProcessId = bridgeProcessId,
            SavegameInternalUuid = session?.Savegame?.InternalUuid,
            MonotonicTimestamp = Stopwatch.GetTimestamp(),
            MonotonicFrequency = Stopwatch.Frequency,
            FrameCount = Time.frameCount,
            SimulationTicks = simulationTicks,
            SimulationTicksPerSecond = simulationTicks.HasValue && nativeTicksPerSecond > 0 ? nativeTicksPerSecond : (long?)null,
            ApplicationFocused = Application.isFocused,
            WindowVisible = window.Visible,
            WindowMinimized = window.Minimized,
            WindowForeground = window.Foreground
        };
        RuntimeConditionComparison comparison = RuntimeConditionPolicy.Compare(previousRuntimeConditionSample, sample, policy, isWindows);
        previousRuntimeConditionSample = sample;

        return new JObject
        {
            ["observationStatus"] = "observed",
            ["bridgeInstanceId"] = bridgeInstanceId,
            ["bridgeProcessId"] = bridgeProcessId,
            ["savegameInternalUuid"] = session?.Savegame?.InternalUuid,
            ["sampledUnixMs"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ["applicationFocused"] = sample.ApplicationFocused.HasValue ? new JValue(sample.ApplicationFocused.Value) : JValue.CreateNull(),
            ["applicationFocusSource"] = "UnityEngine.Application.isFocused",
            ["window"] = new JObject
            {
                ["observable"] = window.Visible.HasValue && window.Minimized.HasValue,
                ["reason"] = window.Reason,
                ["handle"] = window.Handle.HasValue ? new JValue(window.Handle.Value) : JValue.CreateNull(),
                ["ownerProcessId"] = window.OwnerProcessId.HasValue ? new JValue(window.OwnerProcessId.Value) : JValue.CreateNull(),
                ["visible"] = window.Visible.HasValue ? new JValue(window.Visible.Value) : JValue.CreateNull(),
                ["minimized"] = window.Minimized.HasValue ? new JValue(window.Minimized.Value) : JValue.CreateNull(),
                ["foreground"] = window.Foreground.HasValue ? new JValue(window.Foreground.Value) : JValue.CreateNull()
            },
            ["frame"] = new JObject
            {
                ["count"] = sample.FrameCount,
                ["monotonicTimestamp"] = sample.MonotonicTimestamp,
                ["monotonicFrequency"] = sample.MonotonicFrequency
            },
            ["simulation"] = new JObject
            {
                ["available"] = sample.SimulationTicks.HasValue,
                ["ticks"] = sample.SimulationTicks.HasValue ? new JValue(sample.SimulationTicks.Value) : JValue.CreateNull(),
                ["tickUnit"] = "Game.Core.Simulation.Ticks.Value",
                ["ticksPerSecond"] = sample.SimulationTicksPerSecond.HasValue ? new JValue(sample.SimulationTicksPerSecond.Value) : JValue.CreateNull(),
                ["timeSource"] = "GameSessionOrchestrator.MapModel.Simulator.SimulationTime"
            },
            ["graphicsActual"] = new JObject
            {
                ["vSyncCount"] = QualitySettings.vSyncCount,
                ["targetFrameRate"] = Application.targetFrameRate,
                ["source"] = "Unity QualitySettings.vSyncCount and Application.targetFrameRate"
            },
            ["performance"] = FormatRuntimeConditionComparison(comparison)
        }.ToString(Formatting.None);
    }

    private static JObject FormatRuntimeConditionComparison(RuntimeConditionComparison value) => new JObject
    {
        ["status"] = value.Status,
        ["policy"] = value.Policy,
        ["reason"] = value.Reason,
        ["wallSeconds"] = value.WallSeconds.HasValue ? new JValue(value.WallSeconds.Value) : JValue.CreateNull(),
        ["frameDelta"] = value.FrameDelta.HasValue ? new JValue(value.FrameDelta.Value) : JValue.CreateNull(),
        ["framesPerSecond"] = value.FramesPerSecond.HasValue ? new JValue(value.FramesPerSecond.Value) : JValue.CreateNull(),
        ["frameRateReason"] = value.FrameRateReason,
        ["simulationTickDelta"] = value.SimulationTickDelta.HasValue ? new JValue(value.SimulationTickDelta.Value) : JValue.CreateNull(),
        ["simulationSeconds"] = value.SimulationSeconds.HasValue ? new JValue(value.SimulationSeconds.Value) : JValue.CreateNull(),
        ["simulationTicksPerWallSecond"] = value.SimulationTicksPerWallSecond.HasValue ? new JValue(value.SimulationTicksPerWallSecond.Value) : JValue.CreateNull(),
        ["simulationRateReason"] = value.SimulationRateReason
    };

    private static WindowObservation ObserveCurrentWindow()
    {
        try
        {
            using Process process = Process.GetCurrentProcess();
            IntPtr handle = process.MainWindowHandle;
            if (handle == IntPtr.Zero) return WindowObservation.Unavailable("current-process-main-window-handle-unavailable");
            uint? ownerProcessId = ObserveWindowOwner(handle);
            if (!ownerProcessId.HasValue) return WindowObservation.Unavailable("window-handle-not-valid");
            if (ownerProcessId != (uint)process.Id)
                return WindowObservation.Unavailable("window-handle-owner-does-not-match-current-process");
            IntPtr foregroundHandle = GetForegroundWindow();
            bool? foreground = foregroundHandle == IntPtr.Zero
                ? false
                : (ObserveWindowOwner(foregroundHandle) is uint fgOwner ? fgOwner == ownerProcessId : (bool?)null);
            return new WindowObservation(handle.ToInt64(), ownerProcessId, IsWindowVisible(handle), IsIconic(handle), foreground, "observed");
        }
        catch (DllNotFoundException) { return WindowObservation.Unavailable("user32-window-inspection-unavailable"); }
        catch (EntryPointNotFoundException) { return WindowObservation.Unavailable("user32-window-inspection-entrypoint-unavailable"); }
        catch (InvalidOperationException) { return WindowObservation.Unavailable("current-process-window-inspection-unavailable"); }
    }

    private static uint? ObserveWindowOwner(IntPtr handle) =>
        handle != IntPtr.Zero && GetWindowThreadProcessId(handle, out uint owner) != 0 && owner != 0 ? owner : (uint?)null;

    [DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);

    [DllImport("user32.dll", EntryPoint = "GetForegroundWindow", ExactSpelling = true)]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", EntryPoint = "IsWindowVisible", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr handle);

    [DllImport("user32.dll", EntryPoint = "IsIconic", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr handle);

    private sealed class WindowObservation
    {
        internal WindowObservation(long? handle, uint? ownerProcessId, bool? visible, bool? minimized, bool? foreground, string reason)
        {
            Handle = handle; OwnerProcessId = ownerProcessId; Visible = visible; Minimized = minimized; Foreground = foreground; Reason = reason;
        }
        internal long? Handle { get; }
        internal uint? OwnerProcessId { get; }
        internal bool? Visible { get; }
        internal bool? Minimized { get; }
        internal bool? Foreground { get; }
        internal string Reason { get; }
        internal static WindowObservation Unavailable(string reason) => new WindowObservation(null, null, null, null, null, reason);
    }
}
