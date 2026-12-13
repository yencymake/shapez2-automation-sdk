using System.Reflection;
using Newtonsoft.Json.Linq;

internal static class BatchInputScenario
{
    internal static void VerifyProjection(NativeBridgeHost bridge, OfflineBuildingWorld world, string output)
    {
        MethodInfo projection = bridge.Assembly.GetType("Shapez2AutomationBridge.AutomationBridge", true).GetMethod("IslandLocalLayout", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new MissingMethodException("actual native layout projection");
        uint Add(uint island) {
            var result = bridge.Send("edit_building", new() { ["action"] = "add", ["islandId"] = island.ToString(),
                ["definition"] = world.SourceDefinition.Id.ToString(), ["x"] = AcceptanceFixtureGeometry.FirstSourceX.ToString(), ["y"] = AcceptanceFixtureGeometry.FirstSourceY.ToString(),
                ["z"] = "0", ["allowWrite"] = "true", ["confirmEdit"] = "true" });
            return (uint)result["data"]["after"]["buildingId"];
        }
        void Configure(uint id, string before, string after) => bridge.Send("set_building_configuration", new() {
            ["buildingId"] = id.ToString(), ["property"] = "shapeCode", ["expectedValueJson"] = Newtonsoft.Json.JsonConvert.SerializeObject(before),
            ["valueJson"] = Newtonsoft.Json.JsonConvert.SerializeObject(after), ["allowWrite"] = "true"
        });
        void Delete(uint id) {
            string token = (string)bridge.Send("building_configuration", new() { ["buildingId"] = id.ToString() })["data"]["building"]["editToken"];
            bridge.Send("edit_building", new() { ["action"] = "delete", ["buildingId"] = id.ToString(), ["expectedEditToken"] = token, ["allowWrite"] = "true", ["confirmEdit"] = "true" });
        }
        uint first = Add((uint)OfflineBuildingWorld.Number(world.FirstIsland.Id)), second = Add((uint)OfflineBuildingWorld.Number(world.SecondIsland.Id));
        try {
            Configure(first, "", "CrRgSbWy"); Configure(second, "", "CrRgSbWy");
            JArray Project(IslandModel island) => (JArray)NativeBridgeHost.Invoke(projection, null, world.Session, island);
            JArray left = Project(world.FirstIsland), right = Project(world.SecondIsland);
            string ids = OfflineBuildingWorld.Number(world.FirstIsland.Id) + "," + OfflineBuildingWorld.Number(world.SecondIsland.Id);
            JObject batchBefore = bridge.ReadIslandBatch(ids), batchRepeated = bridge.ReadIslandBatch(ids);
            if ((string)batchBefore["layoutSha256"] != (string)batchRepeated["layoutSha256"])
                throw new InvalidOperationException("unchanged native layout has a non-deterministic batch hash");
            if (left.Count != 1 || !JToken.DeepEquals(left, right) || left[0]["configurationBase64"]?.Type != JTokenType.String ||
                left[0]["buildingId"] != null || left[0]["islandId"] != null)
                throw new InvalidOperationException("native configuration projection must compare across island locations without ID stripping");
            Configure(second, "CrRgSbWy", "CrCrCrCr");
            if ((string)bridge.ReadIslandBatch(ids)["layoutSha256"] == (string)batchBefore["layoutSha256"])
                throw new InvalidOperationException("batch layout hash hid a native configuration change");
            if (JToken.DeepEquals(left, Project(world.SecondIsland))) throw new InvalidOperationException("normalized layout hid configuration differences");
            File.WriteAllText(Path.Combine(output, "batch-projection-proof.json"), new JObject { ["passed"] = true, ["sameLocalLayoutAtDifferentGlobalPositions"] = true,
                ["configurationDifferenceObserved"] = true, ["left"] = left, ["rightBeforeChange"] = right, ["scope"] = "real bridge helper and native serializers; offline host" }.ToString());
            Console.WriteLine("PASS native batch layout projection: global position/ID independence and configuration distinction");
        }
        finally { Delete(first); Delete(second); }
    }

    internal static void Verify(Assembly assembly, string output)
    {
        var parser = assembly.GetType("Shapez2AutomationBridge.AutomationBridge", true).GetMethod("ParseFixtureBatch", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new MissingMethodException("real bridge fixture batch parser");
        int checks = 0;
        object Parse(JObject value) => NativeBridgeHost.Invoke(parser, null, value.ToString());
        var fixture = new JObject { ["platformDefinition"] = "Foundation_1x1", ["x"] = 1, ["y"] = 2, ["z"] = 0, ["rotation"] = 0,
            ["buildings"] = new JArray(new JObject { ["definition"] = "source", ["x"] = 0, ["y"] = 1, ["z"] = 0, ["rotation"] = 1, ["resourceItemCode"] = "CrRgSbWy" }) };
        JObject Batch(JObject row) => new JObject { ["fixtures"] = new JArray(row) };
        var parsed = (List<Dictionary<string, string>>)Parse(Batch(fixture));
        if (parsed.Count != 1 || parsed[0]["building1ResourceItemCode"] != "CrRgSbWy" || parsed[0]["building1Rotation"] != "1")
            throw new InvalidOperationException("fixture parser lost explicit configuration or transform");
        checks++;
        void Reject(JObject row, string reason) {
            try { Parse(Batch(row)); }
            catch (ArgumentException) { checks++; return; }
            throw new InvalidOperationException(reason);
        }
        var missing = (JObject)fixture.DeepClone(); missing.Remove("x"); Reject(missing, "missing coordinate defaulted");
        var fraction = (JObject)fixture.DeepClone(); fraction["x"] = 0.5; Reject(fraction, "fractional coordinate accepted");
        var wrongType = (JObject)fixture.DeepClone(); wrongType["rotation"] = "1"; Reject(wrongType, "string rotation accepted");
        var rotation = (JObject)fixture.DeepClone(); rotation["rotation"] = 4; Reject(rotation, "invalid rotation normalized");
        var layer = (JObject)fixture.DeepClone(); layer["z"] = 65536; Reject(layer, "layer silently truncated");
        var unknown = (JObject)fixture.DeepClone(); unknown["allowWrite"] = true; Reject(unknown, "embedded authority accepted");
        var unsupported = (JObject)fixture.DeepClone(); unsupported["buildings"][0]["configuration"] = new JObject(); Reject(unsupported, "unsupported configuration defaulted");
        var wide = (JObject)fixture.DeepClone(); wide["buildings"][0]["x"] = 32768; Reject(wide, "building coordinate silently truncated");
        try { Parse(new JObject { ["fixtures"] = new JArray() }); throw new InvalidOperationException("empty batch accepted"); }
        catch (ArgumentException) { checks++; }
        File.WriteAllText(Path.Combine(output, "batch-input-proof.json"), new JObject { ["checks"] = checks, ["scope"] = "actual bridge parser; no game or map mutation" }.ToString());
        Console.WriteLine("PASS actual bridge fixture batch parser: " + checks + " assertions");
    }
}
