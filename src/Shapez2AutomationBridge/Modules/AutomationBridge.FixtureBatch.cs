using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Game.Core.Coordinates;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    // Provisional in-frame setup bound (fixtures/request); revise only with measured live frame/memory acceptance.
    private const int MaximumFixtureBatchCount = 1000;
    private FixtureBatchPlan fixtureBatchPlan;
    private sealed class FixtureBatchPlan
    {
        internal GameSessionOrchestrator Session;
        internal string Token = Guid.NewGuid().ToString("N"), State = "pending", Error;
        internal long DeadlineUnixMs;
        internal long PreparedUnixMs, InputStartedUnixMs, NativeResultObservedUnixMs, PreviewReleasedUnixMs, LayoutObservedUnixMs;
        internal bool? NativeResultOk;
        internal string NativeResultReason;
        internal JArray Verification = new JArray();
        internal readonly List<Tuple<uint, Dictionary<string, string>>> Created = new List<Tuple<uint, Dictionary<string, string>>>();
        internal int Requested;
        internal List<Dictionary<string, string>> Fixtures;
        internal HashSet<uint> Before;
        internal string Id, Op;
        internal bool Single, NativeStarted, NativeFinished, DeadlineExceeded;
        internal readonly Dictionary<Dictionary<string, string>, JArray> ExpectedLayouts = new Dictionary<Dictionary<string, string>, JArray>();
        internal readonly Dictionary<Dictionary<string, string>, byte[]> ExpectedIslandConfigurations = new Dictionary<Dictionary<string, string>, byte[]>();
    }

    private static List<Dictionary<string, string>> ParseFixtureBatch(string json)
    {
        var root = JObject.Parse(json);
        if (root.Properties().Any(property => property.Name != "fixtures") || !(root["fixtures"] is JArray fixtures) || fixtures.Count == 0 || fixtures.Count > MaximumFixtureBatchCount)
            throw new ArgumentException("fixture batch requires 1..1000 fixtures");
        var result = new List<Dictionary<string, string>>();
        foreach (JObject fixture in fixtures) {
            if (fixture["label"] != null && fixture["label"].Type != JTokenType.String) throw new ArgumentException("fixture label must be a string");
            if (fixture.Properties().Any(property => !new[] { "label", "platformDefinition", "x", "y", "z", "rotation", "buildings" }.Contains(property.Name)))
                throw new ArgumentException("unknown fixture field");
            var fields = new Dictionary<string, string>();
            foreach (string key in new[] { "platformDefinition", "x", "y", "z", "rotation" })
                fields[key] = RequiredFixtureScalar(fixture, key);
            ValidateFixtureTransform(fields, "");
            if (!(fixture["buildings"] is JArray buildings)) throw new ArgumentException("buildings array required");
            fields["buildingCount"] = buildings.Count.ToString(CultureInfo.InvariantCulture);
            int index = 0;
            foreach (JObject building in buildings) {
                if (building.Properties().Any(property => !new[] { "definition", "x", "y", "z", "rotation", "resourceItemCode" }.Contains(property.Name)))
                    throw new ArgumentException("unknown fixture building field");
                string prefix = "building" + (++index).ToString(CultureInfo.InvariantCulture);
                var transform = new Dictionary<string, string>();
                foreach (string key in new[] { "definition", "x", "y", "z", "rotation" }) {
                    string value = RequiredFixtureScalar(building, key);
                    fields[prefix + char.ToUpperInvariant(key[0]) + key.Substring(1)] = value;
                    transform[key] = value;
                }
                ValidateFixtureTransform(transform, "building");
                if (building["resourceItemCode"] != null) fields[prefix + "ResourceItemCode"] = RequiredFixtureScalar(building, "resourceItemCode");
            }
            result.Add(fields);
        }
        return result;
    }

    private static string RequiredFixtureScalar(JObject row, string name)
    {
        JToken value = row[name];
        bool text = name == "definition" || name == "platformDefinition" || name == "resourceItemCode";
        if (value == null || value.Type != (text ? JTokenType.String : JTokenType.Integer) || string.IsNullOrWhiteSpace(value.ToString()))
            throw new ArgumentException("fixture field has invalid type or is missing: " + name);
        return value.ToString();
    }

    private static void ValidateFixtureTransform(Dictionary<string, string> fields, string scope)
    {
        foreach (string axis in new[] { "x", "y", "z" }) {
            if (!int.TryParse(fields[axis], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ||
                ((scope == "building" || axis == "z") && (value < short.MinValue || value > short.MaxValue)))
                throw new ArgumentException("fixture coordinate out of range:" + axis);
        }
        if (!int.TryParse(fields["rotation"], out int rotation) || rotation < 0 || rotation > 3) throw new ArgumentException("rotation must be 0..3");
    }

    private string CreateFixtureBatch(GameSessionOrchestrator session, string id, string op, IReadOnlyDictionary<string, string> command)
    {
        RequireSession(session);
        var fixtures = ParseFixtureBatch(GetString(command, "fixturesJson", ""));
        bool dryRun = GetBool(command, "dryRun", false);
        if (!dryRun) {
            RequireWriteAllowed(session, command);
            if (!GetBool(command, "confirmCreate", false)) throw new InvalidOperationException("fixture-batch/confirm-create-required");
        }
        if (fixtureBatchPlan?.State == "pending" && ReferenceEquals(fixtureBatchPlan.Session, session)) throw new InvalidOperationException("fixture-batch/operation-pending");
        if (!dryRun && fixtureBatchPlan?.State == "failed" && ReferenceEquals(fixtureBatchPlan.Session, session) &&
            fixtureBatchPlan.Created.Any(item => session.MapModel.TryGetIsland(new IslandId(item.Item1), out _)))
            throw new InvalidOperationException("fixture-batch/cleanup-required-before-next-batch");
        int timeout = GetInt(command, "completionTimeoutMs", IslandBatchContract.DefaultCompletionTimeoutMs);
        if (timeout <= 0 || timeout > IslandBatchContract.MaximumCompletionTimeoutMs) throw new ArgumentException("completionTimeoutMs must be 1..300000");
        // Preflight every definition/configuration before any map mutation. Native placement may still reject at execution time.
        foreach (var fixture in fixtures) {
            fixture["dryRun"] = "true";
            var checkedResponse = JObject.Parse(PlaceFixtureIsland(session, id, op, fixture));
            if (!(bool)checkedResponse["ok"]) return checkedResponse.ToString(Formatting.None);
        }
        if (dryRun) return BuildResponseJson(id, op, true, "fixture batch preflight", new JObject {
            ["state"] = "ready", ["accepted"] = false, ["requestedCount"] = fixtures.Count, ["atomic"] = false,
            ["preflightScope"] = "definitions, explicit transforms and supported configurations; not collision or connection acceptance"
        }.ToString(Formatting.None));
        StartNativeFixtures(session, fixtures, id, op, false, timeout);
        var plan = fixtureBatchPlan;
        return FixtureBatchResponse(id, op, plan);
    }

    private string FixtureBatchStatus(GameSessionOrchestrator session, string id, string op, IReadOnlyDictionary<string, string> command)
    {
        var plan = fixtureBatchPlan;
        if (plan == null || plan.Token != GetString(command, "operationId", "")) throw new ArgumentException("fixture-batch/unknown-operation");
        if (!ReferenceEquals(plan.Session, session)) { plan.State = "failed"; plan.Error = "fixture-batch/session-changed"; }
        if (ReferenceEquals(plan.Session, session)) CollectNativeFixtureResources(plan);
        if (plan.State == "pending" && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= plan.DeadlineUnixMs) {
            plan.DeadlineExceeded = true;
        }
        if (plan.State == "pending" && plan.NativeFinished) {
            try {
                if (InspectNativeFixtureLayout(session, plan, out string error)) plan.State = "succeeded";
                else { plan.State = "failed"; plan.Error = error; }
            }
            catch (Exception error) { plan.State = "failed"; plan.Error = "fixture-batch/postcondition-inspection-failed:" + error; }
        }
        return FixtureBatchResponse(id, op, plan);
    }

    private string FixtureBatchResponse(string id, string op, FixtureBatchPlan plan) => BuildResponseJson(id, op, plan.State != "failed", "fixture batch " + plan.State,
        new JObject { ["operationId"] = plan.Token, ["state"] = plan.State, ["accepted"] = plan.NativeStarted,
            ["completed"] = plan.State == "succeeded", ["requestedCount"] = plan.Requested, ["createdIslandIds"] = new JArray(plan.Created.Select(item => item.Item1)),
            ["completionDeadlineExceeded"] = plan.DeadlineExceeded, ["nativePlacementFinished"] = plan.NativeFinished,
            ["nativeResultOk"] = plan.NativeResultOk, ["nativeResultReason"] = plan.NativeResultReason,
            ["timing"] = new JObject { ["preparedUnixMs"] = plan.PreparedUnixMs, ["inputStartedUnixMs"] = plan.InputStartedUnixMs,
                ["nativeResultObservedUnixMs"] = plan.NativeResultObservedUnixMs, ["previewReleasedUnixMs"] = plan.PreviewReleasedUnixMs,
                ["layoutObservedUnixMs"] = plan.LayoutObservedUnixMs, ["observationDeadlineUnixMs"] = plan.DeadlineUnixMs },
            ["verification"] = plan.Verification.DeepClone(),
            ["error"] = plan.Error, ["atomic"] = false, ["configurationsVerified"] = plan.State == "succeeded", ["connectionsVerified"] = false, ["saveInvoked"] = false,
            ["controlPath"] = op == "fixture_batch_status" ? "read-only" : "game-controller", ["operationControlPath"] = "game-controller"
        }.ToString(Formatting.None));
}
