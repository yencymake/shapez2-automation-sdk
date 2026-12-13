using System.Reflection;
using Newtonsoft.Json.Linq;

// SDK identity lookup domain only. Feature codecs own separate models.
internal static class NativeSdkCostEnvelope
{
    // Predeclared dimensionless allowance around training extremes; never fit holdout.
    private const double EmpiricalMargin=0.25;
    private const string DecoderScope="sdk-identity-lookup-v1";
    private static string Hash(string key)=>typeof(NativeSdkCostCalibration).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(a=>a.Key==key).Value!.ToLowerInvariant();
    private static void Require(bool condition,string error) { if(!condition) throw new InvalidOperationException(error); }
    private static void Identity(JObject sample)
    {
        Require((int?)sample["version"]==2 && (string)sample["decoderScope"]==DecoderScope,"cost-decoder-domain-unqualified");
        Require((string)sample["familySourceSha256"]==Hash("NativeSdkCostSourceSha256") &&
            (string)sample["decoderSourceSha256"]==Hash("NativeSdkIdentityDecoderSha256"),"cost-implementation-changed");
        Require((string)sample["simulationMvid"]==typeof(RotatorSimulation).Module.ModuleVersionId.ToString("D") &&
            (string)sample["laneMvid"]==typeof(DelayBeltLane).Module.ModuleVersionId.ToString("D"),"cost-sdk-changed");
        Require((string)sample["hostMachine"]==Environment.MachineName && (bool?)sample["process64Bit"]==Environment.Is64BitProcess,"cost-host-changed");
        Require((bool?)sample["optimizedBuild"]==true,"cost-build-unqualified");
        Require((string)sample["workload"]=="warm-fixed-64-decimal-slots-CrRgSbWy-rotate1-v1","cost-workload-unqualified");
    }
    internal static JObject Build(JObject dotnet,JObject mono)
    {
        Identity(dotnet);Identity(mono);
        Require(((string)dotnet["runtime"])?.StartsWith(".NET ")==true && ((string)mono["runtime"])?.StartsWith("Mono")==true,"cost-runtime-unqualified");
        Require((string)dotnet["dotnetTieredCompilation"]=="0","cost-dotnet-tiering-unqualified");
        Require(JToken.DeepEquals(dotnet["workload"],mono["workload"]) && mono["workload"]!=null,"cost-workload-mismatch");
        var families=new JArray();
        string[] names={"decimal-due-v1","decimal-progress-v1","codec-native-rotate-hit-v1"};
        Require(dotnet["families"]!.Count()==names.Length && mono["families"]!.Count()==names.Length,"cost-families-unqualified");
        foreach(string name in names) {
            var source=dotnet["families"]!.Single(r=>(string)r["family"]==name);
            var row=mono["families"]!.Single(r=>(string)r["family"]==name);
            foreach(string key in new[] {"iterations","holdoutIterations","checksum","holdoutChecksum","units"})
                Require(row[key]!=null && JToken.DeepEquals(row[key],source[key]),"cost-result-mismatch:"+key);
            Require((int)row["iterations"]! ==200000 && (int)row["holdoutIterations"]! ==100000 &&
                (string)row["units"]=="milliseconds per fixed family batch","cost-workload-range-unqualified");
            foreach(var data in new[] {source,row}) {
                var values=data["milliseconds"]!.Values<double>().ToArray();
                Require(values.Length==5 && values.All(v=>double.IsFinite(v)&&v>0) &&
                    double.IsFinite((double)data["holdoutMilliseconds"]!) && (double)data["holdoutMilliseconds"]!>0,"cost-samples-invalid");
            }
            var train=row["milliseconds"]!.Values<double>().ToArray();
            double low=train.Min()/200000*(1-EmpiricalMargin),high=train.Max()/200000*(1+EmpiricalMargin),hold=(double)row["holdoutMilliseconds"]!;
            families.Add(new JObject { ["family"]=name,["qualified"]=low*100000<=hold && hold<=high*100000,
                ["minimumIterations"]=100000,["maximumIterations"]=200000,["lowerMillisecondsPerIteration"]=low,["upperMillisecondsPerIteration"]=high,
                ["trainingMilliseconds"]=row["milliseconds"]!.DeepClone(),["holdoutMilliseconds"]=hold });
        }
        var model=(JObject)mono.DeepClone();model.Remove("families");model["modelVersion"]=2;
        model["scope"]="exact warm SDK identity lookup and fixed operation data on this host; no feature codec, cold cache, scheduler, allocation or whole-game prediction";
        model["empiricalMargin"]=EmpiricalMargin;model["families"]=families;
        return model;
    }
    internal static JObject Predict(JObject model,string family,int iterations)
    {
        Identity(model);Require((int?)model["modelVersion"]==2,"cost-model-version-unqualified");
        Require(((string)model["runtime"])?.StartsWith("Mono")==true && (double?)model["empiricalMargin"]==EmpiricalMargin,"cost-model-domain-unqualified");
        var row=model["families"]!.Single(r=>(string)r["family"]==family);
        Require((bool)row["qualified"]! && (int)row["minimumIterations"]! ==100000 && (int)row["maximumIterations"]! ==200000 && iterations>=100000 && iterations<=200000,"unqualified-cost-domain");
        return new JObject { ["family"]=family,["iterations"]=iterations,["decoderScope"]=DecoderScope,
            ["lowerMilliseconds"]=(double)row["lowerMillisecondsPerIteration"]!*iterations,
            ["upperMilliseconds"]=(double)row["upperMillisecondsPerIteration"]!*iterations,["scope"]=model["scope"]!.DeepClone() };
    }
    internal static void Verify(JObject dotnet)
    {
        // Synthetic timing/runtime labels test rejection gates only, never Mono evidence.
        dotnet=(JObject)dotnet.DeepClone();dotnet["dotnetTieredCompilation"]="0";
        var mono=(JObject)dotnet.DeepClone();mono["runtime"]="Mono synthetic gate fixture";
        foreach(var row in mono["families"]!) {
            row["milliseconds"]=new JArray(10d,10d,10d,10d,10d);row["holdoutMilliseconds"]=5d;
        }
        var model=Build(dotnet,mono);Predict(model,"decimal-due-v1",100000);
        void Reject(Action action) {
            bool rejected=false;try {action();} catch(InvalidOperationException) {rejected=true;}
            Require(rejected,"cost-negative-fixture-accepted");
        }
        foreach(string key in new[] {"decoderScope","familySourceSha256","decoderSourceSha256","workload","simulationMvid","hostMachine","runtime"}) {
            var invalid=(JObject)mono.DeepClone();invalid[key]="unqualified";
            Reject(()=>Build(dotnet,invalid));
        }
        var old=(JObject)mono.DeepClone();old["version"]=1;Reject(()=>Build(dotnet,old));
        var units=(JObject)mono.DeepClone();units["families"]![0]!["units"]="ticks";Reject(()=>Build(dotnet,units));
        var invalidTime=(JObject)mono.DeepClone();invalidTime["families"]![0]!["holdoutMilliseconds"]=double.NaN;Reject(()=>Build(dotnet,invalidTime));
        var outside=(JObject)mono.DeepClone();outside["families"]![0]!["holdoutMilliseconds"]=100d;
        var unqualified=Build(dotnet,outside);Require(!(bool)unqualified["families"]![0]!["qualified"]!,"holdout fitted or ignored");
        Reject(()=>Predict(unqualified,"decimal-due-v1",100000));
        Reject(()=>Predict(model,"decimal-due-v1",99999));Reject(()=>Predict(model,"decimal-due-v1",200001));
        Console.WriteLine("PASS SDK cost provenance/domain/holdout rejection gates (synthetic; no Mono qualification)");
    }
}
