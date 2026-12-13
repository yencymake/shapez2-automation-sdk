# Native Placement Compatibility

## Purpose

`confirm-blueprint-placement-at-coordinate` uses the game's own island-blueprint
placement pipeline, but the game does not expose a stable public API for
confirming that pipeline at an arbitrary coordinate without OS mouse input.
The bridge therefore has a small, explicit compatibility adapter around the
native controller.

This adapter is a safety boundary, not a compatibility promise for every
Shapez 2 release. It must fail closed when the installed runtime is not an
audited profile.

## Ownership and authority

- `Game.Orchestration` owns `BlueprintStarter` and the construction of the
  concrete island placer.
- `Game.Interaction` owns `ModularEntityPlacer<TPlacementData>` and its tracker
  and processor lists.
- The game owns placement rules, costs, allowability, action scheduling,
  action history, undo, and map mutation.
- The bridge owns only profile selection, compatibility checks, one-shot tracker
  lifetime, event observation, timeout, and cleanup diagnostics.

The bridge must not construct a placement payload or action, call the native
action executor directly, modify the map, send OS input, or silently fall back
to another control path.

## Compatibility layers

The adapter has four independent checks:

1. Game version: the installed `version` file must match the profile's
   supported game version.
2. Binary identity: the executable and every assembly that defines or creates
   the placement pipeline must match the profile's SHA-256 and length. The
   current profile covers `shapez 2.exe`, `SPZGameAssembly.dll`,
   `Game.Interaction.dll`, and `Game.Orchestration.dll`.
3. Runtime structure: the active placer must be the concrete
   `ModularEntityPlacer<FlatPlacementData>`, with the audited seven tracker
   sequence and fourteen island processor sequence.
4. Operation contract: the controller must insert one bridge-owned tracker
   after `CompletePlacementTracker`, preserve native processing, and wait for
   both native result and target-anchor map evidence.

Passing one layer does not waive another. A version match with a binary or
structure mismatch is incompatible.

## Profile model

The implementation keeps the current audited profile in
`CoordinateBlueprintPlacementCompatibility.cs`:

- a stable profile id and game version;
- executable product version;
- named binary identities (length and SHA-256);
- expected concrete placer type;
- ordered tracker and processor type names;
- the insertion point contract after `CompletePlacementTracker`.

The coordinate controller consumes the gate and does not own these constants.
This makes a future game update a profile-audit task instead of a change to
placement lifecycle code.

## Adding a new profile

When the game changes:

1. Refresh the game and bridge startup state; do not reuse an old process,
   bridge instance, or island id.
2. Record the game version, executable product version, lengths, and SHA-256
   values in an audit artifact.
3. Inspect `BlueprintStarter.CreateBlueprintPlacer`, the concrete
   `ModularEntityPlacer` type, and the complete tracker/processor order from
   the installed assemblies.
4. Add a new profile only when the native input writes, insertion point,
   processor semantics, event lifecycle, and cleanup contract remain valid.
5. Update the deterministic source-contract validator and run bridge `check`,
   bridge `verify`, and `git diff --check`.
6. Run the fixed-save Phase 4 UI/controller comparison without saving. Only
   after that comparison passes may a stress scenario select the profile.

There is no automatic nearest-version selection, length-only update, guessed
compatibility, reflection fallback, or retry path. If no profile matches, the
command returns a visible compatibility failure and leaves the native placer
untouched.

## Current status

The `Shapez 2 1.2.0-rc3` profile was audited on 2026-08-15. Static assembly
inspection, bridge build, schema validation, Runner dry-run, and release gates
are required evidence. Fixed-save controller placement, UI/controller
equivalence, action history, undo, and cleanup remain live acceptance work and
must not be inferred from offline checks.

The canonical capabilities response and coordinate-confirmation result expose
`coordinatePlacementProfileId`. A fixed-save acceptance artifact must record
that value and the installed Bridge DLL hash so later scale runs can reject a
stale A/B gate after either the game profile or Bridge build changes.

This document covers the native placement profile specifically. The broader
bridge-versus-game compatibility boundary, including cases where a profile
update is not enough, is documented in
`docs/internal/bridge-compatibility-boundary.md`.
