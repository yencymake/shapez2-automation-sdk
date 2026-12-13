using System.Reflection;
using Core.Logging;
using Newtonsoft.Json.Linq;

internal static partial class Program
{
    private static int Main(string[] args)
    {
        try {
            if (args.FirstOrDefault() == "collect") return LoggedProcess.Collect(args.Skip(1).ToArray());
            if (args.FirstOrDefault() == "live-probe-file-child") return LiveProbeFileFixtures.ReadInputChild(args.Skip(1).ToArray());
            if (args.FirstOrDefault() == "live-probe-file-fixtures") return LiveProbeFileFixtures.Verify(new DirectoryInfo(Directory.GetCurrentDirectory()));
            if (args.FirstOrDefault() == "typed-failure-fixtures" && args.Length == 3) {
                Directory.CreateDirectory(args[1]);
                using var failureWorld = new OfflineBuildingWorld(args[1]);
                using var failureBridge = new NativeBridgeHost(failureWorld, Path.Combine(args[1], "bridge"), args[2], beginAcceptanceScope: false);
                NativeFailureContractScenario.Verify(failureWorld, args[1], args[2]);
                return 0;
            }
            if (args.FirstOrDefault() == "medium-io-fixtures" && args.Length == 3) {
                Directory.CreateDirectory(args[1]);
                using var mediumWorld = new OfflineBuildingWorld(args[1]);
                using var mediumBridge = new NativeBridgeHost(mediumWorld, Path.Combine(args[1], "bridge"), args[2], beginAcceptanceScope: false);
                NativeMediumIoBindingScenario.Verify(mediumBridge, mediumWorld, args[1]);
                return 0;
            }
            if (args.FirstOrDefault() == "feature-service-fixtures" && args.Length == 3)
                return FeatureServiceContractFixtures.Verify(args[1], args[2]);
            if (args.FirstOrDefault() == "followup-definition-fixtures" && args.Length == 3) {
                Directory.CreateDirectory(args[1]);
                using var definitionWorld = new OfflineBuildingWorld(args[1]);
                using var definitionBridge = new NativeBridgeHost(definitionWorld, Path.Combine(args[1], "bridge"), args[2], beginAcceptanceScope: false);
                JObject definitionProof = FollowupDefinitionFixtures.Verify(definitionBridge, definitionWorld);
                File.WriteAllText(Path.Combine(args[1], "followup-definition-proof.json"), definitionProof.ToString());
                Console.WriteLine("PASS native definition lookup: " + ((JArray)definitionProof["checks"]).Count + " assertions");
                return 0;
            }
            if (args.FirstOrDefault() == "followup-response-fixtures" && args.Length == 3)
                return FollowupIoResponseFixtures.Verify(args[1], args[2]);
            if (args.FirstOrDefault() == "followup-probe") return FollowupLiveProbe.Run(args.Skip(1).ToArray());
            if (args.FirstOrDefault() == "followups-preflight" && args.Length is 3 or 4) {
                FollowupSessionAcceptance.Preflight(Directory.GetCurrentDirectory(), args[1], args[2], args.Length == 4 ? args[3] : null);
                Console.WriteLine("PASS follow-up live argument/artifact preflight; no game launched");
                return 0;
            }
            if (args.FirstOrDefault() == "followups-live" && args.Length is 3 or 4)
                return LiveAcceptanceScope.Run(args[1], args[2], null, followupsOnly: true, externalProbeProject: args.Length == 4 ? args[3] : null);
            if (args.FirstOrDefault() == "fixture-boundary" && args.Length == 4) {
                FixtureExtensionBoundary.VerifyAssemblies(args[2], args[3]);
                using var boundaryWorld = new OfflineBuildingWorld(args[1]);
                FixtureExtensionBoundary.VerifyDefaultGate(boundaryWorld, args[1], args[2]);
                return 0;
            }
            if (args.FirstOrDefault() == "wait-marker" && args.Length == 3) return ManualBlueprintReference.WaitMarker(args[1], int.Parse(args[2]));
            if (args.Contains("--game-pid") && args.Contains("--session-run-dir")) return SessionClientLiveProbe.Run(args);
            if (args.Contains("--game-pid")) return Environment.GetEnvironmentVariable("SPZ2_BUILDING_ACCEPTANCE_USABILITY") == "1" ? UsabilityLiveProbe.Run(args) : Environment.GetEnvironmentVariable("SPZ2_BUILDING_ACCEPTANCE_BATCH") == "1" ? BatchLiveProbe.Run(args) : LiveAcceptanceProbe.Run(args);
            if (args.FirstOrDefault() == "usability-live" && args.Length == 3) return LiveAcceptanceScope.Run(args[1], args[2], null, usabilityOnly: true);
            if (args.FirstOrDefault() == "usability-live-reference" && args.Length == 4) return LiveAcceptanceScope.Run(args[1], args[2], null, usabilityOnly: true, uiReference: args[3]);
            if (args.FirstOrDefault() == "batch-live" && args.Length == 3) return LiveAcceptanceScope.Run(args[1], args[2], null, batchOnly: true);
            if (args.FirstOrDefault() == "live" && args.Length == 4) return LiveAcceptanceScope.Run(args[1], args[2], args[3]);
            if (args.FirstOrDefault() == "diagnose" && args.Length == 4) return LiveAcceptanceScope.Run(args[1], args[2], args[3], diagnosisOnly: true);
            if (args.Length != 3 || args[0] != "offline") throw new ArgumentException("offline ABSOLUTE_OUTPUT_DIRECTORY BRIDGE_DLL");
            Directory.CreateDirectory(args[1]);
            using var world = new OfflineBuildingWorld(args[1]);
            using var bridge = new NativeBridgeHost(world, Path.Combine(args[1], "bridge"), args[2]);
            NativeFailureContractScenario.Verify(world, args[1], args[2]);
            BatchInputScenario.Verify(bridge.Assembly, args[1]);
            NativeFixtureBlueprintScenario.Verify(bridge, world, args[1]);
            NativeItemIoBindingScenario.Verify(bridge, world, args[1]);
            NativeMediumIoBindingScenario.Verify(bridge, world, args[1]);
            var portFlowObservation = NativePortFlowObservationScenario.Verify(bridge, world, args[1]);
            File.WriteAllText(Path.Combine(args[1], "port-flow-observation-proof.json"), portFlowObservation.ToString());
            Console.WriteLine("PASS native port-flow observation: " + ((JArray)portFlowObservation["checks"]).Count + " assertions");
            var proof = MapTransactionScenario.Run(bridge.Send, world.SettleSource, (uint)OfflineBuildingWorld.Number(world.FirstIsland.Id), (uint)OfflineBuildingWorld.Number(world.SecondIsland.Id), world.SourceDefinition.Id.ToString(), world.ReplacementDefinition.Id.ToString());
            if (world.Model.BuildingCount != 0) throw new InvalidOperationException("fixture layout not restored");
            proof["host"] = "dotnet-raw-native-dlls"; proof["bridgeAssembly"] = Path.GetFullPath(args[2]);
            proof["engineSynchronization"] = "explicit-no-pending-jobs-host-boundary";
            File.WriteAllText(Path.Combine(args[1], "map-proof.json"), proof.ToString());
            Console.WriteLine("PASS real bridge/native map/state/undo: " + ((JArray)proof["checks"]).Count + " assertions");
            if (bridge.Assembly.GetType("Shapez2AutomationBridge.NativeGeneratorQuotaHooks") != null) {
            var quota = QuotaFixtureScenario.Run(bridge.Send, world.SettleSource, world.SettleSource, (uint)OfflineBuildingWorld.Number(world.FirstIsland.Id), world.SourceDefinition.Id.ToString(), world.FluidDefinition.Id.ToString());
            quota["host"] = "dotnet-raw-native-dlls";
            File.WriteAllText(Path.Combine(args[1], "quota-proof.json"), quota.ToString());
            Console.WriteLine("PASS real native quota detours/lifecycle: " + ((JArray)quota["checks"]).Count + " assertions");
            }
            BatchInputScenario.VerifyProjection(bridge, world, args[1]);
            var usability = UsabilityScenario.Run(bridge.Send, (uint)OfflineBuildingWorld.Number(world.FirstIsland.Id), (uint)OfflineBuildingWorld.Number(world.SecondIsland.Id), world.SourceDefinition.Id.ToString());
            File.WriteAllText(Path.Combine(args[1], "usability-proof.json"), usability.ToString());
            Console.WriteLine("PASS native usability: " + ((JArray)usability["checks"]).Count + " assertions");
            bridge.EndAcceptance();
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}

public class QuietProxy : DispatchProxy
{
    protected override object Invoke(MethodInfo method, object[] args)
    {
        if (method.ReturnType == typeof(void) || !method.ReturnType.IsValueType) return null;
        throw new InvalidOperationException("unimplemented fixture service: " + method);
    }
}
