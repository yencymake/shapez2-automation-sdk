using System;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private static string BuildResponseJson(string id, string op, bool ok, string message, string dataJson, BridgeCommandException failure = null)
    {
        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonProperty(builder, "protocolVersion", ProtocolVersion, trailingComma: true);
        AppendJsonProperty(builder, "id", id, trailingComma: true);
        AppendJsonProperty(builder, "op", op, trailingComma: true);
        AppendJsonProperty(builder, "ok", ok, trailingComma: true);
        AppendJsonProperty(builder, "errorCode", ok ? string.Empty : failure?.Code ?? "command_failed", trailingComma: true);
        AppendJsonProperty(builder, "message", message, trailingComma: true);
        if (!ok)
        {
            builder.Append("\"failure\":");
            builder.Append(FormatFailure(failure));
            builder.Append(',');
        }
        builder.Append("\"data\":");
        builder.Append(string.IsNullOrWhiteSpace(dataJson) ? "{}" : dataJson);
        builder.Append('}');
        return builder.ToString();
    }

    private static string BuildCommandFailureResponse(string id, string op, Exception error)
    {
        if (error is BridgeCommandException failure)
            return BuildResponseJson(id, op, false, failure.Message, "{}", failure);
        return BuildResponseJson(id, op, false, error.GetType().Name + ": " + error.Message, "{}");
    }

    private static string FormatFailure(BridgeCommandException failure)
    {
        if (failure == null)
            return new JObject
            {
                ["reasonCode"] = "unknown",
                ["category"] = "unknown",
                ["nextAction"] = "Inspect the command outcome and latest failure before deciding whether to retry.",
                ["retryable"] = JValue.CreateNull(),
                ["writeOutcome"] = "unknown"
            }.ToString(Formatting.None);
        return new JObject
        {
            ["reasonCode"] = failure.Code,
            ["category"] = failure.Category,
            ["nextAction"] = failure.NextAction,
            ["retryable"] = failure.Retryable.HasValue ? new JValue(failure.Retryable.Value) : JValue.CreateNull(),
            ["writeOutcome"] = failure.WriteOutcome
        }.ToString(Formatting.None);
    }
}
