# Cross-Host Building Editing and Generator Quota Acceptance

Standard `verify` builds and validates both the default production bridge and the explicit fixture-extension test build (`-p:EnableFixtureExtensions=true`), enforcing binary metadata, capability visibility, and fail-closed boundaries. Historical quota proofs apply only to the isolated test extension and must never be cited as a capability of the default production bridge. Building replacements now use native default configurations (same-type replacement no longer inherits prior configuration, with undo restoration asserted). Live acceptance for ordinary fixtures goes through the native blueprint chain rather than legacy direct island-creation paths.

## Latest Acceptance Summary

Bounded building/quota fixture paired acceptance on the fixed test save has passed across both offline .NET native fixtures (`39` map checks, `25` quota/lifecycle checks) and live game Mono (`39` map checks, `25` quota/lifecycle checks), with the Runner recording `pairedComparisonAccepted=true` (exit code `0`) and restoring all `108` savegame files, the test-save profile, the installed bridge DLL, and acceptance staging directories.

| Host | Map Checks | Quota & Lifecycle | Outcome |
| --- | ---: | ---: | --- |
| Offline .NET native fixture | 39 | 25 | Passed |
| Live game Mono (fixed test save) | 39 | 25 | Paired comparison passed |

During Mono quota trace verification, natural frame dispatch observed `itemUpdateCallsObserved=1`, preserved armed/valid binding state, kept `produced=0` under zero quota, and disarmed cleanly once cleared. Hook witness counts covered item (`78`), fluid (`9`), public supply (`6`), internal supply (`7`), `Take` (`2`), and provider-interface/private supply (`23` each). This qualification covers only those bounded fixtures and audited native provider callsites; it does not grant blanket qualification for arbitrary user layouts, downstream throughput, or unknown third-party / pre-compiled concrete callers.

The canonical acceptance entrypoint is `tools/Shapez2BuildingAcceptance` (pure C#/.NET). `Shapez2AutomationTooling verify` runs the offline closed-loop suite automatically; live acceptance must still be driven via the canonical Runner (`session-ready -SessionProbeProject -RequireTargetPrepareCompletion`). The `live` mode in `Shapez2BuildingAcceptance` acts strictly as a temporary install, log collection, and restore adapter and never replaces Runner ownership, target UUID/Prepare readiness, deadlines, or exit checks.

## Shared Test Scenarios and Native Boundaries

`MapTransactionScenario` sends identical protocol requests to both offline .NET and live game Mono hosts and asserts identical semantic outcomes across:

- Real bridge inbox file parsing, command dispatching, fixed-test-save write gates, atomic response publication, and `processed` lifecycle handling.
- Native `Map`, `MapLayout`, `MapModel`, `ActionModifyBuildings`, `PlayerActionManager`, and game serializers.
- Add, same-island move, rotation, cross-island move, occupancy/bounds rejection, replacement, and deletion.
- Pre-populated work-in-progress (`ShapeItem` + non-zero progress) inspected via native serialization digests, shapes, and raw progress across moves, rotations, and step-by-step undo.
- Undoing replacement, deletion, cross-island move, rotation, same-island move, and initial addition to restore object identities and temporary layouts.

The offline world runs against original SDK assemblies (never publicized copies or replacement Unity DLLs). Its fixture provides an explicit empty resource zone, self-constructed single-tile native definitions, and an internal test actor. Its conservative buildable-tile mask unlocks only even `x/y=4..16` tiles previously verified by read-only live diagnostics (49/100 `SandboxItemProducer` dry-runs across the 7x7 even grid, with `(2,2)` valid-yet-unbuildable, `Fluid(14,4)`, and `Label(12,12)` succeeding); it is not a full game geometry replica and does not extrapolate to unsampled tiles. Rejection diagnostics also record island building counts and actor undo stack counts (both required to stay `0` during offline dry-runs). Because native simulation factories are instantiated via map object lifecycle events, target state instances are initialized before `ApplySerializedState` just as in-game, and static `GameSessionManagers` are restored on exit. These tests do not simulate player unlock/resource cost matrices.

Both hosts explicitly create a `GameInternal` fixture actor with an isolated native `PlayerActionManager`. `building_acceptance_scope action=begin` must confirm 1 to 8 empty temporary islands and return a session token; subsequent commands carrying `acceptanceToken` may invoke only whitelisted operations on objects within those islands. The actor never modifies `LocalPlayer.Role` or borrows the normal player's undo stack, and closing the scope requires the temporary layouts to be cleared before destroying the actor/history. Game frame synchronization stays with the real session, while the internal actor's native undo executes immediately inside that isolation boundary. Requests referencing a closed token are rejected, and normal token-free edits continue using the real player's native permissions. This explicit isolation is necessary because the fixed save runs in normal gameplay mode where regular players cannot place sandbox producers.

The sole explicit engine boundary is the synchronizer: the live host invokes native `FinalizeLogicUpdate`, while the headless host verifies both simulation tasks have completed with no background work pending rather than faking game observers or render frames. Both hosts share the exact same bridge constructor body, command handlers, and native map actions.

`building-configuration` synchronizes before reading `data.state` (reporting native serialized byte length, version, and SHA-256; `ItemProducer` additionally reports `itemShape` and `progressRaw`). Cross-host checks do not compare in-process IDs or serialization type registration order; each host requires exact digest preservation across undo, and cross-host comparisons assert matching shapes, raw progress, and assertion sequences.

## Quota Hooks and Lifecycle

`generator-quota-probe --item-building-id A --second-item-building-id B --fluid-building-id F --allow-write --confirm-probe` may target only three disposable fixture sources freshly created by the caller. It clears source output buffers and temporarily swaps boundary receivers (`destructive` / `fixture-only`), and must never point at existing player production layouts.

The probe drives real dispatcher quota-set/clear requests and then executes real native `Update`, supply, and `Take` paths (never bypassing hooks by calling the quota core directly), verifying per-detour call counts across:

- Zero quota, exact item counts, stalls, resumption, stopping once fulfilled, unaltered behavior on unbound sources, and dual-source isolation.
- Public and internal fluid supply, partial demand, exact native fluid units, external `Take`, and over-demand rejection.
- Refusal to clear while quota remains active, and full removal of all five hooks when clearing the final quota, switching sessions, or disposing the bridge.
- Restored infinite native generation and original receivers in `finally` after clear/dispose.
- Quota ownership bound to the active `GameSessionOrchestrator` (mapping fixture shadow operations back to the owner without spurious hook release on same-session ticks).
- Real `AutomationBridge.Tick(MainMenuOrchestrator, 0)` teardown cleanup releasing all hooks, with `Dispose` synchronizing only if the original session has not already been disposed.
- Post-probe natural dispatch checks: setting external zero quota on a real item source, confirming the native `Update` hook fires while still bound to the same session with `produced=0`, then clearing and confirming `status` reports `unarmed`. Offline callbacks advance native `Update` explicitly; live callbacks rely on real game frames while `status` observes hook counts over the bridge's 250 ms cadence.
- Controlled sinks use bounded per-window receive credits rather than infinite fake sinks that could spin native generation loops. Each assertion's hook counts are written to `acceptance/*.trace.jsonl` and preserved on failure.

In early `CurrentSupply` detour investigations, both `CurrentSupply` overloads carried `[AggressiveInlining]`, meaning MonoMod's anti-inlining flag applied only at hook-install time and could not rewrite already-JITted concrete callers. Acceptance therefore keeps `preJitConcreteSupplyUnits` as a diagnostic field while verifying both `IFluidProvider.CurrentSupply` (via a `[NoInlining]` helper invoked after hooks are installed) and reflection-invoked private supply against detour counts, alongside an SDK-wide IL audit of native call sites. Subsequent fixes also switched fluid rate inspection to `IFluidProducerSimulationConfiguration.ProvidingFlow.UnitsPerTick`, aligned offline fixtures with native `FluidFlow` instances, and delegated native update advancement to an explicit host callback so both offline and live paired comparisons pass cleanly.

## Entrypoints and Resource Hygiene

Run standard `verify` under an isolated `SPZ2_PERSISTENT` profile, or invoke the prebuilt acceptance tool directly:

```text
dotnet run --no-build --project tools/Shapez2BuildingAcceptance -- offline ABS_RUN_DIRECTORY ABS_BRIDGE_DLL
dotnet run --no-build --project tools/Shapez2BuildingAcceptance -- live ABS_FRESH_RUN_DIRECTORY ABS_BRIDGE_DLL ABS_OFFLINE_PROOF_DIRECTORY
dotnet run --no-build --project tools/Shapez2BuildingAcceptance -- diagnose ABS_FRESH_RUN_DIRECTORY ABS_BRIDGE_DLL ABS_OFFLINE_PROOF_DIRECTORY
```

Live runs prohibit unhanded-off game owners and preserve `test-save.txt` without renaming or saving over the test save. The adapter records candidate hashes, backs up the installed DLL, and verifies the entire `savegames` directory file set and contents before and after the run. Runner fresh PID, both write gates, and target `Prepare` completion must all pass; temporary island coordinates are verified free before placement and never overwritten. After execution, temporary islands are deleted via native events and verified gone via origin lookup, and the original DLL is restored only after the Runner confirms the game owner has exited (refusing to overwrite a still-loaded DLL while preserving recovery info).

`pairedComparisonAccepted=true` is recorded only when scenario names, assertion sequences, WIP shapes, and raw progress match across both hosts. Install/load failures, response errors, restoration failures, or missing comparisons never count as passing.

`diagnose` reuses the same Runner, candidate isolation, and restoration flow to collect native placement dry-run diagnostics on empty fixture islands without running map/quota scenarios or writing `pairedComparisonAccepted`. Footprint, buildable-tile, notch, permission, and extra-condition diagnostics are preserved when native placement rejects a candidate, though diagnostics never substitute for `ActionModifyBuildings.IsPossible`. Primary scenario errors and cleanup errors are recorded separately, and native undo entries from normal island deletion are kept separate from isolated actor history checks.
