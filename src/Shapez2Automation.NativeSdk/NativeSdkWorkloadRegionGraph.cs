using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game.Core.Simulation;
using Newtonsoft.Json.Linq;

namespace Shapez2Automation.NativeSdk;

// SDK-only replay adapter. External receiver calls are supplied by the captured
// environment; all selected owners execute their actual native implementations.
internal sealed class NativeSdkWorkloadRegionGraph
{
    private sealed class RotationConfig : IRotatorConfiguration
    {
        public RotatorMode Mode => throw new InvalidOperationException("explicit rotation binding required");
        public BeltSpeed BeltSpeed { get; } = new BeltSpeed();
        public BeltDelay ProcessingDelay { get; } = new BeltDelay();
    }
    private sealed class SplitConfig : ISplitterConfiguration
    { public BeltSpeed BeltSpeed { get; } = new BeltSpeed(); public int NumOutputLanes => 2; }
    private sealed class MergeConfig : IMergerConfiguration
    { public BeltSpeed BeltSpeed { get; } = new BeltSpeed(); public int NumInputLanes => 2; }
    private sealed class Boundary : IItemReceiver
    {
        internal string Source;
        internal Func<string,string,IBeltItem,long,long> Call;
        public Steps MaxStep_S => new Steps(Call(Source,"maxstep",null,0));
        public bool CanAcceptItem(IBeltItem item) => Call(Source,"can-accept-item",item,0)!=0;
        public void HandOverItem(IBeltItem item,Ticks residual) => Call(Source,"hand-over-item",item,residual.Value);
    }
    // Observe the actual distributor decision without replacing its algorithm,
    // state, output lanes or return value. Nested output probes count once.
    private sealed class AdmissionObserver : IItemReceiver
    {
        internal IItemReceiver Inner;
        internal Action<IBeltItem,bool> Observed;
        public Steps MaxStep_S => Inner.MaxStep_S;
        public bool CanAcceptItem(IBeltItem item) { bool result=Inner.CanAcceptItem(item);Observed(item,result);return result; }
        public void HandOverItem(IBeltItem item,Ticks residual) => Inner.HandOverItem(item,residual);
    }
    private sealed class Lane
    {
        internal int Owner;
        internal IItemLane Native;
        internal object[] Slots;
        internal BeltPathLaneState Path;
    }
    private readonly Dictionary<string,Lane> lanes = new Dictionary<string,Lane>(StringComparer.Ordinal);
    private readonly Dictionary<int,Action<long,long>> updates = new Dictionary<int,Action<long,long>>();
    private readonly Dictionary<int,Func<JObject>> junctions = new Dictionary<int,Func<JObject>>();
    private readonly Dictionary<int,Action<JToken>> restoreJunction = new Dictionary<int,Action<JToken>>();
    private readonly Func<string,ShapeItem> decode;
    internal Func<string,string,IBeltItem,long,long> BoundaryCall;
    internal Action<int,string,IBeltItem,bool> SplitterAdmissionObserved;
    private static IBeltItem Item(object slot) => slot is BeltLaneState lane ? lane.Item : ((BeltSlotState)slot).Item;
    private static long Progress(object slot) => slot is BeltLaneState lane ? lane.Progress_S.Value : ((BeltSlotState)slot).Progress_S.Value;
    private static void RestoreSlot(object slot,IBeltItem item,long progress) {
        if(slot is BeltLaneState lane) {lane.Item=item;lane.Progress_S=new Steps(progress);}
        else {var path=(BeltSlotState)slot;path.Item=item;path.Progress_S=new Steps(progress);}
    }
    internal long Inventory => lanes.Values.Sum(l=>(long)l.Slots.Count(s=>Item(s)!=null));
    internal IEnumerable<int> Owners => updates.Keys;
    internal IItemReceiver Receiver(string token) => (IItemReceiver)lanes[token].Native;
    internal void Update(int owner,long start,long delta) => updates[owner](start,delta);
    private static T New<T>(params object[] args) => (T)Activator.CreateInstance(typeof(T),BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,args,null);
    private static FieldInfo Field(object value,string name)
    {
        for(var type=value.GetType();type!=null;type=type.BaseType) {
            var field=type.GetField(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly);
            if(field!=null)return field;
        }
        throw new InvalidOperationException("region SDK field absent: "+name);
    }
    private static void Check(bool value,string error) { if(!value)throw new InvalidOperationException(error); }
    internal NativeSdkWorkloadRegionGraph(JToken capture,JToken first,IShapeRegistry registry,IShapeIdManager ids,
        Func<string,ShapeItem> decode,IDictionary<int,int> rotations,bool observeSplitter=true)
    {
        this.decode=decode;
        var rows=first["lanes"].ToArray();
        foreach(var owner in first["selectedBuildings"]) {
            int id=(int)owner["buildingId"]; string type=(string)owner["simulationType"];
            var owned=rows.Where(r=>(int)r["buildingId"]==id).ToArray();
            var rates=owned.Where(r=>r["rateRaw"]?.Type!=JTokenType.Null).Select(r=>(long)r["rateRaw"]).Distinct().ToArray();
            Check(rates.Length==1 && rates[0]>0,"region owner transport rates are not one positive native speed");
            JToken Role(string role)=>owned.Single(r=>(string)r["role"]==role);
            int Rate(JToken r)=>checked((int)(long)r["rateRaw"]);
            void Add(JToken r,IItemLane native,params object[] states) {
                lanes.Add((string)r["laneToken"],new Lane { Owner=id,Native=native,Slots=states });
            }
            if(type=="RotatorSimulation") {
                Check(owned.Length==3 && rotations.ContainsKey(id) && rotations[id]>=0 && rotations[id]<=3,"region rotor metadata missing");
                var config=new RotationConfig(); config.BeltSpeed.StepsPerTick=New<StepRate>(Rate(Role("input")));
                config.ProcessingDelay.Duration=new Ticks((long)Role("processing")["delayRaw"]);
                var state=New<RotatorSimulationState>();
                var sim=New<RotatorSimulation>(state,config,registry,new ShapeOperationRotate(rotations[id],registry,ids));
                Add(Role("input"),sim.InputLane,state.InputLaneState); Add(Role("processing"),sim.ProcessingLane,state.ProcessingLaneState);
                Add(Role("output"),sim.OutputLane,state.OutputLaneState);
                updates.Add(id,(start,delta)=>sim.Update(new Ticks(start),new Ticks(delta)));
            } else if(type=="Splitter1To2Simulation") {
                Check(owned.Length==3,"region splitter lane coverage");
                var config=new SplitConfig();config.BeltSpeed.StepsPerTick=New<StepRate>(Rate(Role("input")));
                var state=New<PrioritySplitterSimulationState>(); state.OutputLaneStates=new[]{New<BeltLaneState>(),New<BeltLaneState>()};
                var sim=New<Splitter1To2Simulation>(state,config);
                Add(Role("input"),(IItemLane)sim.GetItemReceiver(0),state.InputLaneState);
                var inlet=(IItemProvider)sim.GetItemReceiver(0);
                Check(inlet.NextLane is SplittingItemDistributor && ReferenceEquals(inlet.NextLane,Field(sim,"ItemDistributor").GetValue(sim)),"splitter native distributor binding differs");
                string inputToken=(string)Role("input")["laneToken"];
                if(observeSplitter) inlet.NextLane=new AdmissionObserver {Inner=inlet.NextLane,Observed=(item,accepted)=>SplitterAdmissionObserved?.Invoke(id,inputToken,item,accepted)};
                for(int i=0;i<2;i++)Add(Role("output"+i),(IItemLane)sim.GetItemProvider(i),state.OutputLaneStates[i]);
                junctions.Add(id,()=>new JObject { ["priority"]=state.PrioritizedIndex,["current"]=null,["preferred"]=null });
                restoreJunction.Add(id,j=>state.PrioritizedIndex=(byte)j["priority"]);
                updates.Add(id,(start,delta)=>sim.Update(new Ticks(start),new Ticks(delta)));
            } else if(type=="MergerSimulation") {
                Check(owned.Length==3,"region merger lane coverage");
                var config=new MergeConfig();config.BeltSpeed.StepsPerTick=New<StepRate>(Rate(Role("output")));
                var state=New<MergerSimulationState>();state.InputLaneStates=new[]{New<BeltLaneState>(),New<BeltLaneState>()};
                var sim=New<MergerSimulation>(state,config);
                for(int i=0;i<2;i++)Add(Role("input"+i),(IItemLane)sim.GetItemReceiver(i),state.InputLaneStates[i]);
                Add(Role("output"),(IItemLane)sim.GetItemProvider(0),state.OutputLaneState);
                junctions.Add(id,()=>new JObject { ["priority"]=null,["current"]=state.CurrentInputIndex,["preferred"]=state.PreferredInputIndex });
                restoreJunction.Add(id,j=>{state.CurrentInputIndex=(short)j["current"];state.PreferredInputIndex=(byte)j["preferred"];});
                updates.Add(id,(start,delta)=>sim.Update(new Ticks(start),new Ticks(delta)));
            } else if(type=="Game.Content.BuildingPath.Simulation.ConveyorPathSimulation" || type=="ConveyorPathSimulation") {
                Check(owned.Length==1,"region path owner ambiguity");var row=owned[0]; int capacity=(int)row["pathCapacity"];
                Check(capacity>0 && (long)row["pathLengthRaw"]==checked(capacity*LaneConstants.ItemSpacing.Value) &&
                    (long)row["pathSlotLengthRaw"]==LaneConstants.ItemSpacing.Value,"region path geometry differs");
                var speed=new BeltSpeed { StepsPerTick=New<StepRate>(Rate(row)) };var state=New<BeltPathLaneState>(capacity);
                var lane=New<BeltPathLane>(speed,state,null);Add(row,lane,state.Slots.Cast<object>().ToArray());
                lanes[(string)row["laneToken"]].Path=state;
                updates.Add(id,(start,delta)=>lane.Update(new Ticks(delta)));
            } else throw new InvalidOperationException("unsupported region owner: "+type);
        }
        foreach(var edge in capture["regionEdges"]) {
            var from=lanes[(string)edge["fromLaneToken"]];var to=lanes[(string)edge["toLaneToken"]];
            if(from.Owner!=to.Owner)((IItemProvider)from.Native).NextLane=(IItemReceiver)to.Native;
        }
        foreach(var edge in capture["outputBindings"]) {
            string token=(string)edge["fromLaneToken"];
            ((IItemProvider)lanes[token].Native).NextLane=new Boundary {Source=token,Call=(s,k,item,residual)=>BoundaryCall(s,k,item,residual)};
        }
        // Restore only after all native constructors and connections have run.
        foreach(var row in rows) {
            var lane=lanes[(string)row["laneToken"]];var slots=row["slots"].ToArray();
            Check(slots.Length==lane.Slots.Length,"region initial slot coverage");
            for(int i=0;i<slots.Length;i++) {string shape=(string)slots[i]["shape"];RestoreSlot(lane.Slots[i],shape==null?null:decode(shape),(long)slots[i]["progressRaw"]);}
            if(lane.Native is BeltLane || lane.Native is BeltPathLane)Field(lane.Native,"_MaxStep_S").SetValue(lane.Native,new Steps((long)row["maxStepCacheRaw"]));
            if(lane.Path!=null) {lane.Path.HasBeenModifiedExternally=(bool)row["pathHasBeenModifiedExternally"];Field(lane.Native,"_CanMoveUnsafe").SetValue(lane.Native,(bool)row["pathCanMoveUnsafe"]);}
        }
        foreach(var owner in first["selectedBuildings"])if(restoreJunction.TryGetValue((int)owner["buildingId"],out var restore))restore(owner["junctionState"]);
    }
    internal void Compare(JToken snapshot)
    {
        foreach(var row in snapshot["lanes"]) {
            string token=(string)row["laneToken"];var lane=lanes[token];var slots=row["slots"].ToArray();
            Check(slots.Length==lane.Slots.Length,"region state slot count changed");
            for(int i=0;i<slots.Length;i++)Check((Item(lane.Slots[i]) as ShapeItem)?.Definition.Hash==(string)slots[i]["shape"] &&
                Progress(lane.Slots[i])==(long)slots[i]["progressRaw"],"region slot differs: "+token+"/"+i+" at "+snapshot["clusterTime"]);
            if(lane.Native is BeltLane || lane.Native is BeltPathLane)Check(((Steps)Field(lane.Native,"_MaxStep_S").GetValue(lane.Native)).Value==(long)row["maxStepCacheRaw"],"region cache differs: "+token);
            if(lane.Path!=null)Check(lane.Path.HasBeenModifiedExternally==(bool)row["pathHasBeenModifiedExternally"] &&
                (bool)Field(lane.Native,"_CanMoveUnsafe").GetValue(lane.Native)==(bool)row["pathCanMoveUnsafe"],"region path flags differ: "+token);
        }
        foreach(var owner in snapshot["selectedBuildings"])if(junctions.TryGetValue((int)owner["buildingId"],out var state))
            Check(JToken.DeepEquals(state(),owner["junctionState"]),"region junction state differs: "+owner["buildingId"]);
    }
    internal JObject Export(JToken template)
    {
        var result=(JObject)template.DeepClone();
        foreach(var row in result["lanes"]) {
            var lane=lanes[(string)row["laneToken"]];
            row["slots"]=new JArray(lane.Slots.Select(s=>new JObject { ["shape"]=(Item(s) as ShapeItem)?.Definition.Hash,["progressRaw"]=Progress(s) }));
            if(lane.Native is BeltLane || lane.Native is BeltPathLane)row["maxStepCacheRaw"]=((Steps)Field(lane.Native,"_MaxStep_S").GetValue(lane.Native)).Value;
            if(lane.Path!=null) {row["pathHasBeenModifiedExternally"]=lane.Path.HasBeenModifiedExternally;row["pathCanMoveUnsafe"]=(bool)Field(lane.Native,"_CanMoveUnsafe").GetValue(lane.Native);}
        }
        foreach(var owner in result["selectedBuildings"])if(junctions.TryGetValue((int)owner["buildingId"],out var state))owner["junctionState"]=state();
        return result;
    }
}
