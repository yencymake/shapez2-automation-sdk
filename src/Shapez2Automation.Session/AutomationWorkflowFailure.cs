using System.Text.Json.Nodes;

namespace Shapez2Automation;

internal sealed class WorkflowFailureException : Exception
{
    internal WorkflowFailureException(string code, string category, string message, bool? retryable, string writeOutcome, string nextAction)
        : base(message)
    {
        Code = code; Category = category; Retryable = retryable; WriteOutcome = writeOutcome; NextAction = nextAction;
    }
    internal string Code { get; }
    internal string Category { get; }
    internal bool? Retryable { get; }
    internal string WriteOutcome { get; }
    internal string NextAction { get; }
    internal JsonObject ToJson() => new()
    {
        ["reasonCode"] = Code, ["category"] = Category, ["nextAction"] = NextAction,
        ["retryable"] = Retryable.HasValue ? JsonValue.Create(Retryable.Value) : null,
        ["writeOutcome"] = WriteOutcome
    };
}

internal static class WorkflowFailureDetails
{
    internal static JsonObject FromException(Exception error, string? lastCommandId, bool responseReceived)
    {
        if (error is WorkflowFailureException known) return known.ToJson();
        if (error is WorkflowRejectedException rejected && rejected.Failure is JsonObject failure)
            return failure;
        if (error is TimeoutException)
            return new JsonObject { ["reasonCode"] = "transport_outcome_unknown", ["category"] = "transport",
                ["nextAction"] = lastCommandId == null ? "Inspect the workflow state before deciding what to do next." : "Inspect the response for command " + lastCommandId + " and current status before considering a retry.",
                ["retryable"] = null, ["writeOutcome"] = lastCommandId == null ? "not-dispatched" : "unknown" };
        return new JsonObject { ["reasonCode"] = "workflow_failure_unknown", ["category"] = "unknown",
            ["nextAction"] = lastCommandId == null ? "Correct the reported local condition before sending a command." : "Inspect the command journal and current status before deciding whether to retry.",
            ["retryable"] = null, ["writeOutcome"] = lastCommandId == null ? "not-dispatched" : responseReceived ? "response-received" : "unknown" };
    }

    internal static JsonObject Unknown(string state, string message) => new()
    {
        ["reasonCode"] = state == "unknown" ? "transport_outcome_unknown" : "workflow_failure_unknown",
        ["category"] = state == "unknown" ? "transport" : "unknown",
        ["nextAction"] = "Inspect command status and recorded results before deciding whether to retry.",
        ["retryable"] = null,
        ["writeOutcome"] = "unknown"
    };
}
