using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace Shapez2Automation.NativeSdk;

internal static class NativeSdkCostCalibration
{
    // Representative operation families, not interchangeable implementation
    // timings. Predictions must identify family and matching workload range.
    private const int Iterations=200000, Samples=5;
    internal static JObject Measure(IShapeRegistry registry,IShapeIdManager ids,Func<string,ShapeItem> decode,string decoderScope,string decoderSourceSha256=null)
    {
        if(string.IsNullOrWhiteSpace(decoderScope)) throw new ArgumentException("cost-decoder-scope-required");
        string SourceHash(string key) {
            var value=typeof(NativeSdkCostCalibration).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .SingleOrDefault(a=>a.Key==key)?.Value;
            if(value==null || value.Length!=64) throw new InvalidOperationException("cost-build-identity-missing:"+key);
            return value.ToLowerInvariant();
        }
        string familyHash=SourceHash("NativeSdkCostSourceSha256");
        string decoderHash=decoderSourceSha256;
        if(decoderHash==null) {
            if(decoderScope!="sdk-identity-lookup-v1") throw new ArgumentException("cost-feature-decoder-identity-required");
            decoderHash=SourceHash("NativeSdkIdentityDecoderSha256");
        }
        if(decoderHash.Length!=64 || decoderHash.Any(c=>!Uri.IsHexDigit(c))) throw new ArgumentException("cost-decoder-identity-invalid");
        decoderHash=decoderHash.ToLowerInvariant();
        string optimization=typeof(NativeSdkCostCalibration).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a=>a.Key=="NativeSdkCostOptimize").Value;
        var work=Enumerable.Range(0,64).Select(i=>i%4==0?0m:i%4==1?1m:1152597600000m+i).ToArray();
        var rates=Enumerable.Range(0,64).Select(i=>i%4==1?1m/3201660000m:360m).ToArray();
        var operation=new ShapeOperationRotate(1,registry,ids);
        decode("CrRgSbWy");
        decimal Due(int count) { decimal sum=0;for(int i=0;i<count;i++) sum+=Math.Min(decimal.Ceiling(work[i&63]/rates[i&63]),80714100m);return sum; }
        decimal Progress(int count) { decimal sum=0;var values=(decimal[])work.Clone();for(int i=0;i<count;i++) {
            int slot=i&63;values[slot]=Math.Max(0,values[slot]-rates[slot]*80714100m);sum+=values[slot];if(values[slot]==0) values[slot]=work[slot];
        } return sum; }
        decimal Codec(int count) { decimal sum=0;for(int i=0;i<count;i++) {
            var item=decode("CrRgSbWy");sum+=registry.GetItem(operation.Execute(item.Definition)).Definition.Hash.Length;
        } return sum; }
        var rows=new JArray();
        foreach(var family in new[] { (Name:"decimal-due-v1",Run:(Func<int,decimal>)Due),
            (Name:"decimal-progress-v1",Run:(Func<int,decimal>)Progress),(Name:"codec-native-rotate-hit-v1",Run:(Func<int,decimal>)Codec) })
        {
            family.Run(10000);
            var samples=new double[Samples];decimal checksum=0;
            for(int i=0;i<Samples;i++) { long start=Stopwatch.GetTimestamp();checksum=family.Run(Iterations);samples[i]=(Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency; }
            if(samples.Any(v=>v<=0)) throw new InvalidOperationException("cost-calibration-invalid-clock");
            long holdStart=Stopwatch.GetTimestamp();decimal holdChecksum=family.Run(Iterations/2);
            double holdMilliseconds=(Stopwatch.GetTimestamp()-holdStart)*1000.0/Stopwatch.Frequency;
            rows.Add(new JObject { ["family"]=family.Name,["iterations"]=Iterations,["milliseconds"]=JArray.FromObject(samples),
                ["holdoutIterations"]=Iterations/2,["holdoutMilliseconds"]=holdMilliseconds,["holdoutChecksum"]=holdChecksum.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["checksum"]=checksum.ToString(System.Globalization.CultureInfo.InvariantCulture),["units"]="milliseconds per fixed family batch" });
        }
        return new JObject { ["version"]=2,["decoderScope"]=decoderScope,["familySourceSha256"]=familyHash,["decoderSourceSha256"]=decoderHash,
            ["hostMachine"]=Environment.MachineName,["process64Bit"]=Environment.Is64BitProcess,
            ["optimizedBuild"]=optimization=="true",
            ["dotnetTieredCompilation"]=Environment.GetEnvironmentVariable("DOTNET_TieredCompilation")??"runtime-default",
            ["workload"]="warm-fixed-64-decimal-slots-CrRgSbWy-rotate1-v1",["stopwatchFrequency"]=Stopwatch.Frequency,
            ["runtime"]=System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            ["simulationMvid"]=typeof(RotatorSimulation).Module.ModuleVersionId.ToString("D"),["laneMvid"]=typeof(DelayBeltLane).Module.ModuleVersionId.ToString("D"),
            ["scope"]="operation-family calibration; empirical envelopes, not a universal .NET-to-Mono coefficient or whole-game CPU forecast",
            ["families"]=rows };
    }
}
