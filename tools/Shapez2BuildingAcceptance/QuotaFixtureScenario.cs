using System.Diagnostics;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class QuotaFixtureScenario
{
    internal static JObject Run(Func<string, Dictionary<string, string>, bool, JObject> send, Action<int> settle,
        Action<int> exerciseNativeUpdate,
        uint island, string itemDefinition, string fluidDefinition)
    {
        JObject Data(string op, Dictionary<string, string> fields) => (JObject)send(op, fields, true)["data"];
        int Add(string definition, int x) {
            var added = Data("edit_building", new() { ["action"] = "add", ["islandId"] = island.ToString(), ["definition"] = definition,
                ["x"] = x.ToString(), ["y"] = AcceptanceFixtureGeometry.QuotaRowY.ToString(), ["z"] = "0", ["allowWrite"] = "true", ["confirmEdit"] = "true" });
            return (int)added["after"]["buildingId"];
        }
        void Configure(int id, string property, string value) {
            var before = Data("building_configuration", new() { ["buildingId"] = id.ToString() });
            string previous = (string)before["before"]["properties"][0]["value"];
            Data("set_building_configuration", new() { ["buildingId"] = id.ToString(), ["property"] = property,
                ["valueJson"] = JsonConvert.SerializeObject(value), ["expectedValueJson"] = JsonConvert.SerializeObject(previous), ["allowWrite"] = "true" });
        }
        int a = Add(itemDefinition, AcceptanceFixtureGeometry.FirstSourceX), b = Add(itemDefinition, AcceptanceFixtureGeometry.SecondSourceX), f = Add(fluidDefinition, AcceptanceFixtureGeometry.FluidSourceX);
        var naturalChecks = new JArray(); var naturalDispatch = new JObject(); var cleanupFailures = new List<string>();
        JObject result = null; Exception primaryFailure = null; bool naturalQuotaArmed = false;
        void Cleanup(string step, Action action) { try { action(); } catch (Exception ex) { cleanupFailures.Add(step + ":" + ex.GetType().Name + ":" + ex.Message); } }
        JObject QuotaStatus(int id) => Data("generator_quota", new() { ["action"] = "status", ["buildingId"] = id.ToString() });
        try {
            Configure(a, "shapeCode", "CrRgSbWy"); Configure(b, "shapeCode", "CrRgSbWy"); Configure(f, "fluidColor", "r");
            settle(a); settle(b);
            // Compile and run the full quota scenario before this external arm can
            // cause MonoMod to set persistent no-inline flags on hooked targets.
            result = Data("generator_quota_probe", new() { ["itemBuildingId"] = a.ToString(), ["secondItemBuildingId"] = b.ToString(),
                ["fluidBuildingId"] = f.ToString(), ["allowWrite"] = "true", ["confirmProbe"] = "true" });
            if (!(bool)result["allHooksReleased"]) throw new InvalidOperationException("actual generator hooks not released");
            try {
                JObject armed = Data("generator_quota", new() { ["action"] = "set", ["buildingId"] = a.ToString(), ["quantity"] = "0", ["unit"] = "items", ["allowWrite"] = "true" });
                naturalQuotaArmed = (bool)armed["armed"];
                if (!naturalQuotaArmed) throw new InvalidOperationException("natural item quota failed to arm");
                // Offline hosts advance the native update explicitly; live hosts leave it to game frames.
                exerciseNativeUpdate(a);
                var elapsed = Stopwatch.StartNew();
                JObject status = QuotaStatus(a);
                while ((long?)status["hookCalls"]?["itemUpdate"] == 0 && elapsed.Elapsed < TimeSpan.FromSeconds(5)) {
                    status = QuotaStatus(a);
                }
                long itemUpdateCalls = (long?)status["hookCalls"]?["itemUpdate"] ?? 0;
                if (itemUpdateCalls <= 0) throw new TimeoutException("natural native item Update hook was not observed within five seconds");
                if (!(bool)status["armed"] || !(bool)status["bindingValid"]) throw new InvalidOperationException("natural item quota lost its same-session native binding");
                long produced = (long)status["quota"]["produced"], remaining = (long)status["quota"]["remaining"];
                if (produced != 0 || remaining != 0) throw new InvalidOperationException("zero natural quota changed production accounting");
                naturalDispatch["quotaStatusAfterNativeDispatch"] = status;
                naturalDispatch["itemUpdateCallsObserved"] = itemUpdateCalls;
                naturalChecks.Add("native item Update hook observed after external zero-quota arm");
                naturalChecks.Add("natural dispatch retained armed quota and valid same-session binding");
                naturalChecks.Add("natural zero-quota update produced no items");
            }
            catch (Exception ex) { primaryFailure = ex; }
            finally {
                if (naturalQuotaArmed) {
                    Cleanup("clear-natural-zero-quota", () => Data("generator_quota", new() { ["action"] = "clear", ["buildingId"] = a.ToString(), ["allowWrite"] = "true" }));
                    Cleanup("verify-natural-quota-unarmed", () => {
                        JObject cleared = QuotaStatus(a);
                        if ((bool)cleared["armed"]) throw new InvalidOperationException("natural quota remains armed after clear");
                        naturalDispatch["quotaStatusAfterClear"] = cleared;
                        naturalChecks.Add("natural zero-quota clear left source unarmed");
                    });
                    naturalQuotaArmed = false;
                }
            }
            if (primaryFailure != null) throw primaryFailure;
            if (cleanupFailures.Count > 0) throw new InvalidOperationException("natural quota cleanup failed: " + string.Join(";", cleanupFailures));
            foreach (JToken check in naturalChecks) ((JArray)result["checks"]).Add(check);
            result["naturalDispatch"] = naturalDispatch;
        }
        catch (Exception ex) { primaryFailure ??= ex; }
        finally {
            foreach (int id in new[] { f, b, a }) {
                Cleanup("delete-source-" + id, () => {
                    var before = Data("building_configuration", new() { ["buildingId"] = id.ToString() });
                    Data("edit_building", new() { ["action"] = "delete", ["buildingId"] = id.ToString(), ["expectedEditToken"] = (string)before["building"]["editToken"],
                        ["allowWrite"] = "true", ["confirmEdit"] = "true" });
                });
            }
        }
        if (primaryFailure != null) {
            if (cleanupFailures.Count > 0) primaryFailure.Data["quotaFixtureCleanupFailures"] = string.Join(";", cleanupFailures);
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(primaryFailure).Throw();
        }
        if (cleanupFailures.Count > 0) throw new InvalidOperationException("quota fixture cleanup failed: " + string.Join(";", cleanupFailures));
        return result;
    }
}
