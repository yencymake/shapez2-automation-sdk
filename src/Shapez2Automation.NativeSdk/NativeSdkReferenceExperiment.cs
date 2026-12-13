using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Shapez2Automation.NativeSdk;

internal static class NativeSdkReferenceExperiment
{
    // Identical executable workload under .NET and Mono. SDK is the oracle;
    // digest agreement across runtimes calibrates this domain, not candidates.
    internal static JObject Run(JObject spec,IShapeRegistry registry,IShapeIdManager ids,Func<string,ShapeItem> decode,Func<JObject> qualifyFeature=null)
    {
        if((int)spec["version"]!=1 || (string)spec["initialState"]!="empty-sdk" || spec["windows"].Count()==0 || spec["windows"].Count()>12000)
            throw new ArgumentException("native-reference-spec-unqualified");
        if(spec.Properties().Any(p=>!new[] {"version","initialState","name","capture","windows","qualifyFeature"}.Contains(p.Name)))
            throw new ArgumentException("native-reference-spec-field-unqualified");
        if((bool?)spec["qualifyFeature"]==true && qualifyFeature==null)
            throw new ArgumentException("native-reference-feature-qualification-adapter-required");
        var capture=(JObject)spec["capture"];
        var graph=NativeSdkReferenceGraph.Build(capture,registry,ids,decode);
        var supplied=new Dictionary<string,long>(StringComparer.Ordinal);
        var records=new JArray(); long elapsed=0;int restores=0,refusals=0,residuals=0;
        var answers=new Dictionary<string,string>(StringComparer.Ordinal);
        string Transform(string shape,int count)
        {
            string key=count+":"+shape;
            if(answers.TryGetValue(key,out var answer)) return answer;
            var item=decode(shape);
            for(int i=0;i<count;i++) item=registry.GetItem(new ShapeOperationRotate(1,registry,ids).Execute(item.Definition));
            answers.Add(key,item.Definition.Hash);return item.Definition.Hash;
        }
        foreach(var window in spec["windows"])
        {
            long start=(long)window["start"],delta=(long)window["delta"];
            int multiplier=(int)window["speed"];bool blocked=(bool)window["blocked"];
            if(start!=graph.Time || delta<=0 || delta>long.MaxValue-start || window["offers"].Count()>graph.Inlets.Count)
                throw new ArgumentException("native-reference-window-unqualified");
            var offers=window["offers"].Select(o=>new { Port=(string)o["port"],Shape=(string)o["shape"],Residual=(long)o["residual"] }).ToArray();
            if(offers.Select(o=>o.Port).Distinct().Count()!=offers.Length || offers.Any(o=>!graph.Inlets.ContainsKey(o.Port) || string.IsNullOrEmpty(o.Shape) || o.Residual<0 || o.Residual>delta))
                throw new ArgumentException("native-reference-offer-unqualified");
            var material=offers.Select(o=>decode(o.Shape)).ToArray();
            graph.SetSpeed(multiplier);
            var decisions=new bool[offers.Length];
            long begin=Stopwatch.GetTimestamp();
            graph.Update(start,delta,blocked);
            for(int i=0;i<offers.Length;i++) decisions[i]=graph.Offer(offers[i].Port,material[i],offers[i].Residual,delta);
            elapsed=checked(elapsed+Stopwatch.GetTimestamp()-begin);
            for(int i=0;i<offers.Length;i++) {
                if(!decisions[i]) { refusals++;continue; }
                if(offers[i].Residual>0) residuals++;
                string expected=Transform(offers[i].Shape,graph.RemainingRotations(offers[i].Port));
                supplied.TryGetValue(expected,out long count); supplied[expected]=checked(count+1);
            }
            if(graph.Accepted-graph.Delivered!=graph.Inventory) throw new InvalidOperationException("native-reference-mass-diff");
            var accounted=graph.NormalizedInventory(Transform);
            foreach(var output in graph.Outlets.Values.SelectMany(o=>o.Outputs)) {
                accounted.TryGetValue(output.Shape,out long count); accounted[output.Shape]=checked(count+1);
            }
            if(supplied.Count!=accounted.Count || supplied.Any(p=>!accounted.TryGetValue(p.Key,out long count) || count!=p.Value))
                throw new InvalidOperationException("native-reference-shape-ledger-diff");
            if((bool)window["restore"]) {
                if(graph.Inventory==0) throw new InvalidOperationException("native-reference-empty-restore-coverage");
                var saved=graph.Snapshot(); string digest=graph.StateDigest();
                graph=NativeSdkReferenceGraph.Build(capture,registry,ids,decode,JObject.Parse(saved.ToString()));
                if(graph.StateDigest()!=digest) throw new InvalidOperationException("native-reference-native-restore-diff");
                restores++;
            }
            records.Add(new JObject { ["end"]=graph.Time,["admissions"]=JArray.FromObject(decisions),["digest"]=graph.StateDigest(),
                ["accepted"]=graph.Accepted,["delivered"]=graph.Delivered,["inventory"]=graph.Inventory });
        }
        if(graph.Accepted==0 || graph.Delivered!=graph.Accepted || graph.Inventory!=0)
            throw new InvalidOperationException("native-reference-output-coverage-incomplete");
        return new JObject {
            ["version"]=1,["scope"]="SDK captured topology with declared downstream-first schedule; independent runtime calibration; not actual game scheduler or compact qualification",
            ["name"]=spec["name"].DeepClone(),["owners"]=graph.OwnerCount,["lanes"]=graph.LaneCount,
            ["inlets"]=graph.Inlets.Count,["outlets"]=graph.Outlets.Count,["order"]=JArray.FromObject(graph.DeclaredUpdateOrder),
            ["records"]=records,["finalState"]=graph.Snapshot(),["restores"]=restores,["refusals"]=refusals,["residualAdmissions"]=residuals,
            ["updateOfferMilliseconds"]=elapsed*1000.0/Stopwatch.Frequency,["timingScope"]="SDK Update and Offer only; excludes constructors/shape parsing/snapshot/digest/ledger",
            ["runtime"]=System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            ["featureQualification"]=(bool?)spec["qualifyFeature"]==true?qualifyFeature():null
        };
    }
}
