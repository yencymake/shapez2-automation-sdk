using Newtonsoft.Json.Linq;

internal enum FollowupDefinitionKind { Platform, Building }

internal sealed record FollowupDefinitionLookup(string Operation, string DefinitionId, bool Found, JObject Response);

// Shared by live preflight and the real offline bridge command pump. Platform
// definitions are enumerated without filters; building filters are supported.
internal static class FollowupDefinitionLookupHelper
{
    internal static FollowupDefinitionLookup Exact(
        Func<string, Dictionary<string, string>, JObject> send,
        FollowupDefinitionKind kind,
        string definitionId)
    {
        string operation = kind == FollowupDefinitionKind.Platform ? "definition_status" : "building_definition_status";
        Dictionary<string, string> fields = kind == FollowupDefinitionKind.Platform
            ? new Dictionary<string, string>()
            : new Dictionary<string, string> { ["filter"] = definitionId, ["limit"] = "200" };
        JObject response = send(operation, fields);
        JArray definitions = response["data"]?["definitions"] as JArray ?? new JArray();
        bool found = definitions.Any(row => string.Equals((string)row["id"], definitionId, StringComparison.Ordinal));
        return new FollowupDefinitionLookup(operation, definitionId, found, response);
    }
}
