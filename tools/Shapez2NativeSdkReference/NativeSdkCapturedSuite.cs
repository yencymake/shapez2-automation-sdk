using Game.Core.Simulation;
using System.Reflection;
using Newtonsoft.Json.Linq;

internal static class NativeSdkCapturedSuite
{
    private static void Require(bool value,string message) { if(!value) throw new InvalidOperationException(message); }
    private sealed class Part : IShapeSubPart
    {
        public Part(char code) { Code = code; }
        public char Code { get; }
        public bool DestroyOnFallDown => false;
        public bool AllowColor => Code != 'P';
        public bool AllowChangingColor => Code != 'P';
    }
    private sealed class Color : IShapeColor
    { public Color(char code) { Code = code; } public char Code { get; } }

    internal static void Run(string capturePath, string directory,
        IReadOnlyList<NativeSdkAudit.AssemblyFingerprint> auditedAssemblies)
    {
        Directory.CreateDirectory(directory);
        var capture=JObject.Parse(File.ReadAllText(capturePath));
        var reports=new JArray();
        foreach(int hz in new[] {119,61}) foreach(string pattern in new[] {"phase","blocked","upgrade","mixed","restore","starved"})
        {
            string name=pattern+"-"+hz;
            var ids=new ShapeIdManager();
            var factory=new FlexibleShapeDefinitionFactory("CRSW".Select(c=>(IShapeSubPart)new Part(c)),
                "urgbwyc".Select(c=>(IShapeColor)new Color(c)),new ShapeHashParser(),ids);
            var registry=new ShapeRegistry(factory,ids);
            ShapeItem Decode(string hash) {
                Require(factory.TryCreateShapeDefinition(hash,out var definition),"captured SDK shape parse");
                return registry.GetItem(definition.Id);
            }
            if(hz==119 && pattern=="phase") {
                foreach(string mutation in new[] {"hook","version","spacing"}) {
                    var invalid=(JObject)capture.DeepClone();var profile=invalid["profiles"][0];
                    if(mutation=="hook") profile["HasPostAcceptHook"]=true;
                    if(mutation=="version") profile["SimulationModuleVersionId"]="unqualified";
                    if(mutation=="spacing") profile["ItemSpacingStepsRaw"]=1;
                    bool rejected=false;
                    try { NativeSdkReferenceGraph.Build(invalid,registry,ids,Decode); }
                    catch(InvalidOperationException error) when(error.Message.StartsWith("native-reference:")) { rejected=true; }
                    Require(rejected,"SDK graph rejects incompatible "+mutation);
                }
            }
            var graph=NativeSdkReferenceGraph.Build(capture,registry,ids,Decode);
            if(hz==119 && pattern=="phase")
            {
                VerifyWorkloadLaneSnapshotReader(registry,ids,Decode);
                VerifyWorkloadPathLaneSnapshotReader(Decode);
                VerifyJunctionStateAndRoleReaders();
                VerifyFastPathNextLaneReader(registry,ids);
                VerifyRegionTopologySelector();
            }
            var ports=graph.Inlets.Keys.Order(StringComparer.Ordinal).ToArray();
            var accepted=ports.ToDictionary(p=>p,_=>0,StringComparer.Ordinal);
            long second=Ticks.FromMilliSeconds(1000).Value,now=0;
            var windows=new JArray(); var random=new Random(487+hz);
            bool restored=false;
            // Current captured fixture: longest path < 40 simulated seconds;
            // 120s is a reject boundary, not a dwell or automatic extension.
            const int MaxSimulationSeconds=120,TotalPerInlet=4;
            for(int index=0;now<second*MaxSimulationSeconds && (accepted.Values.Any(n=>n<TotalPerInlet)||graph.Inventory>0);index++)
            {
                long delta=second/hz+random.Next(-17,18); if(index%101==33) delta*=3;
                int speed=pattern=="upgrade" && now>=second*4?2:1;
                bool blocked=pattern=="blocked" && now>=second && now<second*5;
                graph.SetSpeed(speed); graph.Update(now,delta,blocked);
                var offers=new JArray();
                if(!(pattern=="starved" && now>=second && now<second*3)) foreach(string port in ports)
                {
                    if(accepted[port]>=TotalPerInlet) continue;
                    string[] shapes={"CrRgSbWy","CrRg----","CrRgSbWyCuCy","CrRgSbWy:Cu------"};
                    string shape=shapes[pattern=="mixed"?accepted[port]%shapes.Length:0];
                    long residual=index%3==0?delta/2:index%3==1?delta:0;
                    offers.Add(new JObject{["port"]=port,["shape"]=shape,["residual"]=residual});
                    if(graph.Offer(port,Decode(shape),residual,delta)) accepted[port]++;
                }
                bool restore=pattern=="restore" && !restored && now>=second && graph.Inventory>0;
                if(restore) {
                    var saved=graph.Snapshot();string digest=graph.StateDigest();
                    graph=NativeSdkReferenceGraph.Build(capture,registry,ids,Decode,JObject.Parse(saved.ToString()));
                    Require(digest==graph.StateDigest(),"SDK constructor/cache lifecycle restore");restored=true;
                }
                windows.Add(new JObject{["start"]=now,["delta"]=delta,["speed"]=speed,["blocked"]=blocked,["restore"]=restore,["offers"]=offers});
                now+=delta;
            }
            Require(accepted.Values.All(n=>n==TotalPerInlet) && graph.Inventory==0 && graph.Delivered==ports.Length*TotalPerInlet,
                "captured SDK nonzero complete coverage: "+name+" seconds="+now/(double)second+" state="+graph.Snapshot().ToString(Newtonsoft.Json.Formatting.None));
            Require(pattern!="restore" || restored,"captured SDK nonempty restore exercised");
            var spec=new JObject{["version"]=1,["name"]=name,["initialState"]="empty-sdk",["capture"]=capture.DeepClone(),["windows"]=windows};
            string specPath = Path.Combine(directory, name + ".spec.json");
            File.WriteAllText(specPath, spec.ToString());
            var result = NativeSdkReplayReport.Run(specPath, auditedAssemblies,
                input => NativeSdkReferenceExperiment.Run(input, registry, ids, Decode));
            Require((long)result["finalState"]["accepted"]==ports.Length*TotalPerInlet,"independent replay coverage");
            File.WriteAllText(Path.Combine(directory,name+".dotnet.json"),result.ToString());
            reports.Add(new JObject{["name"]=name,["windows"]=windows.Count,["outputs"]=graph.Delivered,["owners"]=graph.OwnerCount,["lanes"]=graph.LaneCount,
                ["simulatedSeconds"]=now/(double)second,["milliseconds"]=result["updateOfferMilliseconds"].DeepClone()});
            Console.WriteLine($"PASS captured SDK {name}: {windows.Count} windows, {graph.Delivered} outputs");
        }
        File.WriteAllText(Path.Combine(directory,"summary.json"),reports.ToString());
    }

    private static void VerifyWorkloadLaneSnapshotReader(IShapeRegistry registry,IShapeIdManager ids,Func<string,ShapeItem> decode)
    {
        var lanes=NativeSdkReferenceGraph.CreateWorkloadTestLanes(registry,ids);
        Require(lanes.Length==3,"actual SDK rotator exposes three workload lanes");
        string expectedShape="CrRgSbWy";
        long[] progress={431,547,613};
        for(int i=0;i<lanes.Length;i++)
        {
            var (role,lane)=lanes[i];
            FieldInfo stateField=lane.GetType().GetField("State",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
            Require(stateField?.GetValue(lane) is BeltLaneState,"actual SDK lane State is BeltLaneState: "+role);
            var state=(BeltLaneState)stateField.GetValue(lane);
            state.Item=decode(expectedShape);
            state.Progress_S=new Steps(progress[i]);
            if(lane is BeltLane belt)
            {
                FieldInfo cache=typeof(BeltLane).GetField("_MaxStep_S",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
                Require(cache!=null,"actual SDK BeltLane has audited cache field");
                cache.SetValue(belt,new Steps(907));
            }
            PlatformWorkloadLaneSnapshot snapshot=PlatformWorkloadLaneSnapshotReader.Capture(
                lane,item=>((ShapeItem)item).Definition.Hash);
            Require(snapshot.Shape==expectedShape && snapshot.ProgressRaw==progress[i],"actual SDK workload shape/progress: "+role);
            if(lane is DelayBeltLane)
            {
                Require(snapshot.RateRaw==null && snapshot.DelayRaw>0 && snapshot.MaxStepCacheRaw==null,
                    "actual SDK delay workload rate/duration/cache semantics");
            }
            else
            {
                Require(snapshot.RateRaw>0 && snapshot.DelayRaw==null && snapshot.MaxStepCacheRaw==907,
                    "actual SDK belt workload rate/cache semantics: "+role);
            }
        }
        Console.WriteLine("PASS actual SDK workload lane reader: 2 BeltLane + 1 DelayBeltLane, shape/progress/rate/delay/cache");
    }

    private static void VerifyFastPathNextLaneReader(IShapeRegistry registry,IShapeIdManager ids)
    {
        var lanes=NativeSdkReferenceGraph.CreateWorkloadTestLanes(registry,ids);
        IItemLane input=lanes.Single(lane=>lane.Role=="input").Lane;
        IItemLane fast=NativeSdkReferenceGraph.CreateFastPathNextLaneProbe(registry,ids,(IItemReceiver)input);
        Require(fast.GetType().FullName=="Game.Core.Belts.BeltPath.FastBeltPathLane","actual fast path type identity");
        Require(PlatformWorkloadRegionNextLaneReader.TryRead(fast,out IItemReceiver receiver,out string error),"actual fast path audited NextLane getter: "+error);
        Require(ReferenceEquals(receiver,input),"actual fast path NextLane returns the configured native receiver");
        Console.WriteLine("PASS actual SDK FastBeltPathLane NextLane reader: exact audited getter resolves configured receiver");
    }

    private static void VerifyWorkloadPathLaneSnapshotReader(Func<string,ShapeItem> decode)
    {
        var speed=new BeltSpeed();
        var rate=(StepRate)Activator.CreateInstance(typeof(StepRate),BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new object[]{37800},null);
        speed.StepsPerTick=rate;
        var state=(BeltPathLaneState)Activator.CreateInstance(typeof(BeltPathLaneState),BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new object[]{3},null);
        state.Slots[0].Progress_S=new Steps(17);
        state.Slots[1].Item=decode("CrRgSbWy");state.Slots[1].Progress_S=new Steps(313);
        state.Slots[2].Progress_S=new Steps(-9);
        var lane=(BeltPathLane)Activator.CreateInstance(typeof(BeltPathLane),BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new object[]{speed,state,new WorkloadPathSink()},null);
        state.HasBeenModifiedExternally=true;
        typeof(BeltPathLane).GetField("_MaxStep_S",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).SetValue(lane,new Steps(701));
        typeof(BeltPathLane).GetField("_CanMoveUnsafe",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).SetValue(lane,true);
        PlatformWorkloadLaneSnapshot snapshot=PlatformWorkloadLaneSnapshotReader.Capture(lane,item=>((ShapeItem)item).Definition.Hash);
        Require(!typeof(BeltSlotState).IsValueType,"actual SDK path slot objects preserve reference identity when retained by replay delegates");
        Require(snapshot.PathCapacity==3 && snapshot.Slots.Count==3 && snapshot.Slots[0].ProgressRaw==17 &&
            snapshot.Slots[1].Shape=="CrRgSbWy" && snapshot.Slots[1].ProgressRaw==313 && snapshot.Slots[2].ProgressRaw==-9,
            "actual SDK path raw physical slots preserve empty-slot progress and shape");
        Require(snapshot.RateRaw==37800 && snapshot.PathLengthRaw==lane.Length_S.Value && snapshot.PathSlotLengthRaw==lane.SlotLength_S.Value &&
            snapshot.MaxStepCacheRaw==701 && snapshot.PathCanMoveUnsafe==true && snapshot.PathHasBeenModifiedExternally==true,
            "actual SDK path rate/geometry/raw cache/flags reader: rate="+snapshot.RateRaw+" length="+snapshot.PathLengthRaw+" expectedLength="+lane.Length_S.Value+
            " slot="+snapshot.PathSlotLengthRaw+" expectedSlot="+lane.SlotLength_S.Value+" cache="+snapshot.MaxStepCacheRaw+
            " move="+snapshot.PathCanMoveUnsafe+" modified="+snapshot.PathHasBeenModifiedExternally);
        Console.WriteLine("PASS actual SDK workload BeltPathLane reader: slots, shape/progress, rate, geometry, raw cache, CanMoveUnsafe, external-modified flag");
    }

    private static void VerifyJunctionStateAndRoleReaders()
    {
        object NewInstance(Type type,params object[] args) => Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,args,null);
        Type nestedConfig(string name)=>typeof(NativeSdkWorkloadRegionGraph).GetNestedType(name,BindingFlags.NonPublic);
        var splitState=NewInstance(typeof(PrioritySplitterSimulationState));
        FieldInfo priorityField=typeof(PrioritySplitterSimulationState).GetField("PrioritizedIndex",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
        Require(priorityField?.FieldType==typeof(byte),"actual SDK splitter arbitration state field metadata");
        priorityField.SetValue(splitState,(byte)1);
        FieldInfo outputStates=typeof(SplitterSimulationState).GetField("OutputLaneStates",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
        Array splitLaneStates=Array.CreateInstance(typeof(BeltLaneState),2);
        splitLaneStates.SetValue(NewInstance(typeof(BeltLaneState)),0); splitLaneStates.SetValue(NewInstance(typeof(BeltLaneState)),1);
        outputStates.SetValue(splitState,splitLaneStates);
        object splitConfig=NewInstance(nestedConfig("SplitConfig"));
        Type genericSplitterType=typeof(SplitterSimulation<>).MakeGenericType(typeof(PrioritySplitterSimulationState));
        Type splitSimulationType=typeof(RotatorSimulation).Assembly.GetTypes().SingleOrDefault(type=>type.FullName=="Splitter1To2Simulation");
        Require(splitSimulationType!=null && genericSplitterType.IsAssignableFrom(splitSimulationType),"actual SDK Splitter1To2Simulation concrete type and generic base");
        ConstructorInfo concreteConstructor=splitSimulationType.GetConstructors(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)
            .SingleOrDefault(ctor=>ctor.GetParameters().Length==2 && ctor.GetParameters()[0].ParameterType==typeof(PrioritySplitterSimulationState) &&
                ctor.GetParameters()[1].ParameterType.IsInstanceOfType(splitConfig));
        Require(concreteConstructor!=null,"actual SDK Splitter1To2Simulation state/config constructor");
        object splitter=concreteConstructor.Invoke(new[]{splitState,splitConfig});
        var splitterSimulation=(SplitterSimulation<PrioritySplitterSimulationState>)splitter;
        MethodInfo actualUpdate=splitSimulationType.GetMethods(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)
            .Single(method=>method.Name=="Update" && method.GetParameters().Length==2 && method.GetParameters()[0].ParameterType==typeof(Ticks) && method.GetParameters()[1].ParameterType==typeof(Ticks));
        Require(actualUpdate.DeclaringType==genericSplitterType,"actual SDK Splitter1To2Simulation inherits the audited generic Update implementation");
        FieldInfo splitStateField=FindField(splitter.GetType(),"State");
        Require(splitStateField?.FieldType==typeof(PrioritySplitterSimulationState) &&
            splitStateField.FieldType.Module.ModuleVersionId.ToString("D")=="bf489bf4-be05-445d-812a-5dae97f7b832",
            "actual SDK splitter State field type and content MVID");
        Require(PlatformWorkloadJunctionStateReader.TryRead(splitter,"Splitter1To2Simulation",out PlatformWorkloadJunctionState splitSnapshot,out string splitError),"actual SDK splitter junction reader: "+splitError);
        Require(splitSnapshot.Priority==1 && splitSnapshot.Current==null && splitSnapshot.Preferred==null,"actual SDK splitter PrioritizedIndex captured exactly");
        Require(PlatformWorkloadRegionTopologySelector.TryReadJunctionLaneRoles(splitter,"Splitter1To2Simulation",out PlatformWorkloadJunctionLaneRoles splitRoles,out string splitRolesError),"actual SDK splitter lane-role reader: "+splitRolesError);
        Require(splitRoles.Inputs.Length==1 && splitRoles.Outputs.Length==2 && ReferenceEquals(splitRoles.Inputs[0],splitterSimulation.GetItemReceiver(0)) &&
            ReferenceEquals(splitRoles.Outputs[0],splitterSimulation.GetItemProvider(0)) && ReferenceEquals(splitRoles.Outputs[1],splitterSimulation.GetItemProvider(1)),
            "actual SDK splitter input/output role references and port order");
        FieldInfo distributorField=FindField(splitter.GetType(),"ItemDistributor");
        Require(distributorField?.FieldType==typeof(SplittingItemDistributor),"actual SDK splitter distributor field metadata");
        var splitterDistributor=(SplittingItemDistributor)distributorField.GetValue(splitter);
        FieldInfo behaviourField=typeof(SplittingItemDistributor).GetField("DistributionBehaviour",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
        object actualBehaviourValue=behaviourField?.GetValue(splitterDistributor);
        Require(behaviourField?.FieldType==typeof(IItemDistributionBehaviour) && actualBehaviourValue is RoundRobinDistributionBehaviour,
            "actual SDK splitter constructor creates the audited round-robin distributor");
        var actualBehaviour=(RoundRobinDistributionBehaviour)actualBehaviourValue;
        FieldInfo behaviourState=typeof(RoundRobinDistributionBehaviour).GetField("State",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
        Require(behaviourState?.FieldType==typeof(IPriorityDistributionBehaviourState) && ReferenceEquals(behaviourState.GetValue(actualBehaviour),splitState),
            "actual SDK splitter distribution behaviour references the same PrioritySplitterSimulationState");
        Require(PlatformWorkloadRegionTopologySelector.TryReadSplitterNextLanes(splitterDistributor,out IItemReceiver[] nextLanes,out string nextLanesError),"actual SDK splitter distributor NextLanes reader: "+nextLanesError);
        Require(nextLanes.Length==2 && ReferenceEquals(nextLanes[0],splitRoles.Outputs[0]) && ReferenceEquals(nextLanes[1],splitRoles.Outputs[1]),
            "actual SDK splitter distributor targets match physical output references");

        var mergeState=NewInstance(typeof(MergerSimulationState));
        FieldInfo currentField=typeof(MergerSimulationState).GetField("CurrentInputIndex",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
        FieldInfo preferredField=typeof(MergerSimulationState).GetField("PreferredInputIndex",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
        Require(currentField?.FieldType==typeof(short) && preferredField?.FieldType==typeof(byte),"actual SDK merger arbitration state field metadata");
        currentField.SetValue(mergeState,(short)1); preferredField.SetValue(mergeState,(byte)0);
        Array mergeLaneStates=Array.CreateInstance(typeof(BeltLaneState),2);
        mergeLaneStates.SetValue(NewInstance(typeof(BeltLaneState)),0); mergeLaneStates.SetValue(NewInstance(typeof(BeltLaneState)),1);
        mergeState.GetType().GetField("InputLaneStates",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).SetValue(mergeState,mergeLaneStates);
        object merger=NewInstance(typeof(MergerSimulation),mergeState,NewInstance(nestedConfig("MergeConfig")));
        var mergerSimulation=(MergerSimulation)merger;
        FieldInfo mergeStateField=FindField(merger.GetType(),"State");
        Require(mergeStateField?.FieldType==typeof(MergerSimulationState) &&
            mergeStateField.FieldType.Module.ModuleVersionId.ToString("D")=="bf489bf4-be05-445d-812a-5dae97f7b832",
            "actual SDK merger State field type and content MVID");
        Require(PlatformWorkloadJunctionStateReader.TryRead(merger,"MergerSimulation",out PlatformWorkloadJunctionState mergeSnapshot,out string mergeError),"actual SDK merger junction reader: "+mergeError);
        Require(mergeSnapshot.Priority==null && mergeSnapshot.Current==1 && mergeSnapshot.Preferred==0,"actual SDK merger CurrentInputIndex and PreferredInputIndex captured exactly");
        Require(PlatformWorkloadRegionTopologySelector.TryReadJunctionLaneRoles(merger,"MergerSimulation",out PlatformWorkloadJunctionLaneRoles mergeRoles,out string mergeRolesError),"actual SDK merger lane-role reader: "+mergeRolesError);
        Require(mergeRoles.Inputs.Length==2 && mergeRoles.Outputs.Length==1 && ReferenceEquals(mergeRoles.Inputs[0],mergerSimulation.GetItemReceiver(0)) &&
            ReferenceEquals(mergeRoles.Inputs[1],mergerSimulation.GetItemReceiver(1)) && ReferenceEquals(mergeRoles.Outputs[0],mergerSimulation.GetItemProvider(0)),
            "actual SDK merger input/output role references and port order");

        object owner=new object();
        var aliases=new[]{new PlatformWorkloadRegionLaneOwner{Simulation=owner,BuildingId=1},new PlatformWorkloadRegionLaneOwner{Simulation=owner,BuildingId=2}};
        Require(PlatformWorkloadRegionTopologySelector.HasOnePhysicalSimulationOwner(aliases),"path aliases sharing one SDK simulation collapse to one physical owner");
        aliases[1].Simulation=new object();
        Require(!PlatformWorkloadRegionTopologySelector.HasOnePhysicalSimulationOwner(aliases),"distinct direct lane simulation owners remain ambiguous");
        var fastProvider=new PlatformWorkloadRegionLaneCandidate{LaneType="FastBeltPathLane"};
        fastProvider.Owners.Add(new PlatformWorkloadRegionLaneOwner{Simulation=new object(),BuildingId=9});
        Require(!PlatformWorkloadRegionTopologySelector.HasSupportedDirectProvider(fastProvider,name=>name is "BeltLane" or "BeltPathLane" or "DelayBeltLane"),"direct Fast input provider is rejected");
        object inputTarget=new object();
        Require(!PlatformWorkloadRegionTopologySelector.TryValidateInputSource(inputTarget,Array.Empty<PlatformWorkloadRegionLaneCandidate>(),_=>false,_=>true,out _),"omitted input source is rejected");
        fastProvider.NextReceiver=inputTarget;
        Require(!PlatformWorkloadRegionTopologySelector.TryValidateInputSource(inputTarget,new[]{fastProvider},_=>false,name=>name is "BeltLane" or "BeltPathLane" or "DelayBeltLane",out _),"direct Fast input edge is rejected by region validation");
        var selectedProvider=new PlatformWorkloadRegionLaneCandidate{Lane=new object(),LaneType="BeltPathLane",NextReceiver=inputTarget};
        Require(PlatformWorkloadRegionTopologySelector.TryValidateInputSource(inputTarget,new[]{selectedProvider},_=>true,_=>true,out _),"selected internal input edge is retained");
        Console.WriteLine("PASS actual SDK Splitter1To2Simulation: concrete constructor/base/effective Update="+actualUpdate.DeclaringType.FullName+"; splitter/merger State MVID, arbitration, lane roles, distributor NextLanes; owner alias/direct-input rejection");
    }

    private static FieldInfo FindField(Type type,string name)
    {
        for(Type cursor=type;cursor!=null;cursor=cursor.BaseType) {
            FieldInfo field=cursor.GetField(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly);
            if(field!=null)return field;
        }
        return null;
    }

    private sealed class WorkloadPathSink : IItemReceiver
    {
        public Steps MaxStep_S => new Steps(0);
        public bool CanAcceptItem(IBeltItem item) => false;
        public void HandOverItem(IBeltItem item,Ticks residual) => throw new InvalidOperationException("fixture sink must not receive");
    }

    private static void VerifyRegionTopologySelector()
    {
        PlatformWorkloadRegionLaneCandidate[] Build(out object owner,out object input,out object processing,out object output,out object provider,out object successor,out object fast)
        {
            owner=new object();input=new object();processing=new object();output=new object();provider=new object();successor=new object();fast=new object();
            object sourceOwner=new object(),successorOwner=new object(),unrelatedOwnerA=new object(),unrelatedOwnerB=new object();
            PlatformWorkloadRegionLaneCandidate Candidate(object lane,string type,object next,object actualOwner,int building,string[] paths)
            {
                var candidate=new PlatformWorkloadRegionLaneCandidate{Lane=lane,LaneType=type,NextReceiver=next,NextReceiverReadComplete=true};
                candidate.Owners.Add(new PlatformWorkloadRegionLaneOwner{Simulation=actualOwner,BuildingId=building,MemberPaths=paths});return candidate;
            }
            var candidates=new List<PlatformWorkloadRegionLaneCandidate>
            {
                Candidate(input,"BeltLane",null,owner,100,new[]{"RotatorSimulation::InputLane"}),
                Candidate(processing,"DelayBeltLane",output,owner,100,new[]{"RotatorSimulation::ProcessingLane"}),
                Candidate(output,"BeltLane",successor,owner,100,new[]{"RotatorSimulation::OutputLane"}),
                Candidate(provider,"BeltLane",input,sourceOwner,200,new[]{"BeltLane"}),
                Candidate(successor,"BeltLane",null,successorOwner,300,new[]{"BeltLane"}),
                Candidate(fast,"FastBeltPathLane",new object(),unrelatedOwnerA,400,new[]{"FastLane"}),
            };
            candidates[5].Owners.Add(new PlatformWorkloadRegionLaneOwner{Simulation=unrelatedOwnerB,BuildingId=401,MemberPaths=new[]{"FastLaneAlias"}});
            return candidates.ToArray();
        }
        bool Select(PlatformWorkloadRegionLaneCandidate[] lanes,object owner,out PlatformWorkloadRegionSelection selection,out string error,bool complete=true)
        {
            var refs=new HashSet<object>(lanes.Select(lane=>lane.Lane),new SelectorReferenceComparer());
            return PlatformWorkloadRegionTopologySelector.TrySelect(lanes,complete,100,owner,
                type=>type!="FastBeltPathLane" && type!="UnknownLane",refs.Contains,
                receiver=>false,receiver=>0,
                out selection,out error);
        }
        var baseline=Build(out object owner,out object input,out object processing,out object output,out object provider,out object successor,out object fast);
        Require(Select(baseline,owner,out _,out _),"irrelevant Fast lane and unrelated alias do not block region");

        var directFastInput=Build(out owner,out input,out processing,out output,out provider,out successor,out fast).ToList();
        directFastInput.Add(new PlatformWorkloadRegionLaneCandidate{Lane=fast,LaneType="FastBeltPathLane",NextReceiver=input,NextReceiverReadComplete=true,Owners={new PlatformWorkloadRegionLaneOwner{Simulation=new object(),BuildingId=500}}});
        Require(!Select(directFastInput.ToArray(),owner,out _,out _),"direct Fast input provider rejects region");

        var directFastOutput=Build(out owner,out input,out processing,out output,out provider,out successor,out fast);
        directFastOutput.Single(lane=>ReferenceEquals(lane.Lane,output)).NextReceiver=fast;
        directFastOutput=directFastOutput.Append(new PlatformWorkloadRegionLaneCandidate{Lane=fast,LaneType="FastBeltPathLane",NextReceiverReadComplete=true,Owners={new PlatformWorkloadRegionLaneOwner{Simulation=new object(),BuildingId=501}}}).ToArray();
        Require(!Select(directFastOutput,owner,out _,out _),"direct Fast output successor rejects region");

        var incomplete=Build(out owner,out input,out processing,out output,out provider,out successor,out fast);
        Require(!Select(incomplete,owner,out _,out _,complete:false),"incomplete island enumeration rejects region");
        var ambiguous=Build(out owner,out input,out processing,out output,out provider,out successor,out fast);
        ambiguous.Single(lane=>ReferenceEquals(lane.Lane,provider)).Owners.Add(new PlatformWorkloadRegionLaneOwner{Simulation=new object(),BuildingId=201});
        Require(!Select(ambiguous,owner,out _,out _),"multiple actual input provider owners reject region");
        var noInput=Build(out owner,out input,out processing,out output,out provider,out successor,out fast).Where(lane=>!ReferenceEquals(lane.Lane,provider)).ToArray();
        Require(!Select(noInput,owner,out _,out _),"missing input provider rejects region");
        var noOutput=Build(out owner,out input,out processing,out output,out provider,out successor,out fast);
        noOutput.Single(lane=>ReferenceEquals(lane.Lane,output)).NextReceiver=null;
        Require(!Select(noOutput,owner,out _,out _),"missing output successor rejects region");
        var unreadable=Build(out owner,out input,out processing,out output,out provider,out successor,out fast);
        unreadable.Single(lane=>ReferenceEquals(lane.Lane,fast)).NextReceiverReadComplete=false;
        Require(!Select(unreadable,owner,out _,out _),"unreadable Fast adjacency rejects region");
        Console.WriteLine("PASS workload-region selector synthetic topology: scoped aliases, direct Fast rejects, incomplete/ambiguous/missing-boundary rejects");
    }

    private sealed class SelectorReferenceComparer : IEqualityComparer<object>
    {
        public new bool Equals(object left,object right)=>ReferenceEquals(left,right);
        public int GetHashCode(object value)=>System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);
    }
}
