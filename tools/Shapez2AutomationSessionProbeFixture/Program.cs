using System.Globalization;
using System.Text.Json.Nodes;
using Shapez2Automation;

var argsByName = new Dictionary<string, string>(StringComparer.Ordinal);
bool allowWrite = false;
for (int i = 0; i < args.Length; i++) {
    if (args[i] == "--allow-write") { allowWrite = true; continue; }
    if (args[i] is not ("--session-run-dir" or "--bridge-root" or "--game-pid" or "--artifacts-dir") || i + 1 >= args.Length)
        return 2;
    argsByName[args[i]] = args[++i];
}
if (!int.TryParse(argsByName.GetValueOrDefault("--game-pid"), NumberStyles.None, CultureInfo.InvariantCulture, out int gamePid) || gamePid <= 0)
    return 3;
var client = AutomationSessionClient.Open(argsByName["--session-run-dir"], argsByName["--bridge-root"], TimeSpan.FromSeconds(30), allowWrite);
var result = await client.SendAsync("ping", new Dictionary<string, string>(), TimeSpan.FromSeconds(10));
Console.WriteLine(result.ToJsonString());
if (allowWrite) {
    JsonObject observer = await client.SendAsync("placement_observation_start", new Dictionary<string, string>(), TimeSpan.FromSeconds(10));
    if (observer["ok"]?.GetValue<bool>() != true) return 5;
    foreach(string lease in new[]{"first-sdk-lease","second-sdk-lease"}) {
        var start=await client.SendAsync("port_flow_observation",new Dictionary<string,string>{["action"]="start",["token"]=lease,["islandIds"]="10"},TimeSpan.FromSeconds(10));
        if(start["ok"]?.GetValue<bool>()!=true)return 13;
        var wrong=await client.SendAsync("port_flow_observation",new Dictionary<string,string>{["action"]="stop",["token"]=lease+"-wrong"},TimeSpan.FromSeconds(10));
        if(wrong["ok"]?.GetValue<bool>()!=false)return 14;
        var stopped=await client.SendAsync("port_flow_observation",new Dictionary<string,string>{["action"]="stop",["token"]=lease},TimeSpan.FromSeconds(10));
        if(stopped["ok"]?.GetValue<bool>()!=true)return 15;
    }
    JsonObject creation = await client.SendAsync("create_fixture_batch", new Dictionary<string, string> { ["fixturesJson"] = "{\"fixtures\":[]}", ["confirmCreate"] = "true" }, TimeSpan.FromSeconds(10));
    if (creation["ok"]?.GetValue<bool>() != true) return 6;
    JsonObject observed = await client.ObserveOperationAsync(creation["id"]!.GetValue<string>(), TimeSpan.FromSeconds(10));
    if (observed["data"]?["state"]?.GetValue<string>() != "succeeded") return 7;
    string createdId = observed["data"]?["completionResponse"]?["data"]?["createdIslandIds"]?[0]?.ToString() ?? "";
    if (!uint.TryParse(createdId, out uint createdIslandId) || createdIslandId == 0) return 8;
    JsonObject plan = await client.SendAsync("delete_islands", new Dictionary<string, string> { ["islandIds"] = createdId, ["dryRun"] = "true" }, TimeSpan.FromSeconds(10));
    JsonObject selected = await client.SendAsync("select_islands", new Dictionary<string, string> { ["islandIds"] = createdId }, TimeSpan.FromSeconds(10));
    if (plan["ok"]?.GetValue<bool>() != true || selected["ok"]?.GetValue<bool>() != true) return 9;
    var deleteParameters = new Dictionary<string, string> { ["islandIds"] = createdId, ["planToken"] = plan["data"]!["planToken"]!.GetValue<string>(), ["expectedCount"] = "1",
        ["expectedFingerprint"] = "fixture-hash", ["confirmDelete"] = "true" };
    JsonObject deletion = await client.SendAsync("delete_islands", deleteParameters, TimeSpan.FromSeconds(10));
    JsonObject deletionResult = await client.ObserveOperationAsync(deletion["id"]!.GetValue<string>(), TimeSpan.FromSeconds(10));
    if (deletionResult["data"]?["state"]?.GetValue<string>() != "succeeded") return 10;
    JsonObject secondCreation = await client.SendAsync("create_fixture_batch", new Dictionary<string, string> { ["fixturesJson"] = "{\"fixtures\":[]}", ["confirmCreate"] = "true" }, TimeSpan.FromSeconds(10));
    JsonObject secondObserved = await client.ObserveOperationAsync(secondCreation["id"]!.GetValue<string>(), TimeSpan.FromSeconds(10));
    if (!uint.TryParse(secondObserved["data"]?["completionResponse"]?["data"]?["createdIslandIds"]?[0]?.ToString(), out uint secondIslandId) || secondIslandId != createdIslandId + 1) return 11;
    JsonObject failedPlan = await client.SendAsync("delete_islands", new Dictionary<string, string> { ["islandIds"] = "72", ["dryRun"] = "true" }, TimeSpan.FromSeconds(10));
    await client.SendAsync("select_islands", new Dictionary<string, string> { ["islandIds"] = "72" }, TimeSpan.FromSeconds(10));
    var failedDeleteParameters = new Dictionary<string, string>(deleteParameters) { ["islandIds"] = secondIslandId.ToString(CultureInfo.InvariantCulture), ["planToken"] = failedPlan["data"]!["planToken"]!.GetValue<string>() };
    JsonObject failedDelete = await client.SendAsync("delete_islands", failedDeleteParameters, TimeSpan.FromSeconds(10));
    JsonObject failedDeleteResult = await client.ObserveOperationAsync(failedDelete["id"]!.GetValue<string>(), TimeSpan.FromSeconds(10));
    if (failedDeleteResult["data"]?["state"]?.GetValue<string>() != "failed") return 12;
    var immediateCreation=await client.SendAsync("create_fixture_batch",new Dictionary<string,string>{["fixturesJson"]="{\"fixtures\":[]}",["confirmCreate"]="true"},TimeSpan.FromSeconds(10));
    var immediateObserved=await client.ObserveOperationAsync(immediateCreation["id"]!.GetValue<string>(),TimeSpan.FromSeconds(10));
    if(immediateObserved["data"]?["completionResponse"]?["data"]?["createdIslandIds"]?[0]?.ToString()!="73")return 16;
    var immediatePlan=await client.SendAsync("delete_islands",new Dictionary<string,string>{["islandIds"]="73",["dryRun"]="true"},TimeSpan.FromSeconds(10));
    await client.SendAsync("select_islands",new Dictionary<string,string>{["islandIds"]="73"},TimeSpan.FromSeconds(10));
    var immediateParameters=new Dictionary<string,string>(deleteParameters){["islandIds"]="73",["planToken"]=immediatePlan["data"]!["planToken"]!.GetValue<string>()};
    var immediate=await client.SendAsync("delete_islands",immediateParameters,TimeSpan.FromSeconds(10));
    if(immediate["data"]?["state"]?.GetValue<string>()!="succeeded")return 17;
    var placement=await client.PlaceBlueprintAsync(new BlueprintPlacementRequest(null,"fixture-blueprint",22060,22000,0),TimeSpan.FromSeconds(10));
    if(placement["ok"]?.GetValue<bool>()!=true||placement["data"]?["createdIslandIds"]?[0]?.ToString()!="91")return 18;
}
return result["ok"]?.GetValue<bool>() == true ? 0 : 4;
