using System.Reflection;
using Game.Orchestration;
using Newtonsoft.Json.Linq;

// Uses the deployed bridge assembly's actual constructor, inbox parser,
// dispatcher, write gates, response writer and processed-command lifecycle.
internal sealed class NativeBridgeHost : IDisposable
{
    private readonly OfflineBuildingWorld world;
    private readonly object bridge;
    private readonly MethodInfo pump;
    internal readonly string Root;
    internal readonly Assembly Assembly;
    internal object BridgeInstance => bridge;
    private string acceptanceToken;
    private readonly NativeCommandClient client;

    internal NativeBridgeHost(OfflineBuildingWorld world, string root, string assemblyPath, bool beginAcceptanceScope = true, bool createTestSaveProfile = true)
    {
        this.world = world; Root = Path.GetFullPath(root);
        Directory.CreateDirectory(Root);
        if (createTestSaveProfile) File.WriteAllText(Path.Combine(Root, "test-save.txt"), OfflineBuildingWorld.FixtureName);
        Assembly = Assembly.LoadFrom(Path.GetFullPath(assemblyPath));
        Type type = Assembly.GetType("Shapez2AutomationBridge.AutomationBridge", true);
        bridge = Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic, null,
            new object[] { world.Logger, Root, (Action<GameSessionOrchestrator>)world.Synchronize }, null);
        pump = type.GetMethod("ProcessPendingCommands", BindingFlags.Instance | BindingFlags.NonPublic)!;
        client = new NativeCommandClient(Root, Path.Combine(root, "command-evidence"), () => { Invoke(pump, bridge, world.Session); world.Actions.ExecuteScheduledActions(); });
        if (beginAcceptanceScope) {
            var scope = client.Send("building_acceptance_scope", new() { ["action"] = "begin", ["islandIds"] = OfflineBuildingWorld.Number(world.FirstIsland.Id) + "," + OfflineBuildingWorld.Number(world.SecondIsland.Id), ["allowWrite"] = "true", ["confirmProbe"] = "true" });
            acceptanceToken = (string)scope["data"]["token"];
        }
    }

    internal JObject Send(string operation, Dictionary<string, string> values, bool expectedSuccess = true)
    {
        var scoped = new Dictionary<string, string>(values);
        if (acceptanceToken != null && operation != "building_acceptance_scope") scoped["acceptanceToken"] = acceptanceToken;
        JObject response = client.Send(operation, scoped, expectedSuccess);
        string id = (string)response["id"];
        if (File.Exists(Path.Combine(Root, "inbox", id + ".cmd"))) throw new InvalidOperationException("processed native bridge command remains in inbox");
        return response;
    }
    internal JObject SendUnscoped(string operation, Dictionary<string, string> values, bool expectedSuccess = true)
    {
        JObject response = client.Send(operation, new Dictionary<string, string>(values), expectedSuccess);
        string id = (string)response["id"];
        if (File.Exists(Path.Combine(Root, "inbox", id + ".cmd"))) throw new InvalidOperationException("processed native bridge command remains in inbox");
        return response;
    }
    internal Game.Core.Blueprint.IslandBlueprint.Entry PrepareFixture(Dictionary<string, string> values, Game.Core.Coordinates.GlobalChunkCoordinate anchor)
        => (Game.Core.Blueprint.IslandBlueprint.Entry)Invoke(bridge.GetType().GetMethod("PrepareNativeFixture", BindingFlags.Instance | BindingFlags.NonPublic), bridge, world.Session, values, anchor);
    internal JObject ReadIslandBatch(string ids) => (JObject)client.Send("island_batch_snapshot", new() {
        ["islandIds"] = ids, ["coordinateSpace"] = "island-local"
    })["data"];
    internal void EndAcceptance() {
        string expired = acceptanceToken;
        client.Send("building_acceptance_scope", new() { ["action"] = "end", ["acceptanceToken"] = acceptanceToken, ["allowWrite"] = "true", ["confirmProbe"] = "true" });
        acceptanceToken = null;
        client.Send("player_action_history_snapshot", new() { ["acceptanceToken"] = expired }, false);
    }
    internal static object Invoke(MethodInfo method, object target, params object[] args)
    {
        try { return method.Invoke(target, args); }
        catch (TargetInvocationException error) when (error.InnerException != null) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw(); throw; }
    }
    public void Dispose() => Invoke(bridge.GetType().GetMethod("Dispose")!, bridge);
}
