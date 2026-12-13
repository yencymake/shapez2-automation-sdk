using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Game.Core.Simulation;
using Newtonsoft.Json.Linq;

namespace Shapez2Automation.NativeSdk;

// Version-bound, isolated SDK execution. This is an oracle, not a production
// optimization or world owner. Captures supply topology/configuration only;
// state and the explicit update schedule belong to the experiment.
internal sealed class NativeSdkReferenceGraph
{
    private sealed class RotationConfig : IRotatorConfiguration
    {
        public RotatorMode Mode => throw new InvalidOperationException("reference operation bound explicitly");
        public BeltSpeed BeltSpeed { get; } = new BeltSpeed();
        public BeltDelay ProcessingDelay { get; } = new BeltDelay();
    }
    private sealed class SplitConfig : ISplitterConfiguration
    { public BeltSpeed BeltSpeed { get; } = new BeltSpeed(); public int NumOutputLanes => 2; }
    private sealed class MergeConfig : IMergerConfiguration
    { public BeltSpeed BeltSpeed { get; } = new BeltSpeed(); public int NumInputLanes => 2; }
    internal sealed class Outlet : IItemReceiver
    {
        internal bool Blocked;
        internal long End;
        internal readonly List<(string Shape,long At)> Outputs = new List<(string,long)>();
        public Steps MaxStep_S => Blocked ? Steps.Zero : LaneConstants.ItemSpacing;
        public bool CanAcceptItem(IBeltItem item) => !Blocked;
        public void HandOverItem(IBeltItem item, Ticks residual)
        {
            if (Blocked) throw new InvalidOperationException("reference blocked handover");
            Outputs.Add((((ShapeItem)item).Definition.Hash, checked(End-residual.Value)));
        }
    }
    private sealed class Owner
    {
        internal string Id;
        internal readonly List<string> Lanes = new List<string>();
        internal Action<long,long> Update;
        internal Action Clear;
    }
    private readonly Dictionary<string,Owner> owners = new Dictionary<string,Owner>(StringComparer.Ordinal);
    private readonly Dictionary<string,IItemReceiver> receivers = new Dictionary<string,IItemReceiver>(StringComparer.Ordinal);
    private readonly Dictionary<string,IItemProvider> providers = new Dictionary<string,IItemProvider>(StringComparer.Ordinal);
    private readonly Dictionary<string,Func<(string Shape,long Progress)[]>> stock = new Dictionary<string,Func<(string,long)[]>>(StringComparer.Ordinal);
    private readonly List<Owner> updateOrder = new List<Owner>();
    private readonly List<(BeltSpeed Speed,int Base)> speeds = new List<(BeltSpeed,int)>();
    private readonly List<(BeltDelay Delay,long Base)> delays = new List<(BeltDelay,long)>();
    private readonly Dictionary<string,Func<JObject>> junctionState = new Dictionary<string,Func<JObject>>(StringComparer.Ordinal);
    private readonly Dictionary<string,Func<JObject>> pathState = new Dictionary<string,Func<JObject>>(StringComparer.Ordinal);
    private readonly Dictionary<string,int> remainingRotations = new Dictionary<string,int>(StringComparer.Ordinal);
    private string sourceHash;
    private int speedMultiplier=1;
    internal readonly Dictionary<string,IItemReceiver> Inlets = new Dictionary<string,IItemReceiver>(StringComparer.Ordinal);
    internal readonly Dictionary<string,Outlet> Outlets = new Dictionary<string,Outlet>(StringComparer.Ordinal);
    internal long Time { get; private set; }
    internal long Accepted { get; private set; }
    internal long Delivered => Outlets.Values.Sum(o => (long)o.Outputs.Count);
    internal long Inventory => stock.Values.Sum(read => (long)read().Count(s => s.Shape != null));
    internal int OwnerCount => owners.Count;
    internal int LaneCount => stock.Count;
    internal IReadOnlyList<string> DeclaredUpdateOrder => updateOrder.Select(o => o.Id).ToArray();
    internal IItemReceiver NativeReceiver(string id)=>receivers[id];
    internal IItemProvider NativeProvider(string id)=>providers[id];
    internal (long Credit,bool? Modified,(string Shape,long Progress)[] Slots) RawLaneState(string id)=>
        (receivers[id].MaxStep_S.Value,pathState.TryGetValue(id,out var flags)?(bool?)flags()["modified"]:null,stock[id]());
    internal JObject RawJunctionState(string id)=>junctionState[id]();
    internal int RemainingRotations(string lane)=>remainingRotations[lane];
    private static string Hash(string value)
    { using(var sha=SHA256.Create()) return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(value)).Select(b=>b.ToString("x2"))); }
    private static T New<T>(params object[] args) => (T)Activator.CreateInstance(typeof(T), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, args, null);
    internal static (string Role, IItemLane Lane)[] CreateWorkloadTestLanes(IShapeRegistry registry,IShapeIdManager ids)
    {
        var graph=new NativeSdkReferenceGraph();
        var config=new RotationConfig();graph.Speed(config.BeltSpeed,37800);config.ProcessingDelay.Duration=new Ticks(777);
        var simulation=New<RotatorSimulation>(New<RotatorSimulationState>(),config,registry,new ShapeOperationRotate(1,registry,ids));
        return new[] { ("input",(IItemLane)Read<BeltLane>(simulation,"InputLane")),
            ("processing",(IItemLane)Read<DelayBeltLane>(simulation,"ProcessingLane")),
            ("output",(IItemLane)Read<BeltLane>(simulation,"OutputLane")) };
    }
    internal static IItemLane CreateFastPathNextLaneProbe(IShapeRegistry registry,IShapeIdManager ids,IItemReceiver receiver)
    {
        var graph=new NativeSdkReferenceGraph();var config=new RotationConfig();graph.Speed(config.BeltSpeed,37800);
        return New<Game.Core.Belts.BeltPath.FastBeltPathLane>(config.BeltSpeed,
            New<Game.Core.Belts.BeltPath.FastBeltPathLaneState>((short)1),receiver);
    }
    private static T Read<T>(object target,string name)
    {
        for(var type=target.GetType();type!=null;type=type.BaseType) {
            var field=type.GetField(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly);
            if(field!=null) { Check(field.FieldType==typeof(T),"field type "+name); return (T)field.GetValue(target); }
        }
        throw new MissingFieldException(target.GetType().FullName,name);
    }
    private static void Check(bool condition,string message) { if (!condition) throw new InvalidOperationException("native-reference:"+message); }
    private static void Write<T>(object target,string name,T value)
    {
        for(var type=target.GetType();type!=null;type=type.BaseType) {
            var field=type.GetField(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly);
            if(field!=null) { Check(field.FieldType==typeof(T),"restore field type "+name); field.SetValue(target,value); return; }
        }
        throw new MissingFieldException(target.GetType().FullName,name);
    }
    private void Speed(BeltSpeed target,long raw)
    {
        Check(raw > 0 && raw <= int.MaxValue,"positive raw speed");
        target.StepsPerTick = New<StepRate>((int)raw); speeds.Add((target,(int)raw));
    }
    private void Single(string id,Owner owner,IItemReceiver receiver,IItemProvider provider,BeltLaneState state)
    {
        receivers.Add(id,receiver); providers.Add(id,provider); owner.Lanes.Add(id);
        stock.Add(id,() => new[] { (state.Item == null ? null : ((ShapeItem)state.Item).Definition.Hash,state.Progress_S.Value) });
    }
    internal static NativeSdkReferenceGraph Build(JObject capture,IShapeRegistry registry,IShapeIdManager ids,Func<string,ShapeItem> decode,JObject restored=null)
    {
        Check(typeof(RotatorSimulation).Module.ModuleVersionId.ToString("D")=="5f628619-12c5-4b3f-a02f-bb266ad3bc91","machine version");
        Check(typeof(DelayBeltLane).Module.ModuleVersionId.ToString("D")=="cff473b1-1ee1-4e3b-a6db-6ed381800dd4","lane version");
        Check((bool)capture["ok"] && (bool)capture["physicalOwnerReferencesQualified"],"capture ownership qualification");
        var graph = new NativeSdkReferenceGraph();
        graph.sourceHash=Hash(capture.ToString(Newtonsoft.Json.Formatting.None));
        Check(restored==null || (string)restored["sourceHash"]==graph.sourceHash,"restore topology/configuration identity");
        var saved=restored==null?null:restored["lanes"].ToDictionary(l=>(string)l["id"],StringComparer.Ordinal);
        void Seed(string id,IEnumerable<BeltLaneState> targets) {
            if(saved==null) return;
            var slots=saved[id]["slots"].ToArray(); var lanes=targets.ToArray();
            Check(slots.Length==lanes.Length,"restore slot count");
            for(int i=0;i<slots.Length;i++) { string shape=(string)slots[i]["shape"];
                lanes[i].Item=shape==null?null:decode(shape); lanes[i].Progress_S=new Steps((long)slots[i]["progress"]); }
        }
        var profiles = capture["profiles"].ToArray();
        var junctions = capture["junctions"].ToDictionary(j => (string)j["BuildingId"],StringComparer.Ordinal);
        var buildings = capture["buildings"].ToDictionary(b => (string)b["id"],StringComparer.Ordinal);
        foreach (var group in profiles.GroupBy(p => (string)p["BuildingId"]))
        {
            var rows = group.ToArray(); string type = (string)rows[0]["SimulationType"];
            Check(rows.All(p => (string)p["SimulationType"]==type && (string)p["SimulationModuleVersionId"]=="5f628619-12c5-4b3f-a02f-bb266ad3bc91" &&
                (string)p["LaneModuleVersionId"]=="cff473b1-1ee1-4e3b-a6db-6ed381800dd4"),"uniform owner version");
            Check(rows.All(p => (long)p["ItemSpacingStepsRaw"]==LaneConstants.ItemSpacing.Value),"spacing units");
            foreach(var p in rows) {
                bool accept=type=="MergerSimulation" || type=="RotatorSimulation" && (string)p["LaneType"]=="DelayBeltLane";
                bool clamp=type=="MergerSimulation" && p["SimulationMemberPaths"].Any(m=>((string)m).Contains("::_InputLanes["));
                Check(!(bool)p["HasPreAcceptHook"] && (bool)p["HasAcceptHook"]==accept && !(bool)p["HasPostAcceptHook"] &&
                    !(bool)p["HasPostHandoverHook"] && (bool)p["HasMaxStepClampHook"]==clamp,"exact audited hook contract");
            }
            var owner = new Owner { Id=group.Key }; graph.owners.Add(owner.Id,owner);
            if (type=="Game.Content.BuildingPath.Simulation.ConveyorPathSimulation")
            {
                Check(rows.Length==1 && (string)rows[0]["LaneType"]=="BeltPathLane","path identity");
                var p=rows[0];
                Check(new[] { "HasPreAcceptHook","HasAcceptHook","HasPostAcceptHook","HasPostHandoverHook","HasMaxStepClampHook" }.All(k => !(bool)p[k]),"plain path hooks");
                int capacity=(int)p["ItemCapacity"];
                Check(capacity>0 && (long)p["LengthStepsRaw"]==checked(capacity*LaneConstants.ItemSpacing.Value) &&
                    (long)p["SlotLengthStepsRaw"]==LaneConstants.ItemSpacing.Value,"path length/capacity");
                var speed=new BeltSpeed(); graph.Speed(speed,(long)p["StepRateRaw"]);
                var state=New<BeltPathLaneState>(capacity);
                string id=(string)p["Id"];
                if(saved!=null) {
                    var slots=saved[id]["slots"].ToArray(); Check(slots.Length==state.Slots.Count,"restore path slot count");
                    for(int i=0;i<slots.Length;i++) { string shape=(string)slots[i]["shape"]; state.Slots[i].Item=shape==null?null:decode(shape); state.Slots[i].Progress_S=new Steps((long)slots[i]["progress"]); }
                    var flags=restored["pathFlags"][id]; state.HasBeenModifiedExternally=(bool)flags["modified"];
                }
                var lane=New<BeltPathLane>(speed,state,null);
                graph.receivers.Add(id,lane); graph.providers.Add(id,lane); owner.Lanes.Add(id);
                graph.stock.Add(id,()=>state.Slots.Select(s => (s.Item==null?null:((ShapeItem)s.Item).Definition.Hash,s.Progress_S.Value)).ToArray());
                graph.pathState.Add(id,()=>JObject.FromObject(new { modified=state.HasBeenModifiedExternally }));
                owner.Update=(start,delta)=>lane.Update(new Ticks(delta));
                owner.Clear=lane.Clear;
            }
            else if (type=="RotatorSimulation")
            {
                Check(rows.Length==3 && (string)buildings[group.Key]["rotatorMode"]=="ClockwiseOnePart","rotation operation binding");
                JToken Role(string role)=>rows.Single(p=>p["SimulationMemberPaths"].Any(m=>(string)m=="RotatorSimulation::"+role));
                var input=Role("InputLane"); var process=Role("ProcessingLane"); var output=Role("OutputLane");
                Check((string)input["LaneType"]=="BeltLane" && (string)output["LaneType"]=="BeltLane" && (string)process["LaneType"]=="DelayBeltLane","rotation storage roles");
                Check((bool)process["HasAcceptHook"] && !(bool)input["HasPreAcceptHook"] && !(bool)output["HasPreAcceptHook"],"rotation hooks");
                var config=new RotationConfig(); graph.Speed(config.BeltSpeed,(long)input["StepRateRaw"]);
                Check((long)input["StepRateRaw"]==(long)output["StepRateRaw"] && (long)process["DurationTicks"]>0,"rotation parameters");
                config.ProcessingDelay.Duration=new Ticks((long)process["DurationTicks"]); graph.delays.Add((config.ProcessingDelay,config.ProcessingDelay.Duration.Value));
                var state=New<RotatorSimulationState>();
                Seed((string)input["Id"],new[] { state.InputLaneState }); Seed((string)process["Id"],new[] { state.ProcessingLaneState }); Seed((string)output["Id"],new[] { state.OutputLaneState });
                var simulation=New<RotatorSimulation>(state,config,registry,new ShapeOperationRotate(1,registry,ids));
                var inputLane=Read<BeltLane>(simulation,"InputLane"); var processingLane=Read<DelayBeltLane>(simulation,"ProcessingLane");
                var outputLane=Read<BeltLane>(simulation,"OutputLane");
                graph.Single((string)input["Id"],owner,simulation.GetItemReceiver(0),inputLane,state.InputLaneState);
                graph.Single((string)process["Id"],owner,processingLane,processingLane,state.ProcessingLaneState);
                graph.Single((string)output["Id"],owner,outputLane,simulation.GetItemProvider(0),state.OutputLaneState);
                owner.Update=(start,delta)=>simulation.Update(new Ticks(start),new Ticks(delta));
                owner.Clear=((ISimulation)simulation).ClearContent;
            }
            else if (type=="Splitter1To2Simulation")
            {
                var j=junctions[group.Key];
                Check((bool)j["IsSplitter"] && (bool)j["HasCompleteIdentity"] && j["InputLaneIds"].Count()==1 && j["OutputLaneIds"].Count()==2,"splitter roles");
                var config=new SplitConfig(); graph.Speed(config.BeltSpeed,(long)rows[0]["StepRateRaw"]);
                Check(rows.All(p=>(long)p["StepRateRaw"]==(long)rows[0]["StepRateRaw"]),"splitter speed binding");
                var state=New<PrioritySplitterSimulationState>(); state.OutputLaneStates=new[] { New<BeltLaneState>(),New<BeltLaneState>() };
                Seed((string)j["InputLaneIds"][0],new[] {state.InputLaneState});
                for(int i=0;i<2;i++) Seed((string)j["OutputLaneIds"][i],new[] {state.OutputLaneStates[i]});
                if(restored!=null) state.PrioritizedIndex=(byte)restored["junctionState"][group.Key]["priority"];
                graph.junctionState.Add(group.Key,()=>JObject.FromObject(new { priority=state.PrioritizedIndex }));
                var simulation=New<SplitterSimulation<PrioritySplitterSimulationState>>(state,config,new RoundRobinDistributionBehaviour(state));
                graph.Single((string)j["InputLaneIds"][0],owner,simulation.GetItemReceiver(0),Read<BeltLane>(simulation,"InputLane"),state.InputLaneState);
                var outputLanes=Read<BeltLane[]>(simulation,"_OutputLanes");
                for(int i=0;i<2;i++) graph.Single((string)j["OutputLaneIds"][i],owner,outputLanes[i],simulation.GetItemProvider(i),state.OutputLaneStates[i]);
                owner.Update=(start,delta)=>simulation.Update(new Ticks(start),new Ticks(delta));
                owner.Clear=((ISimulation)simulation).ClearContent;
            }
            else if(type=="MergerSimulation")
            {
                var j=junctions[group.Key];
                Check((bool)j["IsMerger"] && (bool)j["HasCompleteIdentity"] && j["InputLaneIds"].Count()==2 && j["OutputLaneIds"].Count()==1,"merger roles");
                var config=new MergeConfig(); graph.Speed(config.BeltSpeed,(long)rows[0]["StepRateRaw"]);
                Check(rows.All(p=>(long)p["StepRateRaw"]==(long)rows[0]["StepRateRaw"]),"merger speed binding");
                var state=New<MergerSimulationState>(); state.InputLaneStates=new[] { New<BeltLaneState>(),New<BeltLaneState>() };
                for(int i=0;i<2;i++) Seed((string)j["InputLaneIds"][i],new[] {state.InputLaneStates[i]});
                Seed((string)j["OutputLaneIds"][0],new[] {state.OutputLaneState});
                if(restored!=null) { state.CurrentInputIndex=(short)restored["junctionState"][group.Key]["current"]; state.PreferredInputIndex=(byte)restored["junctionState"][group.Key]["preferred"]; }
                graph.junctionState.Add(group.Key,()=>JObject.FromObject(new { current=state.CurrentInputIndex,preferred=state.PreferredInputIndex }));
                var simulation=New<MergerSimulation>(state,config);
                var inputLanes=Read<BeltLane[]>(simulation,"_InputLanes");
                for(int i=0;i<2;i++) graph.Single((string)j["InputLaneIds"][i],owner,simulation.GetItemReceiver(i),inputLanes[i],state.InputLaneStates[i]);
                graph.Single((string)j["OutputLaneIds"][0],owner,Read<BeltLane>(simulation,"OutputLane"),simulation.GetItemProvider(0),state.OutputLaneState);
                owner.Update=(start,delta)=>simulation.Update(new Ticks(start),new Ticks(delta));
                owner.Clear=((ISimulation)simulation).ClearContent;
            }
            else throw new InvalidOperationException("native-reference:unsupported owner "+type);
        }
        var laneOwner=graph.owners.Values.SelectMany(o=>o.Lanes.Select(l=>(Lane:l,Owner:o))).ToDictionary(x=>x.Lane,x=>x.Owner,StringComparer.Ordinal);
        var nextOwners=graph.owners.Keys.ToDictionary(k=>k,k=>new HashSet<string>(StringComparer.Ordinal),StringComparer.Ordinal);
        foreach(var p in profiles)
        {
            string id=(string)p["Id"], next=(string)p["NextLaneId"];
            if(!string.IsNullOrEmpty(next) && graph.receivers.TryGetValue(next,out var receiver)) {
                graph.providers[id].NextLane=receiver;
                if(laneOwner[id]!=laneOwner[next]) nextOwners[laneOwner[id].Id].Add(laneOwner[next].Id);
            } else if((string)p["SimulationType"]=="Splitter1To2Simulation" && (string)p["NextReceiverType"]=="SplittingItemDistributor") {
                // The audited SDK constructor owns this exact distributor.
            } else {
                var ports=capture["ports"].Where(port=>!(bool)port["input"] && (string)port["stageId"]==id).ToArray();
                Check(ports.Length==1,"unmapped successor "+id);
                var sink=new Outlet(); graph.Outlets.Add(id,sink); graph.providers[id].NextLane=sink;
            }
        }
        foreach(var port in capture["ports"].Where(p=>(bool)p["input"])) graph.Inlets.Add((string)port["stageId"],graph.receivers[(string)port["stageId"]]);
        Check(graph.Inlets.Count>0 && graph.Inlets.Count==graph.Outlets.Count,"finite paired external ports");
        var pending=new HashSet<string>(graph.owners.Keys,StringComparer.Ordinal);
        while(pending.Count>0) {
            var ready=pending.Where(id=>nextOwners[id].All(n=>!pending.Contains(n))).OrderBy(id=>id,StringComparer.Ordinal).ToArray();
            Check(ready.Length>0,"owner graph cycle");
            foreach(string id in ready) { graph.updateOrder.Add(graph.owners[id]); pending.Remove(id); }
        }
        var operations=new Dictionary<string,int>(StringComparer.Ordinal);
        foreach(var owner in graph.updateOrder) {
            var tails=nextOwners[owner.Id].Select(id=>operations[id]).Distinct().ToArray();
            Check(tails.Length<=1,"unequal branch operation count");
            bool rotates=(string)profiles.First(p=>(string)p["BuildingId"]==owner.Id)["SimulationType"]=="RotatorSimulation";
            int count=(rotates?1:0)+(tails.Length==0?0:tails[0]); operations.Add(owner.Id,count);
            foreach(string lane in owner.Lanes) {
                bool transformed=rotates && !profiles.Single(p=>(string)p["Id"]==lane)["SimulationMemberPaths"].Any(m=>(string)m=="RotatorSimulation::InputLane");
                graph.remainingRotations.Add(lane,count-(transformed?1:0));
            }
        }
        if(restored!=null) {
            graph.Time=(long)restored["time"]; graph.Accepted=(long)restored["accepted"]; graph.SetSpeed((int)restored["speedMultiplier"]);
            foreach(var pair in saved) {
                var receiver=graph.receivers[pair.Key];
                if(receiver is BeltLane || receiver is BeltPathLane) Write(receiver,"_MaxStep_S",new Steps((long)pair.Value["credit"]));
                if(receiver is BeltPathLane) Write(receiver,"_CanMoveUnsafe",(bool)pair.Value["canMoveUnsafe"]);
            }
            foreach(var o in restored["outputs"]) {
                var sink=graph.Outlets[(string)o["id"]]; sink.End=graph.Time; sink.Blocked=(bool)o["blocked"];
                foreach(var row in o["rows"]) sink.Outputs.Add(((string)row["shape"],(long)row["at"]));
            }
        }
        return graph;
    }
    internal void SetSpeed(int multiplier)
    {
        Check(multiplier==1 || multiplier==2,"speed domain");
        speedMultiplier=multiplier;
        foreach(var p in speeds) p.Speed.StepsPerTick=New<StepRate>(checked(p.Base*multiplier));
        foreach(var p in delays) { Check(p.Base%multiplier==0,"integral delay upgrade"); p.Delay.Duration=new Ticks(p.Base/multiplier); }
    }
    internal void Update(long start,long delta,bool blocked)
        =>UpdateWithOwnerObserver(start,delta,blocked,null);
    internal void ClearContent()
    {
        foreach(var owner in updateOrder) owner.Clear();
        Accepted=0;foreach(var sink in Outlets.Values) sink.Outputs.Clear();
    }
    internal void UpdateWithOwnerObserver(long start,long delta,bool blocked,Action<int,string> afterOwner)
    {
        Check(start==Time && delta>0 && delta<=long.MaxValue-start,"window");
        foreach(var sink in Outlets.Values) { sink.End=start+delta; sink.Blocked=blocked; }
        for(int i=0;i<updateOrder.Count;i++) {var owner=updateOrder[i];owner.Update(start,delta);afterOwner?.Invoke(i,owner.Id);}
        Time=start+delta;
    }
    internal bool Offer(string port,ShapeItem item,long residual,long delta)
    {
        Check(residual>=0 && residual<=delta,"residual");
        var inlet=Inlets[port]; if(!inlet.CanAcceptItem(item)) return false;
        inlet.HandOverItem(item,new Ticks(residual)); Accepted=checked(Accepted+1); return true;
    }
    internal JObject Snapshot()
    {
        return JObject.FromObject(new { sourceHash,speedMultiplier,time=Time,accepted=Accepted,delivered=Delivered,inventory=Inventory,
            junctionState=junctionState.ToDictionary(p=>p.Key,p=>p.Value()),pathFlags=pathState.ToDictionary(p=>p.Key,p=>p.Value()),
            lanes=stock.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>new { id=p.Key,
                slots=p.Value().Select(s=>new { shape=s.Shape,progress=s.Progress }).ToArray(), credit=receivers[p.Key].MaxStep_S.Value,
                canMoveUnsafe=receivers[p.Key] is BeltPathLane path && path.CanMoveUnsafe }).ToArray(),
            outputs=Outlets.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>new { id=p.Key,
                blocked=p.Value.Blocked,rows=p.Value.Outputs.Select(o=>new { shape=o.Shape,at=o.At }).ToArray() }).ToArray() });
    }
    internal Dictionary<string,long> NormalizedInventory(Func<string,int,string> transform)
    {
        var result=new Dictionary<string,long>(StringComparer.Ordinal);
        foreach(var lane in stock) foreach(var slot in lane.Value()) if(slot.Shape!=null) {
            string expected=transform(slot.Shape,remainingRotations[lane.Key]);
            result.TryGetValue(expected,out long count); result[expected]=checked(count+1);
        }
        return result;
    }
    internal string StateDigest()
    {
        ulong value=14695981039346656037UL;
        void Number(long n) { unchecked { for(int i=0;i<8;i++) { value^=(byte)n;value*=1099511628211UL;n>>=8; } } }
        void Text(string text) { if(text==null) { Number(-1);return; } Number(text.Length); foreach(char ch in text) Number(ch); }
        Number(Time);Number(Accepted);Number(Delivered);Number(speedMultiplier);
        foreach(var lane in stock.OrderBy(p=>p.Key,StringComparer.Ordinal)) {
            Text(lane.Key);Number(receivers[lane.Key].MaxStep_S.Value);
            Number(receivers[lane.Key] is BeltPathLane path && path.CanMoveUnsafe?1:0);
            foreach(var slot in lane.Value()) { Text(slot.Shape);Number(slot.Progress); }
        }
        foreach(var state in junctionState.OrderBy(p=>p.Key,StringComparer.Ordinal)) { Text(state.Key);Text(state.Value().ToString(Newtonsoft.Json.Formatting.None)); }
        foreach(var state in pathState.OrderBy(p=>p.Key,StringComparer.Ordinal)) { Text(state.Key);Text(state.Value().ToString(Newtonsoft.Json.Formatting.None)); }
        foreach(var sink in Outlets.OrderBy(p=>p.Key,StringComparer.Ordinal)) {
            Text(sink.Key);Number(sink.Value.Blocked?1:0);
            foreach(var output in sink.Value.Outputs) { Text(output.Shape);Number(output.At); }
        }
        return value.ToString("x16");
    }
}
