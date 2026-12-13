using System;

namespace Shapez2AutomationBridge;

internal sealed class BridgeCommandException : Exception
{
    internal BridgeCommandException(string code, string category, string message, string nextAction, bool? retryable, string writeOutcome)
        : base(message)
    {
        Code = code;
        Category = category;
        NextAction = nextAction;
        Retryable = retryable;
        WriteOutcome = writeOutcome;
    }

    internal string Code { get; }
    internal string Category { get; }
    internal string NextAction { get; }
    internal bool? Retryable { get; }
    internal string WriteOutcome { get; }
}

internal static class BridgeCommandFailures
{
    internal static BridgeCommandException InvalidParameter(string message) =>
        new BridgeCommandException("invalid_parameter", "validation", message,
            "Correct the rejected parameter and consult capabilities before submitting again.", false, "not-dispatched");

    internal static BridgeCommandException UnknownOperation(string operation) =>
        new BridgeCommandException("unknown_operation", "validation", "unknown op: " + operation,
            "Read capabilities and submit a supported operation.", false, "not-dispatched");

    internal static BridgeCommandException WriteNotAuthorized() =>
        new BridgeCommandException("write_not_authorized", "authorization", "write command requires allowWrite=true",
            "Re-read the command requirements and explicitly authorize the write if intended.", false, "not-dispatched");

    internal static BridgeCommandException TestSaveProfileRequired(string message) =>
        new BridgeCommandException("test_save_profile_required", "configuration", message,
            "Configure the exact fixed test-save profile and restart the game before writing.", false, "not-dispatched");

    internal static BridgeCommandException TargetTestSaveRequired(string message) =>
        new BridgeCommandException("target_test_save_required", "authorization", message,
            "Load the configured fixed test save, then re-read status before writing.", false, "not-dispatched");

    internal static BridgeCommandException BridgeProcessChanged(string message) =>
        new BridgeCommandException("bridge_process_changed", "session-conflict", message,
            "Re-read status and rebind the command to the current bridge process.", false, "not-dispatched");

    internal static BridgeCommandException BridgeInstanceChanged(string message) =>
        new BridgeCommandException("bridge_instance_changed", "session-conflict", message,
            "Re-read status and inspect the active session before continuing.", false, "not-dispatched");

    internal static BridgeCommandException SavegameChanged(string message) =>
        new BridgeCommandException("savegame_changed", "session-conflict", message,
            "Re-read status and inspect the active save before continuing.", false, "not-dispatched");

    internal static BridgeCommandException SessionUnavailable(string message) =>
        new BridgeCommandException("session_unavailable", "availability", message,
            "Query status and retry only after the session reports ready.", true, "not-dispatched");

    internal static BridgeCommandException NativeUnsupported(string message) =>
        new BridgeCommandException("native_unsupported", "native-capability", message,
            "Use a capability advertised for this native game build; no fallback was applied.", false, "not-dispatched");

    internal static BridgeCommandException NativeBusy(string message) =>
        new BridgeCommandException("native_busy", "native-state", message,
            "Inspect the active native operation and wait for it to finish before retrying.", false, "not-dispatched");

    internal static BridgeCommandException NativeRefused(string message) =>
        new BridgeCommandException("native_refused", "native-result", message,
            "Inspect native status before deciding whether another request is appropriate.", false, "rejected");
}
