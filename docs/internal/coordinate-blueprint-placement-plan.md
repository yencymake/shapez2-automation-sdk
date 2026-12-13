# Coordinate Blueprint Placement Plan

## Status and goal

Status: Phase 0-3 offline gates pass. On 2026-11-03 the bounded Phase 4 representative case passed through `Shapez2BuildingAcceptance usability-live-reference`: an actual user UI placement from live-02 was compared with the same native candidate's controller result in live-03, with matched save baseline/source layout, off-screen camera preservation, undo, occupied-target rejection and cancellation. The native candidate SHA-256 is `4d4c10f60bf01b22fb9760dc60d95f34a21c1cb753a8a76628f5e1964d8abe02`. Scope is one platform with item/fluid/signal fixture configuration, not arbitrary groups or game builds; the command remains experimental. The historical dedicated probe below remains build-only until its obsolete fixture is migrated.

Scope: this plan qualifies the experimental coordinate-confirmation command only. It is not a release gate for unrelated bridge commands. The existing Phase 4 probe is tied to a historical 87-island/16,584-building fixture and raw exported-code hashes; its fixture/oracle must be updated before reuse with a current profile. Compiling it is not live acceptance. This project has no stress-testing phase.

Add an explicit camera-independent confirmation path for complex or batch island-blueprint placement. The bridge must never
send operating-system keyboard or mouse input; the former viewport-bound UI confirmation is retained only as a disabled
compatibility command until a separate in-game semantic path is available.

## Settled control contract

- Keep `confirm-blueprint-placement` as a fail-closed compatibility command. It never projects coordinates or sends real player-style OS input.
- Add a separate command, provisionally `confirm-blueprint-placement-at-coordinate`, with `stability=experimental` and `controlPath=game-controller`.
- The controller command is used only when the caller explicitly invokes it or a scenario explicitly declares it. Target count, distance, visibility, or a failed UI confirmation must never cause an automatic switch.
- The controller command must not move the camera or system cursor.
- UI/controller disagreement is a failure of the controller path. UI behavior remains the player-semantics authority; the bridge must not explain a mismatch as greater precision.
- Neither path may construct blueprint placement payloads, force allowability, directly schedule a replacement action, or modify the map.

## Confirmed native mechanism

Static inspection of the installed game assemblies establishes a bounded candidate mechanism:

- `IBlueprintInput<GlobalChunkCoordinate>` exposes writable `StartPosition`, `EndPosition`, and `Rotation`.
- `BlueprintPlacementInput<TCoordinate>` is the active actionable input and carries `Confirmed`/`Cancelled`.
- `ModularEntityPlacer<TPlacementData>` runs placement trackers in order, then runs the existing blueprint, replacement, cost, and additional-data processors when the input changes.
- `EntityPlacementRunner` consumes the resulting confirmation, checks placement errors and affordability, creates the native island action, and schedules it through `PlayerActionManager`, preserving action history and undo.
- The existing mouse and completion trackers overwrite cursor position and confirmation state during a normal frame. Therefore merely assigning the input before the frame is insufficient.

The planned implementation is a one-shot coordinate confirmation tracker inserted after the normal trackers for one owned active island-blueprint placer. On its single frame it writes start/end position and rotation, marks confirmation, and reports the input updated. The normal processors and `EntityPlacementRunner` remain the only placement/action executors.

## Implementation phases

### Phase 0: preserve the coordinate/reference path

- Audit the public `focus-position` contract and callers before changing coordinate semantics.
- If any caller depends on raw world-space coordinates, add a separate chunk-aware focus command rather than migrating `focus-position` silently.
- Give the UI A/B control a chunk-aware camera operation that resolves `GlobalChunkCoordinate.ToCenter_W()` consistently with confirmation.
- Do not make camera focus part of the controller command.
- Phase 0 implementation names that read-only operation `focus-chunk`; any manual UI comparison may call it, but the bridge no longer
  performs the subsequent UI confirmation.
- Phase 0 completed offline: `focus-position` retains raw world-space floats, while `focus-chunk` and the UI confirmation share requested chunk, resolved world point, viewport/camera, projection, placement-kind, and frame diagnostics. This is not live validation.

### Phase 1: bridge controller command

- Put the new controller lifecycle in a dedicated source file; do not add another independent responsibility to `AutomationBridge.cs`.
- Wire the command descriptor, dispatch, C# CLI, capability/schema, protocol, Python compatibility mapping, and MCP exposure consistently.
- Require the normal target-save/write gates and explicit `allowWrite`.
- Require one active placer whose input is `IBlueprintInput<GlobalChunkCoordinate>` and whose runtime placer supports the verified modular tracker pipeline.
- Fail closed if the expected tracker or processor structure is missing, duplicated, reordered incompatibly, or belongs to another game version. Do not add a reflection fallback or guessed compatibility path.
- Permit only one bridge-owned coordinate confirmation at a time. Bind it to the current session, active placer reference, command id, requested chunk, rotation, and baseline map/action evidence.
- Insert one distinct one-shot tracker after the normal completion tracker. It sets `StartPosition=EndPosition=requestedChunk`, applies rotation, sets `Confirmed=true`, and marks the input updated exactly once.
- Observe the native valid/invalid execution events and map result. Event success alone is not placement proof.
- Remove the tracker and clear ownership on success, invalid placement, cancellation, session change, placer replacement, exception, or timeout. Cleanup failure remains visible and must not be hidden by a secondary error.
- Never call `EntityPlacementRunner.ExecutePlacementAction` directly and never recreate `ActionModifyIsland` payloads.
- Phase 1 completed offline on 2026-08-13. The current island path is pinned to
  `ModularEntityPlacer<FlatPlacementData>`, seven native trackers, and the complete fourteen-processor sequence.
  The command stays pending until native result plus target-anchor map evidence, and reports cleanup failure separately.
  This is build/offline evidence only; runtime behavior remains for the later fixed-save A/B gate.

### Phase 2: Runner and scenario contract

- Add an explicit scenario field such as `confirmationMode: "coordinate-controller"`; omitted or `ui` must fail because the bridge has no OS input path.
- Reject unknown values. Never infer the mode from target count, viewport state, or a prior failure.
- The five-platform stress-copy scenario may opt into `coordinate-controller` only after Phase 3 parity passes.
- Preserve the current placement-state checks and cleanup ledger: record undo only after a successful native confirmation, cancel only a known active preview, undo successful actions in reverse order, and keep the primary error first.
- Verify the complete translated island set, not only the anchor. Partial placement is a hard failure and must preserve a failure bundle.
- Phase 2 requires an explicit `confirmationMode: "coordinate-controller"` for automated confirmation. The former `ui` mode is
  rejected because the bridge has no OS input path; scenarios that omit the mode must fail with a migration error rather than
  silently changing semantics. Scoped diff validation plus the bridge `check` and `verify` gates must pass; no live work is implied.

### Phase 3: offline acceptance

- Capability/schema/CLI/Python/MCP mappings agree on the separate command, `experimental` stability, and `game-controller` control path.
- Tests prove direct-input commands are disabled, controller use requires explicit selection, and no UI fallback exists.
- Tests cover missing/other placer, incompatible tracker/processor structure, duplicate command ownership, session or placer change, invalid placement, cancellation, and cleanup failure.
- Transcript tests prove controller confirmation does not call focus or native screen input and does not directly build/schedule an action.
- Existing placement-state and UI-confirmation regressions remain green.
- Run the bridge standard `check` and `verify` gates; make no live claim from them.
- Phase 3 completed offline on 2026-08-13. The schema gate now regressions-tests the canonical capability/schema/CLI/Python/MCP mapping, explicit UI versus controller selection, no UI fallback, all required controller failure and cleanup guards, and the no-focus/no-screen-input/no-direct-action transcript boundary. Existing Runner placement-state regression remained green; standard `check` and `verify` passed through the output-budget runner. Evidence: `artifacts/phase3/acceptance-summary.md`. No game was launched and no save was written.

### Phase 4: fixed-save live A/B gate

Refresh `next-step` and `doctor`, require `targetTestSaveLoaded=true` and `writeCommandsAllowed=true`, resolve source islands by origin, and never reuse recorded process ids or island ids.

1. Capture the actual fresh baseline and a minimal representative platform group by declared origins. Include rotation and configuration checks, and prove every target footprint empty. Do not reuse historical island/building counts as profile requirements.
2. Use authorized external/manual native UI interaction for the reference placement. Record complete native semantic placement data, group transforms, configurations, action history and undo. The Bridge itself must not send UI input. If the reference cannot be observed, this command's A/B qualification remains unverified.
3. Undo through normal player history and prove the captured baseline, empty targets, and no active placer.
4. Leave the camera at a deliberately unrelated position recorded in the run manifest.
5. Use the explicitly selected coordinate controller to place the same native blueprint at the declared target while it remains off-screen.
6. Compare native semantic content with the UI record. Exported-code hashes include transport compression and are not cross-time layout identity. Preserve all definition/transform/configuration checks; only the declared coordinate projection and transport envelope are excluded from semantic comparison.
7. Undo and again prove the captured baseline, empty targets, no active placer, and unchanged camera position.
8. Confirm an all-invalid placement over the occupied source and cancel a separate preview. Both must leave map and native action-history counts unchanged with no partial group.

Do not save during this acceptance. If any comparison differs or cleanup cannot restore the baseline, stop this controller scenario. Feature-owned scenarios do not become bridge acceptance conditions.

## Objective completion definition

This command's plan is complete when both paths coexist without implicit switching, offline gates pass, the declared representative-group UI/controller A/B comparison is identical, controller placement works outside the viewport with the camera unchanged, every action is undoable through normal player history, and the captured baseline is restored without saving.

## Stop conditions

Stop and return to design if the controller needs direct payload/action/map mutation, the native tracker/processor contract cannot be verified fail-closed, an action bypasses normal cost or allowability, UI/controller results differ, partial placement occurs, or cleanup cannot prove the baseline.
