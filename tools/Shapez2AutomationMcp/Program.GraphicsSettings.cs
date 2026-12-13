using System.Text.Json.Nodes;
using Shapez2Automation;

internal static partial class Program
{
    private static JsonObject GraphicsSettingsTool() => new()
    {
        ["name"] = "shapez2_automation_graphics_settings",
        ["description"] = "Snapshot native quality settings, apply minimal or one whitelisted option, or restore a session token; verifies actual consumers. Writes require allowWrite and fixed-save gates.",
        ["inputSchema"] = new JsonObject
        {
            ["type"] = "object",
            ["required"] = new JsonArray("action"),
            ["properties"] = new JsonObject
            {
                ["action"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("snapshot", "minimal", "set", "restore") },
                ["token"] = new JsonObject { ["type"] = "string" },
                ["option"] = new JsonObject { ["type"] = "string" },
                ["value"] = new JsonObject { ["type"] = "string" },
                ["allowWrite"] = new JsonObject { ["type"] = "boolean" },
                ["observeOnly"] = new JsonObject { ["type"] = "boolean" },
                ["root"] = new JsonObject { ["type"] = "string" },
                ["timeout"] = new JsonObject { ["type"] = "number", ["exclusiveMinimum"] = 0, ["maximum"] = 600 },
            },
            ["additionalProperties"] = false,
            ["allOf"] = new JsonArray(
                WriteActionRule("minimal", "token"),
                WriteActionRule("restore", "token"),
                WriteActionRule("set", "token", "option", "value")),
        },
    };

    private static JsonObject WriteActionRule(string action, params string[] required)
    {
        JsonObject schema = new() { ["if"] = new JsonObject { ["properties"] = new JsonObject { ["action"] = new JsonObject { ["const"] = action } }, ["required"] = new JsonArray("action") } };
        JsonArray allRequired = new(required.Append("allowWrite").Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());
        JsonObject properties = new();
        foreach (string name in required) properties[name] = new JsonObject { ["type"] = "string" };
        properties["allowWrite"] = new JsonObject { ["const"] = true };
        schema["then"] = new JsonObject { ["required"] = allRequired, ["properties"] = properties };
        return schema;
    }

    private static JsonNode ExecuteGraphicsSettings(JsonObject args)
    {
        string action = args["action"]?.GetValue<string>() ?? string.Empty;
        if (action is not ("snapshot" or "minimal" or "set" or "restore"))
            throw new ArgumentException($"Unsupported graphics action: {action}");

        if (action == "snapshot")
        {
            bool capture = args["observeOnly"]?.GetValue<bool>() != true;
            return RunSdk(args, allowWrite: false, (sdk, ct) => sdk.Graphics.SnapshotAsync(capture, ct: ct));
        }

        string token = RequireNonEmptyString(args, "token");
        bool allowWrite = args["allowWrite"]?.GetValue<bool>() == true;
        if (!allowWrite)
            return new JsonObject { ["ok"] = false, ["error"] = "write_not_authorized", ["message"] = "Graphics mutation requires allowWrite=true." };

        return action switch
        {
            "minimal" => RunSdk(args, allowWrite: true, (sdk, ct) => sdk.Graphics.ApplyMinimalAsync(token, ct: ct)),
            "restore" => RunSdk(args, allowWrite: true, (sdk, ct) => sdk.Graphics.RestoreAsync(token, ct: ct)),
            "set" => RunSdk(args, allowWrite: true, (sdk, ct) => sdk.Graphics.SetOptionAsync(
                token,
                RequireNonEmptyString(args, "option"),
                RequireNonEmptyString(args, "value"),
                ct: ct)),
            _ => throw new ArgumentException($"Unsupported graphics action: {action}"),
        };
    }
}
