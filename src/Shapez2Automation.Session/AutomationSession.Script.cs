using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Shapez2Automation;

namespace Shapez2Automation;

internal static partial class AutomationSession
{
    // Bounds cap accidental Cartesian expansion before any write is dispatched.
    private const int MaximumMatrixCases = 64, MaximumScriptSteps = 256;
    private static readonly Regex Template = new(@"\$\{([A-Za-z0-9_.-]+)\}", RegexOptions.CultureInvariant);

    private static JsonObject RunScript(string directory, JsonObject manifest, SessionScriptOptions options, WorkflowTransport transport)
    {
        JsonNode parsed = JsonNode.Parse(File.ReadAllText(options.ScriptPath)) ?? throw new ArgumentException("workflow script is empty");
        JsonObject script = parsed as JsonObject ?? throw new ArgumentException("workflow script must be an object");
        if (script.Any(pair => pair.Key is not ("matrix" or "steps" or "cleanup"))) throw new ArgumentException("unknown workflow script property");
        JsonArray steps = script["steps"] as JsonArray ?? throw new ArgumentException("workflow steps must be an array");
        if (steps.Count == 0 || steps.Count > MaximumScriptSteps) throw new ArgumentException("workflow steps must contain 1..256 entries");
        JsonArray cleanupSteps = !script.ContainsKey("cleanup") ? new JsonArray() : script["cleanup"] as JsonArray ?? throw new ArgumentException("cleanup must be an array");
        JsonObject? matrixSpec = !script.ContainsKey("matrix") ? null : script["matrix"] as JsonObject ?? throw new ArgumentException("matrix must be an object of array axes");
        List<JsonObject> cases = ExpandMatrix(matrixSpec);
        JsonObject[] stepObjects = ValidateSteps(steps, cleanupSteps);
        ValidateTemplateReferences(stepObjects, cleanupSteps, matrixSpec);
        // Read-only validation binds command descriptors before any script write can be dispatched.
        BindLive(manifest, transport);
        transport.Journal = (op, fields, response) => Journal(directory, manifest, op, fields, response);
        JsonObject capabilities = transport.Data("capabilities", new());
        if (capabilities["commands"] is not JsonArray advertised) throw new InvalidDataException("capabilities did not return a command array");
        var descriptors = advertised.OfType<JsonObject>().Where(row => row["op"] is JsonValue).ToDictionary(row => row["op"]!.GetValue<string>(), row => row);
        foreach (JsonObject step in stepObjects.Concat(cleanupSteps.OfType<JsonObject>())) {
            string op = step["op"]!.GetValue<string>();
            if (!descriptors.TryGetValue(op, out JsonObject? descriptor)) throw new ArgumentException("unsupported operation: " + op);
            if (op is "save_game" or "open_test_save" or "cleanup_bridge_files") throw new ArgumentException("session scripts cannot save, change session, or remove recovery evidence");
            ValidateDescriptorParameters(step, descriptor);
        }
        foreach (JsonObject matrix in cases) {
            var preflightContext = new JsonObject { ["matrix"] = matrix.DeepClone(), ["steps"] = new JsonObject() };
            foreach (JsonObject step in stepObjects) {
                ValidateWritePreflight(step, descriptors, options, preflightContext);
                preflightContext["steps"]![step["name"]!.GetValue<string>()] = new JsonObject { ["ok"] = true, ["data"] = new JsonObject() };
            }
            foreach (JsonObject cleanup in cleanupSteps.OfType<JsonObject>()) ValidateWritePreflight(cleanup, descriptors, options, preflightContext);
        }
        var caseResults = new JsonArray();
        manifest["scriptCases"] = caseResults; manifest["state"] = "running"; Save(directory, manifest);
        Exception? failure = null;
        for (int caseIndex = 0; caseIndex < cases.Count; caseIndex++) {
            JsonObject matrix = cases[caseIndex];
            var context = new JsonObject { ["matrix"] = matrix.DeepClone(), ["steps"] = new JsonObject() };
            var caseResult = new JsonObject { ["caseIndex"] = caseIndex, ["matrix"] = matrix.DeepClone(), ["state"] = "running", ["steps"] = context["steps"]!.DeepClone() };
            caseResults.Add(caseResult); Save(directory, manifest);
            try {
                foreach (JsonObject step in stepObjects) {
                    string name = step["name"]!.GetValue<string>();
                    string op = step["op"]!.GetValue<string>();
                    var values = ResolveParameters(step["parameters"] as JsonObject, context);
                    if (op == "port_flow_observation" && values.GetValueOrDefault("action") == "start" && string.IsNullOrWhiteSpace(values.GetValueOrDefault("token")))
                        values["token"] = Guid.NewGuid().ToString("N");
                    bool write = RequiresWrite(op, descriptors[op], values);
                    if (write) values["allowWrite"] = "true";
                    if (write) RegisterRestoration(manifest, op, values, caseIndex);
                    Save(directory, manifest);
                    if (write) BindLive(manifest, transport);
                    JsonObject response = transport.Send(op, values);
                    string? originalCommandId = response["id"]?.GetValue<string>();
                    context["steps"]![name] = response.DeepClone(); caseResult["steps"] = context["steps"]!.DeepClone(); Save(directory, manifest);
                    if (response["ok"]?.GetValue<bool>() != true) throw new WorkflowRejectedException(response);
                    if (response["data"]?["state"]?.GetValue<string>() == "pending") {
                        string statusOp, tokenKey;
                        if (op == "create_fixture_batch") { statusOp = "fixture_batch_status"; tokenKey = "operationId"; }
                        else if (op == "delete_islands") { statusOp = "island_operation_status"; tokenKey = "planToken"; }
                        else if (op == "feature_action") { statusOp = "feature_operation_status"; tokenKey = "operationId"; }
                        else throw new InvalidOperationException("pending step requires a supported explicit completion observer: " + op);
                        string token = response["data"]![tokenKey]!.GetValue<string>();
                        if (string.IsNullOrWhiteSpace(token)) throw new InvalidDataException("pending operation did not return its completion token");
                        var observer = new Dictionary<string, string> { [tokenKey] = token };
                        if (op == "feature_action") foreach (string key in new[] { "serviceId", "expectedServiceInstanceId" })
                            observer[key] = values.GetValueOrDefault(key) ?? throw new InvalidDataException("feature operation service binding missing");
                        do {
                            response = transport.Send(statusOp, observer);
                            context["steps"]![name] = response.DeepClone(); caseResult["steps"] = context["steps"]!.DeepClone(); Save(directory, manifest);
                        } while (response["ok"]?.GetValue<bool>() == true && response["data"]?["state"]?.GetValue<string>() == "pending");
                        string finalState = response["data"]?["state"]?.GetValue<string>() ?? "unknown";
                        SetOperationCompletion(manifest, originalCommandId, finalState);
                        Save(directory, manifest);
                        if (response["ok"]?.GetValue<bool>() != true || response["data"]?["state"]?.GetValue<string>() != "succeeded") throw new WorkflowRejectedException(response);
                    }
                    if (step["assert"] is JsonArray assertions) foreach (JsonObject assertion in assertions.Cast<JsonObject>()) {
                        JsonNode? actual = Select(response, assertion["path"]!.GetValue<string>());
                        JsonNode? expected = ResolveNode(assertion["equals"], context);
                        if (!JsonNode.DeepEquals(actual, expected)) throw new InvalidOperationException($"assertion failed for {name}:{assertion["path"]}; actual={actual?.ToJsonString()}, expected={expected?.ToJsonString()}");
                    }
                    caseResult["steps"] = context["steps"]!.DeepClone(); Save(directory, manifest);
                }
                caseResult["state"] = "succeeded";
            }
            catch (Exception error) {
                failure = error; caseResult["state"] = "failed"; caseResult["error"] = error.Message;
                if (error is WorkflowRejectedException rejected && rejected.Failure != null) caseResult["failure"] = rejected.Failure.DeepClone();
            }
            finally {
                var cleanupErrors = new JsonArray();
                ReconcileUnknownCommands(directory, manifest, transport);
                ReconcilePendingOperations(directory, manifest, transport);
                bool unresolved = HasUnresolvedCommands(manifest);
                if (unresolved) cleanupErrors.Add("unresolved command outcome; deferred all cleanup until response reconciliation");
                foreach (JsonObject cleanup in cleanupSteps.OfType<JsonObject>().Reverse()) {
                    if (unresolved) break;
                    try {
                        Dictionary<string, string> values = ResolveParameters(cleanup["parameters"] as JsonObject, context);
                        string cleanupOp = cleanup["op"]!.GetValue<string>();
                        bool write = RequiresWrite(cleanupOp, descriptors[cleanupOp], values);
                        if (write) values["allowWrite"] = "true";
                        if (write) BindLive(manifest, transport);
                        JsonObject response = transport.Send(cleanup["op"]!.GetValue<string>(), values);
                        if (response["ok"]?.GetValue<bool>() != true) throw new WorkflowRejectedException(response);
                    } catch (Exception error) {
                        cleanupErrors.Add("script cleanup: " + error.Message);
                        ReconcileUnknownCommands(directory, manifest, transport);
                        unresolved = HasUnresolvedCommands(manifest);
                    }
                }
                ReleaseRestorations(directory, manifest, transport, cleanupErrors, caseIndex);
                if (!unresolved && !HasUnresolvedCommands(manifest)) ReleaseResources(directory, manifest, transport, cleanupErrors);
                else unresolved = true;
                caseResult["cleanupErrors"] = cleanupErrors;
                if (cleanupErrors.Count != 0) { failure ??= new InvalidOperationException(cleanupErrors[0]?.GetValue<string>() ?? "case resource recovery incomplete"); caseResult["state"] = "failed"; }
                Save(directory, manifest);
            }
            if (failure != null) break;
        }
        manifest["state"] = failure == null ? "ready" : "run-failed"; Save(directory, manifest);
        JsonObject? failureDetails = failure switch {
            WorkflowRejectedException rejected => rejected.Failure ?? WorkflowFailureDetails.Unknown("failed", rejected.Message),
            null => null,
            _ => WorkflowFailureDetails.FromException(failure, transport.LastCommandId, transport.LastCommandResponseReceived)
        };
        return WorkflowTransport.Envelope(failure == null, "session-run", failure == null ? "succeeded" : "failed", failure?.Message ?? "all script cases and cleanup completed", new JsonObject { ["cases"] = caseResults.DeepClone(), ["manifestPath"] = ManifestPath(directory) }, failureDetails);
    }

    private static List<JsonObject> ExpandMatrix(JsonObject? matrix)
    {
        var cases = new List<JsonObject> { new() };
        if (matrix == null) return cases;
        foreach (var axis in matrix) {
            if (string.IsNullOrWhiteSpace(axis.Key) || !Regex.IsMatch(axis.Key, @"^[A-Za-z0-9_-]+$", RegexOptions.CultureInvariant)) throw new ArgumentException("matrix axis name is invalid: " + axis.Key);
            JsonArray values = axis.Value as JsonArray ?? throw new ArgumentException("matrix axes must be arrays");
            if (values.Count == 0 || (long)cases.Count * values.Count > MaximumMatrixCases) throw new ArgumentException("matrix must contain 1..64 cases");
            if (values.Any(value => value is JsonObject or JsonArray)) throw new ArgumentException("matrix axis values must be JSON scalars");
            var next = new List<JsonObject>();
            foreach (JsonObject row in cases) foreach (JsonNode? value in values) { var expanded = (JsonObject)row.DeepClone(); expanded[axis.Key] = value?.DeepClone(); next.Add(expanded); }
            cases = next;
        }
        return cases;
    }

    private static JsonObject[] ValidateSteps(JsonArray steps, JsonArray cleanup)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<JsonObject>();
        foreach (JsonNode? node in steps) {
            JsonObject step = node as JsonObject ?? throw new ArgumentException("every workflow step must be an object");
            if (step.Any(pair => pair.Key is not ("name" or "op" or "parameters" or "assert"))) throw new ArgumentException("workflow step has an unknown property");
            string name = step["name"]?.GetValue<string>() ?? throw new ArgumentException("each step requires a name");
            string op = step["op"]?.GetValue<string>() ?? throw new ArgumentException("each step requires an op");
            if (string.IsNullOrWhiteSpace(name) || !Regex.IsMatch(name, @"^[A-Za-z0-9_-]+$", RegexOptions.CultureInvariant) || !names.Add(name)) throw new ArgumentException("step names must be unique safe identifiers");
            if (string.IsNullOrWhiteSpace(op)) throw new ArgumentException("step op cannot be empty");
            if (step.ContainsKey("parameters") && step["parameters"] is not JsonObject) throw new ArgumentException($"parameters for {name} must be an object");
            if (step.ContainsKey("assert")) {
                JsonArray assertions = step["assert"] as JsonArray ?? throw new ArgumentException($"assert for {name} must be an array");
                foreach (JsonNode? assertionNode in assertions) {
                    JsonObject assertion = assertionNode as JsonObject ?? throw new ArgumentException($"assertions for {name} must be objects");
                    if (assertion.Any(pair => pair.Key is not ("path" or "equals")) || assertion["path"]?.GetValue<string>() is not string path || string.IsNullOrWhiteSpace(path) || !assertion.ContainsKey("equals"))
                        throw new ArgumentException($"assertion for {name} requires only path and equals");
                }
            }
            result.Add(step);
        }
        foreach (JsonNode? cleanupNode in cleanup) {
            JsonObject item = cleanupNode as JsonObject ?? throw new ArgumentException("every cleanup operation must be an object");
            if (item.Any(pair => pair.Key is not ("op" or "parameters")) || item["op"]?.GetValue<string>() is not string op || string.IsNullOrWhiteSpace(op)) throw new ArgumentException("cleanup operation requires only op and parameters");
            if (item.ContainsKey("parameters") && item["parameters"] is not JsonObject) throw new ArgumentException("cleanup parameters must be an object");
        }
        return result.ToArray();
    }

    private static void ValidateTemplateReferences(IEnumerable<JsonObject> steps, JsonArray cleanup, JsonObject? matrix)
    {
        var knownSteps = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonObject step in steps) {
            string name = step["name"]!.GetValue<string>();
            ValidateNodeReferences(step["parameters"], matrix, knownSteps);
            knownSteps.Add(name);
            if (step["assert"] is JsonArray assertions)
                foreach (JsonObject assertion in assertions.Cast<JsonObject>()) ValidateNodeReferences(assertion["equals"], matrix, knownSteps);
        }
        foreach (JsonObject item in cleanup.OfType<JsonObject>()) ValidateNodeReferences(item["parameters"], matrix, knownSteps);
    }

    private static void ValidateNodeReferences(JsonNode? node, JsonObject? matrix, HashSet<string> knownSteps)
    {
        if (node is JsonObject obj) { foreach (var pair in obj) ValidateNodeReferences(pair.Value, matrix, knownSteps); return; }
        if (node is JsonArray array) { foreach (JsonNode? value in array) ValidateNodeReferences(value, matrix, knownSteps); return; }
        if (node is not JsonValue scalar || !scalar.TryGetValue<string>(out string? text)) return;
        foreach (Match match in Template.Matches(text)) {
            string[] parts = match.Groups[1].Value.Split('.');
            if (parts[0] == "matrix" && parts.Length > 1 && matrix?.ContainsKey(parts[1]) == true) continue;
            if (parts[0] == "steps" && parts.Length > 1 && knownSteps.Contains(parts[1])) continue;
            throw new ArgumentException("template reference must name an existing matrix axis or prior step: " + match.Value);
        }
    }

    private static void ValidateDescriptorParameters(JsonObject step, JsonObject descriptor)
    {
        if (step["parameters"] is not JsonObject parameters) return;
        var accepted = (descriptor["parameters"] as JsonArray)?.Select(value => value?.GetValue<string>() ?? "").ToHashSet(StringComparer.Ordinal)
            ?? throw new InvalidDataException("command descriptor has no parameter catalog: " + descriptor["op"]);
        foreach (var parameter in parameters)
            if (!accepted.Contains(parameter.Key) || parameter.Key is "id" or "op" or "issuedUnixMs" or "expectedBridgeInstanceId" or "expectedSavegameUuid" or "allowWrite")
                throw new ArgumentException("script parameter is unsupported or reserved: " + parameter.Key);
    }

    private static void ValidateWritePreflight(JsonObject item, IReadOnlyDictionary<string, JsonObject> descriptors, SessionScriptOptions options, JsonObject context)
    {
        string op = item["op"]!.GetValue<string>();
        Dictionary<string, string> parameters = ResolvePreflightParameters(item["parameters"] as JsonObject, context);
        bool write = RequiresWrite(op, descriptors[op], parameters);
        if (write && !options.AllowWrite) throw new ArgumentException("script write operations require --allow-write");
        ValidateConfirmation(op, descriptors[op], parameters, write);
    }

    private static Dictionary<string, string> ResolvePreflightParameters(JsonObject? parameters, JsonObject context)
    {
        var values = new Dictionary<string, string>();
        if (parameters == null) return values;
        foreach (var parameter in parameters) {
            JsonNode? node = ResolvePreflightNode(parameter.Value, context);
            values[parameter.Key] = node is JsonValue scalar && scalar.TryGetValue<string>(out string? text) ? text : node?.ToJsonString() ?? "null";
        }
        return values;
    }

    private static JsonNode? ResolvePreflightNode(JsonNode? node, JsonObject context)
    {
        if (node is JsonObject obj) { var result = new JsonObject(); foreach (var pair in obj) result[pair.Key] = ResolvePreflightNode(pair.Value, context); return result; }
        if (node is JsonArray array) { var result = new JsonArray(); foreach (JsonNode? value in array) result.Add(ResolvePreflightNode(value, context)); return result; }
        if (node is not JsonValue scalar || !scalar.TryGetValue<string>(out string? text)) return node?.DeepClone();
        if (Template.Matches(text).Cast<Match>().Any(match => match.Groups[1].Value.StartsWith("steps.", StringComparison.Ordinal))) return JsonValue.Create("__dynamic_step_value__");
        return ResolveNode(node, context);
    }

    private static bool RequiresWrite(string op, JsonObject descriptor, IReadOnlyDictionary<string, string> parameters)
    {
        if (descriptor["requiresWrite"]?.GetValue<bool>() != true) return false;
        if (parameters.TryGetValue("dryRun", out string? dryRun) && bool.TryParse(dryRun, out bool isDryRun) && isDryRun) return false;
        if (op == "generator_quota" && parameters.GetValueOrDefault("action") == "status") return false;
        if (op == "port_flow_observation" && parameters.GetValueOrDefault("action") == "status") return false;
        return true;
    }

    private static void ValidateConfirmation(string op, JsonObject descriptor, IReadOnlyDictionary<string, string> parameters, bool write)
    {
        if (!write) return;
        string? key = op switch {
            "delete_islands" => "confirmDelete", "create_fixture_batch" => "confirmCreate", "edit_building" => "confirmEdit",
            "feature_action" => "confirmAction",
            "delete_building_action" => "confirmDeleteBuilding", "set_research_level_fixture" => "confirmResearchFixture",
            "building_acceptance_scope" or "generator_quota_probe" => "confirmProbe", _ => null
        };
        if (descriptor["destructive"]?.GetValue<bool>() == true && key == null)
            throw new ArgumentException("session scripts cannot run destructive operations without a catalogued confirmation: " + op);
        if (key != null && (!parameters.TryGetValue(key, out string? value) || !bool.TryParse(value, out bool confirmed) || !confirmed))
            throw new ArgumentException("script write operation requires --" + char.ToLowerInvariant(key[0]) + string.Concat(key.Skip(1).Select(character => char.IsUpper(character) ? "-" + char.ToLowerInvariant(character) : character.ToString())));
    }

    private static Dictionary<string, string> ResolveParameters(JsonObject? parameters, JsonObject context)
    {
        var values = new Dictionary<string, string>();
        if (parameters == null) return values;
        foreach (var value in parameters) {
            JsonNode? node = ResolveNode(value.Value, context);
            values[value.Key] = node is JsonValue scalar && scalar.TryGetValue<string>(out string? text) ? text : node?.ToJsonString() ?? "null";
        }
        return values;
    }

    private static JsonNode? ResolveNode(JsonNode? node, JsonObject context)
    {
        if (node is JsonObject obj) { var output = new JsonObject(); foreach (var pair in obj) output[pair.Key] = ResolveNode(pair.Value, context); return output; }
        if (node is JsonArray array) { var output = new JsonArray(); foreach (var value in array) output.Add(ResolveNode(value, context)); return output; }
        if (node is not JsonValue scalar || !scalar.TryGetValue<string>(out string? text)) return node?.DeepClone();
        Match whole = Template.Match(text);
        if (whole.Success && whole.Index == 0 && whole.Length == text.Length) return Select(context, whole.Groups[1].Value)?.DeepClone();
        return JsonValue.Create(Template.Replace(text, match => {
            JsonNode? value = Select(context, match.Groups[1].Value);
            return value is JsonValue primitive && primitive.TryGetValue<string>(out string? result) ? result : value?.ToJsonString() ?? "null";
        }));
    }

    private static JsonNode? Select(JsonNode node, string path)
    {
        JsonNode? current = node;
        foreach (string key in path.Split('.')) {
            if (current is JsonObject obj && obj.TryGetPropertyValue(key, out current)) continue;
            if (current is JsonArray array && int.TryParse(key, out int index) && index >= 0 && index < array.Count) { current = array[index]; continue; }
            throw new ArgumentException("missing result/template path: " + path);
        }
        return current;
    }

    private static void RegisterRestoration(JsonObject manifest, string op, Dictionary<string, string> values, int caseIndex)
    {
        string? restore = null;
        var parameters = new Dictionary<string, string> { ["allowWrite"] = "true" };
        if (op is "graphics_settings_minimal" or "graphics_settings_set") { restore = "graphics_settings_restore"; parameters["snapshotToken"] = values["snapshotToken"]; }
        else if (op == "generator_quota" && values.GetValueOrDefault("action") == "set") { restore = "generator_quota"; parameters["buildingId"] = values["buildingId"]; parameters["action"] = "clear"; }
        else if (op == "port_flow_observation" && values.GetValueOrDefault("action") == "start") { restore = "port_flow_observation"; parameters["action"] = "stop"; parameters["token"] = values["token"]; }
        else if (op == "placement_observation_start") restore = "placement_observation_stop";
        else if (op is "blueprint_start_preview" or "paste_selection" or "start_blueprint_file_preview" or "start_island_blueprint_preview") restore = "stop_blueprint";
        if (restore == null) return;
        var row = new JsonObject { ["op"] = restore, ["parameters"] = JsonSerializerNode(parameters), ["caseIndex"] = caseIndex, ["released"] = false };
        if (!manifest["restorations"]!.AsArray().Any(existing => existing?["released"]?.GetValue<bool>() != true &&
            existing?["caseIndex"]?.GetValue<int>() == caseIndex && JsonNode.DeepEquals(existing?["parameters"], row["parameters"]) && existing?["op"]?.GetValue<string>() == restore))
            manifest["restorations"]!.AsArray().Add(row);
    }

    private static void ReleaseCompletedRestoration(JsonObject manifest, string op, Dictionary<string,string> fields, JsonObject response)
    {
        if (response["ok"]?.GetValue<bool>() != true) return;
        if (op == "port_flow_observation" &&
            (fields.GetValueOrDefault("action") != "stop" ||
             response["data"]?["token"]?.GetValue<string>() != fields.GetValueOrDefault("token") ||
             response["data"]?["attachedHookCount"]?.GetValue<int>() != 0)) return;
        foreach (JsonObject restoration in manifest["restorations"]!.AsArray().OfType<JsonObject>().Where(row =>
            row["released"]?.GetValue<bool>() != true && row["op"]?.GetValue<string>() == op)) {
            JsonObject parameters = restoration["parameters"]!.AsObject();
            if (!parameters.Where(pair => pair.Key != "allowWrite").All(pair =>
                pair.Value is JsonValue value && value.TryGetValue<string>(out string? expected) && fields.GetValueOrDefault(pair.Key) == expected)) continue;
            restoration["released"] = true;
            restoration["releasedBy"] = "explicit-confirmed-restoration";
            restoration["releasedByCommandId"] = response["id"]?.DeepClone();
        }
    }

    private static void ReleaseRestorations(string directory, JsonObject manifest, WorkflowTransport transport, JsonArray errors, int? caseIndex = null)
    {
        JsonObject[] pending = manifest["restorations"]!.AsArray().OfType<JsonObject>()
            .Where(row => row["released"]?.GetValue<bool>() != true && (caseIndex == null || row["caseIndex"]?.GetValue<int>() == caseIndex))
            .Reverse().ToArray();
        foreach (JsonObject restoration in pending) {
            if (HasUnresolvedCommands(manifest)) { errors.Add("unresolved command outcome prevents restoration dispatch"); break; }
            try {
                BindLive(manifest, transport);
                Dictionary<string, string> values = restoration["parameters"]!.AsObject().ToDictionary(pair => pair.Key, pair => pair.Value!.GetValue<string>());
                if (values.GetValueOrDefault("action") == "clear" && restoration["op"]?.GetValue<string>() == "generator_quota") {
                    JsonObject observed = transport.Data("generator_quota", new() { ["buildingId"] = values["buildingId"], ["action"] = "status" });
                    if (observed["armed"]?.GetValue<bool>() != true) {
                        restoration["released"] = true; restoration["releasedBy"] = "quota-already-unarmed";
                        Save(directory, manifest);
                        continue;
                    }
                    if (restoration["expectedQuota"] is not JsonNode expected || !JsonNode.DeepEquals(observed["quota"], expected))
                        throw new InvalidOperationException("generator quota no longer matches the exact value armed by this session; clear was deferred");
                    BindLive(manifest, transport);
                }
                JsonObject response = transport.Send(restoration["op"]!.GetValue<string>(), values);
                if (response["ok"]?.GetValue<bool>() != true) throw new WorkflowRejectedException(response);
                restoration["released"] = true;
            } catch (Exception error) {
                errors.Add("restoration " + restoration["op"]!.GetValue<string>() + ": " + error.Message);
                ReconcileUnknownCommands(directory, manifest, transport);
                if (HasUnresolvedCommands(manifest)) break;
            }
            Save(directory, manifest);
        }
    }
}
