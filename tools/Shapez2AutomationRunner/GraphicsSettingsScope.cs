using System.Text.Json;
using System.Text.Json.Nodes;

namespace Shapez2AutomationRunner;

// Transport-independent restoration protocol, shared by live Runner and offline
// failure tests. Preserve the original exception; restoration has its own result.
internal sealed class GraphicsSettingsScope
{
    private readonly Func<string, Dictionary<string,string>, JsonObject> send;
    private readonly string artifacts;
    private string? token;
    private JsonObject? baseline;
    private int sequence;
    internal bool Pending => token != null;
    internal GraphicsSettingsScope(Func<string, Dictionary<string,string>, JsonObject> send, string artifacts)
    {
        this.send=send; this.artifacts=artifacts; Directory.CreateDirectory(artifacts);
        File.WriteAllText(Path.Combine(artifacts,"graphics-scope-manifest.json"),JsonSerializer.Serialize(new
        { artifactsDirectory=Path.GetFullPath(artifacts),owner_pid=Environment.ProcessId,scope="graphics-quality",restoreBeforeGameClose=true }));
    }
    private JsonObject Call(string op, Dictionary<string,string>? values=null)
    {
        var response=send(op,values??new());
        File.WriteAllText(Path.Combine(artifacts,$"graphics-{++sequence:D2}-{op}.json"),response.ToJsonString(new JsonSerializerOptions{WriteIndented=true}));
        if(response["ok"]?.GetValue<bool>()!=true) throw new InvalidOperationException(response["message"]?.GetValue<string>()??"Graphics command rejected");
        return response["data"]!.AsObject();
    }
    internal void Begin()
    {
        baseline=Call("graphics_settings_snapshot");
        token=baseline["snapshotToken"]!.GetValue<string>();
        if(baseline["options"]!.AsArray().Any(o=>o!["effective"]?.GetValue<bool>()!=true))
            throw new InvalidOperationException("Original graphics state has unverified consumers.");
        var applied=Call("graphics_settings_minimal",Write());
        JsonObject current=Call("graphics_settings_snapshot", new(){["capture"]="false"});
        if(applied["verified"]?.GetValue<bool>()!=true || !JsonNode.DeepEquals(applied["values"],SnapshotValues(current)) || current["options"]!.AsArray().Any(o=>o!["effective"]?.GetValue<bool>()!=true) || !JsonNode.DeepEquals(baseline["preserved"],current["preserved"]) || !JsonNode.DeepEquals(baseline["consumerTopology"],current["consumerTopology"]))
            throw new InvalidOperationException("Minimal state or preserved items failed independent snapshot check.");
    }
    private Dictionary<string,string> Write() => new(){["allowWrite"]="true",["snapshotToken"]=token!};
    private static JsonObject SnapshotValues(JsonObject snapshot) => new(snapshot["options"]!.AsArray().Select(o=>new KeyValuePair<string,JsonNode?>(o!["id"]!.GetValue<string>(),o["currentValue"]!.DeepClone())));
    internal void CheckRejections()
    {
        // Exercise a real enum write, then return to native minimal before the
        // performance workload or injected exception.
        var valid=Write(); valid["optionId"]="antialiasing"; valid["value"]="Smaa";
        if(Call("graphics_settings_set",valid)["verified"]?.GetValue<bool>()!=true)
            throw new InvalidOperationException("Whitelisted single-setting write was not verified.");
        Call("graphics_settings_minimal",Write());
        foreach(var pair in new[]{("resolution","1920x1080"),("shadow-quality","999")})
        {
            var values=Write(); values["optionId"]=pair.Item1; values["value"]=pair.Item2;
            var rejected=send("graphics_settings_set",values);
            File.WriteAllText(Path.Combine(artifacts,$"graphics-rejected-{pair.Item1}.json"),rejected.ToJsonString());
            if(rejected["ok"]?.GetValue<bool>()!=false || !(rejected["message"]?.GetValue<string>()??"").Contains("graphics/"))
                throw new InvalidOperationException("Expected graphics validation rejection was not observed.");
        }
        var noAuthority=Write(); noAuthority.Remove("allowWrite");
        var denied=send("graphics_settings_minimal",noAuthority);
        File.WriteAllText(Path.Combine(artifacts,"graphics-rejected-write-gate.json"),denied.ToJsonString());
        if(denied["ok"]?.GetValue<bool>()!=false || !(denied["message"]?.GetValue<string>()??"").Contains("allowWrite"))
            throw new InvalidOperationException("Expected explicit write gate rejection was not observed.");
    }
    internal void Restore()
    {
        if(token==null)
        {
            string result=Path.Combine(artifacts,"graphics-restore-result.json");
            if(!File.Exists(result)) File.WriteAllText(result,JsonSerializer.Serialize(new{ok=true,attempted=false,reason="no snapshot token; no quality mutation issued"}));
            return;
        }
        Exception? failure=null;
        try
        {
            Call("graphics_settings_restore",Write());
            var restored=Call("graphics_settings_snapshot", new(){["capture"]="false"});
            if(!JsonNode.DeepEquals(SnapshotValues(baseline!),SnapshotValues(restored)) || !JsonNode.DeepEquals(baseline!["preserved"],restored["preserved"]) || !JsonNode.DeepEquals(baseline["consumerTopology"],restored["consumerTopology"]) || restored["options"]!.AsArray().Any(o=>o!["effective"]?.GetValue<bool>()!=true))
                throw new InvalidOperationException("Exact restoration snapshot check failed.");
            token=null;
        }
        catch(Exception ex) { failure=ex; throw; }
        finally
        {
            File.WriteAllText(Path.Combine(artifacts,"graphics-restore-result.json"),JsonSerializer.Serialize(new {ok=failure==null,attempted=true,error=failure?.Message}));
        }
    }
    internal static void RunRegression()
    {
        // A setter can mutate then throw: token must already be owned. Also test
        // original-error preservation when restoration itself fails.
        foreach(bool failRestore in new[]{false,true})
        {
            string temp=Path.Combine(Path.GetTempPath(),"shapez-graphics-"+Guid.NewGuid().ToString("N"));
            bool restoreAttempted=false; string state="High";
            JsonObject Snapshot() => new(){["snapshotToken"]="token",["preserved"]=new JsonObject{["speed"]="1"},["options"]=new JsonArray(new JsonObject{["id"]="quality",["currentValue"]=state,["effective"]=true})};
            var scope=new GraphicsSettingsScope((op,values)=> {
                if(op=="graphics_settings_snapshot") return new(){["ok"]=true,["data"]=Snapshot()};
                if(op=="graphics_settings_minimal") {state="Minimum"; throw new InvalidOperationException("original-error");}
                restoreAttempted=true;
                if(failRestore) throw new InvalidOperationException("restore-error");
                state="High"; return new(){["ok"]=true,["data"]=new JsonObject()};
            },temp);
            Exception? original=null,cleanup=null;
            try { scope.Begin(); } catch(Exception ex){original=ex;}
            finally {try{scope.Restore();}catch(Exception ex){cleanup=ex;}}
            if(!restoreAttempted || original?.Message!="original-error" || (failRestore ? cleanup?.Message!="restore-error" : cleanup!=null||state!="High"))
                throw new InvalidOperationException("Graphics restoration regression failed.");
            Directory.Delete(temp,true);
        }
        // A transport/native method reporting success is insufficient. Catch a
        // no-op application and a no-op restoration through fresh snapshots.
        foreach(bool noOpRestore in new[]{false,true})
        {
            string temp=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"shapez-graphics-"+Guid.NewGuid().ToString("N")));
            string state="High"; bool attempted=false;
            JsonObject Snapshot()=>new(){["snapshotToken"]="token",["preserved"]=new JsonObject(),["options"]=new JsonArray(new JsonObject{["id"]="quality",["currentValue"]=state,["effective"]=true})};
            var scope=new GraphicsSettingsScope((op,values)=> {
                if(op=="graphics_settings_snapshot") return new(){["ok"]=true,["data"]=Snapshot()};
                if(op=="graphics_settings_minimal")
                {
                    if(noOpRestore) state="Minimum";
                    return new(){["ok"]=true,["data"]=new JsonObject{["verified"]=true,["values"]=new JsonObject{["quality"]="Minimum"}}};
                }
                attempted=true;
                if(!noOpRestore) state="High";
                return new(){["ok"]=true,["data"]=new JsonObject()};
            },temp);
            Exception? primary=null,restoration=null;
            try
            {
                try {scope.Begin(); throw new InvalidOperationException("workload-error");}
                catch(Exception ex){primary=ex;}
                finally{try{scope.Restore();}catch(Exception ex){restoration=ex;}}
                if(!attempted || (noOpRestore ? primary?.Message!="workload-error" || restoration?.Message!="Exact restoration snapshot check failed." : primary?.Message!="Minimal state or preserved items failed independent snapshot check." || restoration!=null))
                    throw new InvalidOperationException("Graphics actual-state regression failed.");
            }
            finally
            {
                if(Path.GetDirectoryName(temp)!=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar))
                    throw new InvalidOperationException("Graphics regression staging escaped temp root.");
                Directory.Delete(temp,true);
            }
        }
    }
}
