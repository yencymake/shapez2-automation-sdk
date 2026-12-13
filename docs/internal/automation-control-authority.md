# Automation Control Authority

This document defines the sole control authority for bridge write operations. [`automation-bridge.md`](../guides/automation-bridge.md) describes available capabilities and [`automation-bridge-protocol.md`](../guides/automation-bridge-protocol.md) defines the wire protocol. Whenever an operation can be performed through an existing game or feature-mod entrypoint, the bridge must not reimplement equivalent behavior.

## Core Rules

The bridge only locates, invokes, waits on, and verifies capabilities; it does not own game or feature-mod rules. Write operations select entrypoints in the following order:

1. `game-event`: Semantic events exposed by the game to HUD, input handlers, or other game systems.
2. `game-controller`: The game's own interaction controllers, player action managers, or save/load orchestrators.
3. `mod-service`: Semantic services exposed by a feature mod for both its UI and automation callers.
4. `ui-input`: Legacy protocol category; the current bridge exposes no active command that injects OS keyboard or mouse input.
5. `fixture-only`: Test scene setup that cannot be expressed by a player; must remain isolated and cannot serve as proof of player-equivalent behavior.

Read-only observations use `read-only`. If a command's authoritative entrypoint is unavailable, it must fail explicitly rather than silently falling back to synthetic payloads, forced actions, direct map mutation, guessed defaults, or OS input.

`TryScheduleAction(...) == true` proves only that an action was queued, not that it executed or left target entities intact. Every write command must verify completion using independent game-state postconditions.

### Native Blueprint Chain

- `copy-selection` / `paste-selection --token TOKEN` are the sole platform copy/paste interfaces, both operating as clipboard-free `game-event` paths. `copy-selection` invokes `StartIslandBlueprintPlacementFromPlayerSelection` and records only the game's native exporter output; `paste-selection` passes the code directly to `RequestStartPastedBlueprintPlacement`. The bridge neither constructs blueprints via `FromSelection` nor bypasses native placement. A version-gated synchronous in-memory toggle scope suppresses HUD auto-copy, restores and verifies the setting in `finally`, and never calls preference setters, writes to disk, or unsubscribes player events. Subsequent player actions follow original settings, tokens expire with the session, and failures never fall back to the OS clipboard. See [`internal-blueprint-copy-paste.md`](../guides/internal-blueprint-copy-paste.md) for full constraints.
- `confirm-blueprint-placement` is a retired compatibility entrypoint. It emits no OS input and never falls back to synthetic payloads or hidden controllers; callers that need coordinate confirmation must explicitly call `confirm-blueprint-placement-at-coordinate` under its experimental and live-acceptance boundaries.
- `start-island-blueprint-preview`, `start-blueprint-file-preview`, and `stop-blueprint` may invoke the session's native importer/exporter and `IBlueprintStarter`, but preview success must never be reported as placement success.

#### UI Confirmation and Coordinate Controller Confirmation

- The bridge does not perform player-style UI clicks or inject cursor/keyboard input. Routine automation requiring confirmation must explicitly choose an exposed `game-controller` command; until a controller passes live acceptance for the target game version, the command must stay experimental or fail closed.
- Coordinate controller confirmation is reserved for explicit caller selection or scenarios declaring complex/batch operations. It must be exposed as its own command and `game-controller` capability, never disguised as `ui-input` success or used as a fallback when a UI path fails.
- The controller path is not a "more accurate" authority. It must preserve the game's own placement tracker/processor, allowability, replacement, cost, `PlayerActionManager`, action history, and undo; it must never construct placement payloads directly, invoke forced actions, bypass player rules, or mutate the map directly.
- The controller path must fail closed: if explicit authorization is missing, the active placer type mismatches, tracker/processor structure diverges from the audited version profile, partial placement occurs, or results diverge from the UI path, fail immediately and preserve diagnostics without guessing compatibility, falling back, or treating divergence as "more precise".
- Every scenario using the controller path must record its `controlPath` and compare representative units against the UI path first. If island set, rotation, buildings, cost, conflict handling, action history, or undo results differ, treat the UI path as player semantic authority and disable that controller scenario until explained and resolved.
- The current baseline covers bounded single-platform / three-configuration comparisons against player UI, off-screen coordinate placement, undo, occupancy rejection, and cancellation (recorded in [`current.md`](../current.md)). It does not generalize to arbitrary platform groups, rotation combinations, or unaudited game versions; the command remains `experimental`.
- Phased implementation, fail-closed gates, and UI/controller A/B acceptance follow [`coordinate-blueprint-placement-plan.md`](coordinate-blueprint-placement-plan.md).

### Player and UI Operations

- After validating the live session, preflight token, exact selection, and set confirmation, `delete-islands` triggers a single native `RequestIslandMassSelectDeleteSelection` rather than looping single-island deletes or mutating the map directly. Independent `status` queries verify the target and out-of-scope layout; acceptance does not equal completion.
- `ui-buttons` exposes scene paths and instance identities for buttons without visible text; `click-ui-button --button-path` requires an exact match and checks interactability. UI paths are not feature-mod semantic services and cannot substitute for business completion observation.
- `select-island` uses `islandId` only for targeting, delegating to `HUDIslandMassSelection` and verifying the resulting selection; writing `IslandSelection.Set(...)` directly or clicking screen coordinates is forbidden.
- After parsing a complete, non-empty, deduplicated `islandIds` list, `select-islands` must use only the live `HUDIslandMassSelection` lifecycle (`StopPendingSelection -> ClearCurrentSelection -> PendingSelection -> ApplyPendingSelection(false) -> StopPendingSelection`) and expose sorted expected/actual ID sets, with no direct `IslandSelection` writes or fallback paths.
- `click-ui-button` may trigger game UI events, but must not rely on fuzzy localized text matching as a durable identity; use stable control identities or semantic feature events instead.
- `undo-player-action`, `save-game`, and `open-test-save` continue to use the game's own orchestrators.
- `press-key`, `type-text`, `click-screen`, and `press-shortcut` are retired compatibility entrypoints that emit no native input; calling them fails closed with `controlPath=legacy-duplicate` and `directOsInput=false`, and they are never default fallbacks for semantic commands.

### Feature Mod Services

- When automation needs to invoke feature-mod-specific actions, the service must be defined by the feature mod itself and shared by both its UI and automation callers; the bridge may only use the generic provider protocol without duplicating feature payloads or semantics.

### Fixtures and Diagnostics

- `place-fixture-island` and `create-fixture-batch` are experimental `game-controller` commands that serialize explicit definitions, transforms, and native configurations into an official blueprint and submit it through native `BlueprintStarter` and the audited coordinate-input adapter. One batch submits one native blueprint; the game governs collisions, allowability, cost, replacement, actions, and undo. Direct `CreateIsland` and forced action paths have been removed with no fallback. Abnormal test states that cannot be expressed as blueprints belong in isolated test modules rather than implicit privilege escalation in general fixtures.
- The default bridge includes no generator quota implementation and advertises no production-limiting capability. Quota limiting is test-only behavior compiled only when `-p:EnableFixtureExtensions=true` is explicitly set (under `src/Shapez2AutomationBridge/testing/GeneratorQuota/`); the `fixture-only` tag is not a claim of native equivalence. Test builds output separately, and installation/packaging reject DLLs containing these extensions.
- `edit-building` / `layout-apply` are explicit native action adapters and do not claim equivalence to player mouse drag/move or automatic replacement. Audited game SDK types (`HUDEvents`, `HUDBuildingMassSelection`, `BuildingReplacementUtils`, `RegularBuildingReplacementBehavior`, `BlueprintStarter`, `IslandBlueprintProcessor`) expose delete and blueprint copy entrypoints, with no fully equivalent UI-free move/replace orchestrator; `BuildingReplacementUtils` and `RegularBuildingReplacementBehavior` are internal placement-pipeline impact classifiers rather than standalone editing services, and the bridge does not duplicate their classification logic. Replacements use native default configurations instead of inferring cross-building configuration inheritance; moves/rotations reuse native undo snapshot serialization, leaving collisions and permissions to native actions. This reflects the audited API surface rather than claiming to exhaust all private APIs; if an equivalent higher-level game service is discovered later, it should replace the lower-level adapter rather than layering bridge-side rules on top.
- The direct `MapModel.DeleteIsland(...)` path in `delete-island` has been removed. Any retained `delete-island-action` or `delete-building-action` must be explicitly scoped as fixture cleanup using player action paths and post-execution state assertions.
- Camera, screenshot, definition, island/building lookup, flow, hit-test, and UI state queries belong to `read-only` and never simulate player input.
- Flow snapshots must never implicitly install persistent hooks. `port-flow-observation` is a bounded, bridge-owned side-channel diagnostic service governed by explicit start/stop, exact tokens, native sync boundaries, and automatic release. It observes only native acceptance events without replacing receiving, production, or delivery implementations, and explicitly reports observation errors or unadvanced simulation time without fabricating counts or rates.

## Provider Service Contract

Feature-mod-specific writes must have their semantics and lifecycle owned by the feature mod. A compliant service must:

- Share a single entrypoint between UI and automation callers rather than maintaining two payload-building paths;
- Accept stable entity identities and revalidate both the active session and target before execution;
- Return `accepted` with a stable `operationId` instead of treating queuing as completion;
- Expose `pending` / `succeeded` / `failed` terminal states along with raw error details;
- Allow independent post-success verification of definitions, building counts, runtime bindings, and required save state;
- Never provide forced success, guessed models, or silent compatibility fallbacks.

## Protocol Visibility

Every command capability must expose `controlPath`, and migrated copy, paste, select, confirm, delete, and retired compatibility entrypoints must also surface it in command results. Allowed values are strictly:

- `game-event`
- `game-controller`
- `mod-service`
- `ui-input`
- `fixture-only`
- `read-only`

Commands that have not yet met this specification during migration must be marked `legacy-duplicate`, hidden by default, and never marked `stable`.
