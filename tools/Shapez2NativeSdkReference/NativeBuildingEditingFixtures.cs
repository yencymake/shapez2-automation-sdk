using System.Reflection;
using Game.Core.Simulation;
using Game.Content.Features.Fluids;
using Newtonsoft.Json.Linq;

internal static class NativeBuildingEditingFixtures
{
    internal static JObject Verify(Func<string, ShapeItem> decode, IReadOnlyList<IShapeColor> colors)
    {
        int assertions = 0;
        void Require(bool condition, string message) { assertions++; if (!condition) throw new InvalidOperationException("building-edit-fixture:" + message); }
        void Reject(Action action, string message) {
            bool rejected = false;
            try { action(); } catch (ArgumentException) { rejected = true; } catch (OverflowException) { rejected = true; }
            Require(rejected, message);
        }
        var context = new NativeBuildingConfigurationEditor.Context { ResolveShape = decode, Colors = colors, RandomGoalLineCount = 3 };
        var cases = new (IBuildingConfiguration Configuration, string Property, string Value)[] {
            (new ItemProducerConfiguration(), "shapeCode", "CrRgSbWy"),
            (new FluidProducerConfiguration(new Flow()), "fluidColor", "r"),
            (new LabelConfiguration(), "text", "  测试\nlabel=2  "),
            (new ButtonConfiguration(), "toggleState", "true"),
            (new ConstantSignalConfiguration(), "signal", "color-r"),
            (new LogicGateCompareConfiguration(), "comparison", "NotEqual"),
            (new GlobalSignalReceiverConfiguration(), "randomGoalIndex", "2")
        };
        foreach (var test in cases) {
            string before = NativeBuildingConfigurationEditor.Read(test.Configuration, context);
            var setter = NativeBuildingConfigurationEditor.Prepare(test.Configuration, test.Property, test.Value, context);
            Require(before == NativeBuildingConfigurationEditor.Read(test.Configuration, context), "dry-run mutated " + test.Property);
            setter();
            Require(test.Value == NativeBuildingConfigurationEditor.Read(test.Configuration, context), "roundtrip " + test.Property);
            var snapshot = NativeBuildingConfigurationEditor.Snapshot(test.Configuration, context);
            Require((bool)snapshot["supported"]! && (string)snapshot["properties"]![0]!["name"]! == test.Property, "snapshot " + test.Property);
            Reject(() => NativeBuildingConfigurationEditor.Prepare(test.Configuration, "unknown", "x", context), "unknown property rejected");
        }
        // Inventory concrete runtime configurations, including classes whose names
        // might not contain Configuration. New SDK configuration types fail the gate.
        var nativeTypes = new[] { typeof(ItemProducerConfiguration).Assembly, typeof(LabelConfiguration).Assembly }.Distinct()
            .SelectMany(a => a.GetTypes()).Where(t => !t.IsAbstract && !t.IsInterface && typeof(IBuildingConfiguration).IsAssignableFrom(t)).OrderBy(t => t.FullName).ToArray();
        Require(nativeTypes.SequenceEqual(NativeBuildingConfigurationEditor.ConfigurationTypes.OrderBy(t => t.FullName)), "native configuration coverage drift");
        var label = (LabelConfiguration)cases[2].Configuration;
        NativeBuildingConfigurationEditor.Prepare(label, "text", "", context)();
        Require(label.Text == "", "empty label retained");
        Reject(() => NativeBuildingConfigurationEditor.Prepare(label, "text", new string('a', 513), context), "label limit");
        Reject(() => NativeBuildingConfigurationEditor.Prepare(cases[1].Configuration, "fluidColor", "invalid", context), "unknown fluid rejected");
        Reject(() => NativeBuildingConfigurationEditor.Prepare(cases[3].Configuration, "toggleState", "1", context), "bool rejected");
        Reject(() => NativeBuildingConfigurationEditor.Prepare(cases[5].Configuration, "comparison", "0", context), "undefined enum rejected");
        Reject(() => NativeBuildingConfigurationEditor.Prepare(cases[6].Configuration, "randomGoalIndex", "3", context), "channel bounds");
        var constant = (ConstantSignalConfiguration)cases[4].Configuration;
        foreach (string value in new[] { "null", "conflict", "0", "-7", "2147483647", "CrRgSbWy", "color-g" }) {
            NativeBuildingConfigurationEditor.Prepare(constant, "signal", value, context)();
            Require(NativeBuildingConfigurationEditor.Read(constant, context) == value, "signal roundtrip " + value);
        }
        var sourceConfig = (ItemProducerConfiguration)cases[0].Configuration;
        NativeBuildingConfigurationEditor.Prepare(sourceConfig, "shapeCode", "", context)();
        Require(sourceConfig.ResourceItem == null, "empty native shape clears selection");
        Require(!(bool)NativeBuildingConfigurationEditor.Snapshot(null, context)["supported"]!, "unconfigurable building is explicit");
        Reject(() => NativeBuildingConfigurationEditor.Prepare(null, "anything", "x", context), "null config rejected");

        sourceConfig.ResourceItem = decode("CrRgSbWy");
        var nativeState = new ItemProducerSimulationState();
        var speed = new BeltSpeed { StepsPerTick = (StepRate)Activator.CreateInstance(typeof(StepRate), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new object[] { 37800 }, null)! };
        var source = new ItemProducerSimulation(sourceConfig, nativeState, speed);
        var sink = new ItemSink { Blocked = true };
        source.OutputLane.NextLane = sink;
        var quota = new NativeGeneratorQuota(7, false);
        Ticks delta = Ticks.FromMilliSeconds(100);
        for (int i = 0; i < 10; i++) quota.UpdateItem(source, sourceConfig, delta);
        Require(quota.Produced == 1 && sink.Count == 0, "blocked source counts only buffered new item");
        sink.Blocked = false;
        for (int i = 0; i < 100; i++) quota.UpdateItem(source, sourceConfig, delta);
        Require(quota.Produced == 7 && quota.Remaining == 0 && sink.Count == 7 && nativeState.OutputLaneState.Item == null, "exact item quota and buffered drain");
        for (int i = 0; i < 10; i++) quota.UpdateItem(source, sourceConfig, delta);
        Require(sink.Count == 7, "completed item quota cannot restart");
        source.Update(Ticks.Zero, delta);
        Require(nativeState.OutputLaneState.Item != null || sink.Count > 7, "native unlimited generation resumes without quota adapter");
        var zero = new NativeGeneratorQuota(0, false);
        var zeroState = new ItemProducerSimulationState();
        zero.UpdateItem(new ItemProducerSimulation(sourceConfig, zeroState, speed), sourceConfig, delta);
        Require(zeroState.OutputLaneState.Item == null && zero.Produced == 0, "zero item quota");
        var preexistingState = new ItemProducerSimulationState();
        var preexistingSource = new ItemProducerSimulation(sourceConfig, preexistingState, speed);
        var preexistingSink = new ItemSink { Blocked = true };
        preexistingSource.OutputLane.NextLane = preexistingSink;
        preexistingSource.OutputLane.SetItem(sourceConfig.ResourceItem, Steps.Zero);
        var noNewItems = new NativeGeneratorQuota(0, false);
        preexistingSink.Blocked = false;
        for (int i = 0; i < 100; i++) noNewItems.UpdateItem(preexistingSource, sourceConfig, delta);
        Require(preexistingSink.Count == 1 && noNewItems.Produced == 0, "preexisting buffer drains without counting or clearing");

        var fluidConfig = (FluidProducerConfiguration)cases[1].Configuration;
        var fluidSource = new FluidProducerSimulation(fluidConfig);
        var fluidSink = new FluidSink { Demand = 0 };
        fluidSource.Next = fluidSink;
        var fluidQuota = new NativeGeneratorQuota(23, true);
        fluidQuota.UpdateFluid(fluidSource, delta);
        Require(fluidQuota.Produced == 0, "blocked fluid consumes no quota");
        fluidSink.Demand = 7;
        for (int i = 0; i < 20; i++) fluidQuota.UpdateFluid(fluidSource, delta);
        Require(fluidQuota.Produced == 23 && fluidSink.Count == 23, "partial-demand exact fluid quota");
        NativeBuildingConfigurationEditor.Prepare(fluidConfig, "fluidColor", "g", context)();
        Require(ReferenceEquals(fluidSource.Fluid, fluidConfig.Fluid), "native simulation observes edited fluid configuration");
        Require(NativeGeneratorQuota.ParseQuantity("1.25", "liters", true) == FluidUnit.UnitsPerLiter * 5 / 4, "exact decimal liters");
        Require(NativeGeneratorQuota.ParseQuantity("0", "items", false) == 0, "zero quantity");
        foreach (var bad in new[] { ("-1", "items", false), ("1.5", "items", false), ("1", "liters", false), ("1", "items", true), ("0.000000000001", "liters", true), ("1.0000000000000000000000000001", "liters", true), ("9999999999999999999999999999", "liters", true) })
            Reject(() => NativeGeneratorQuota.ParseQuantity(bad.Item1, bad.Item2, bad.Item3), "invalid quota rejected");
        bool overrun = false;
        try { fluidQuota.Consume(1); } catch (InvalidOperationException) { overrun = true; }
        Require(overrun && fluidQuota.Produced == 23, "overrun rejected before state change");
        Console.WriteLine($"PASS building configuration and generator quota: {assertions} assertions; {nativeTypes.Length} native configuration types");
        return new JObject { ["assertions"] = assertions, ["nativeConfigurationTypes"] = new JArray(nativeTypes.Select(t => t.FullName)), ["layer"] = "offline-native-sdk", ["liveHooksExercised"] = false };
    }

    private sealed class Flow : IFluidFlow { public FluidRate UnitsPerTick => FluidRate.FromLitersPerSecond(1); }
    private sealed class ItemSink : IItemReceiver
    {
        internal bool Blocked;
        internal int Count;
        public Steps MaxStep_S => Blocked ? Steps.Zero : LaneConstants.ItemSpacing;
        public bool CanAcceptItem(IBeltItem item) => !Blocked;
        public void HandOverItem(IBeltItem item, Ticks remaining) { if (Blocked) throw new InvalidOperationException("blocked sink accepted item"); Count++; }
    }
    private sealed class FluidSink : IFluidReceiver
    {
        internal long Demand;
        internal long Count;
        public IFluid Fluid => null;
        public FluidPriority ConsumptionPriority => FluidPriority.Primary;
        public FluidUnit CurrentDemand(IFluid fluid, Ticks delta, out Ticks needed) { needed = delta; return new FluidUnit(Demand); }
        public void Give(IFluid fluid, FluidUnit amount, Ticks delta, out Ticks needed) { if (amount.Units < 0 || amount.Units > Demand) throw new InvalidOperationException("fluid demand exceeded"); needed = delta; Count += amount.Units; }
    }
}
