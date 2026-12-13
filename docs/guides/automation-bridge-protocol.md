**English** | [简体中文](../zh-CN/guides/automation-bridge-protocol.md)

# Protocol Specification (Protocol v1)

This specification defines the external file/JSON contract, write-gate semantics, and compatibility guarantees of `Shapez2AutomationBridge`. Machine-readable schemas live under `schemas/shapez2-automation/`.

## Session Binding & Control Ownership

- `AutomationSessionClient` (`Shapez2Automation.Session`) and `session-run --probe` bind `bridgeInstanceId` and `savegameInternalUuid`, recording original command IDs and verified created resources in `session.json` without introducing extra in-game protocol ops.
- `place_fixture_island` and `create_fixture_batch` (`experimental`, `game-controller`) route through official blueprint placement. Batch creation returns `accepted=true,state=pending` initially and verifies every platform, world-aligned `IslandTileTransform` building position, rotation, and serialized configuration byte via `fixture_batch_status`; if `completionDeadlineExceeded=true` while `nativePlacementFinished=false`, state stays `pending` so callers keep resource ownership and continue polling without re-sending.
- `delete_islands` (`game-event`) enforces `dryRun -> select_islands -> delete_islands(planToken)` and checks via `island_operation_status` that target IDs disappeared, out-of-scope digests stayed unchanged, and the undo stack advanced by one entry.
- `port_flow_observation` (`mod-service`) manages bounded token-scoped receiver count observation (1000–600000 ms); read-only snapshots never register hooks implicitly.
- `copy_selection` / `paste_selection` (`game-event`) use audited clipboard-free memory suppression (see [Clipboard-Free Copy/Paste](internal-blueprint-copy-paste.md)); `set_research_level_fixture` (`fixture-only`) temporarily adjusts unlocked linear research levels on fixed test saves without saving.
- Production bridge builds and release ZIPs exclude `fixture-only` generator quota hooks (`test-build-required` when called on `buildProfile=bridge`; see [Building Editing](building-editing.md)).

## File System Transport

```text
<bridgeRoot>/
  state.json        # Live heartbeat, phase, and write-gate snapshot
  inbox/*.cmd       # Key=value commands atomically renamed from *.cmd.tmp
  outbox/*.json     # Atomically published response envelopes
  processed/*.cmd   # Archived processed commands
```

The bridge publishes `state.json` and `outbox/*.json` via exclusive temporary files + atomic replace (`FileRenameInfoEx` on Windows / `rename` on POSIX) so readers never observe partial writes. Clients should open snapshots with shared delete permissions and include `issuedUnixMs` so restarted bridges reject stale leftover commands.

## Response Envelope (`response-envelope.schema.json`)

Every response contains:

- `protocolVersion`: integer (currently `1`)
- `id`: command correlation ID
- `op`: executed operation name
- `ok`: boolean success flag
- `errorCode`: `""` when `ok=true`, machine-readable code otherwise
- `message`: human-readable summary
- `data`: operation-specific JSON object
- `failure` (present when `ok=false`): structured `reasonCode`, `category`, `nextAction`, `retryable`, and `writeOutcome`. Transport timeouts never masquerade as business rejections or trigger automatic retries.

## Waiting & Phase Lifecycle

- Client timeouts cap waiting rather than acting as fixed sleeps; synchronous commands like `save_game` finish when `ok=true` and `data.completed=true`.
- `click_ui_button` returning `ok=true` indicates only that `onClick` was invoked (`ui_button_status` confirms `ready=true` beforehand); `data.scheduled=true` means queued in-game—poll read-only state rather than repeating writes.
- `state.json` phases progress through `mod-loaded`, `main-menu-initializing`, `main-menu-ready`, `game-session-loading`, `game-session-ready`, and `target-session-ready`.
- `runtimeConditions` (`schemas/shapez2-automation/runtime-conditions-snapshot.schema.json`) provides side-channel read-only focus/window/frame/tick inspection with `--policy focused|visible-unfocused|unrestricted`.

## Capabilities & Endpoint Inspection

`capabilities` (`schemas/shapez2-automation/capabilities.schema.json`) is the single authoritative command catalog declaring `op`, `cli`, `phase`, `category`, `stability` (`stable` / `experimental`), `controlPath` (`game-event`, `game-controller`, `mod-service`, `fixture-only`, `read-only`, `legacy-duplicate`), `requiresWrite`, `destructive`, `summary`, and `parameters`.

- `island-origin-lookup`: Exact `IslandModel.Position` lookup for up to 8 origins per request.
- `viewport-snapshot` / `focus-position`: Float-precision bounded viewport capture and restoration.
- `confirm-blueprint-placement-at-coordinate`: Experimental `game-controller` coordinate placement gated by audited controller profiles.
- `building-runtime-snapshot`: Experimental point-in-time read-only snapshot reporting audited connectors, `NextLane` reference edges, and `BeltPathLane.Slots` slot counts for audited MVIDs (`traversalIndex` is not simulation update order).
- Heavy legacy MVID simulation traces (`stacker_hook_trace`, `platform_lane_event_trace`, `native_lane_fault_watch`) were permanently removed from core code and schemas (historical source remains in Git commits `c123ebe` / `1fd48a5`).

## Error Codes, Versioning & Offline Validation

- Namespaces: `bridge/*`, `command/*`, `write/*`, `game/*`, `filesystem/*`, `timeout/*` (legacy top-level `command_failed` remains accepted where emitted).
- Bump `protocolVersion` only for incompatible JSON contract breaks; additive ops, optional arguments, or new `data` fields keep `protocolVersion = 1`.
- Offline gate: `dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- validate` verifies schemas, Runner scenarios, command router parity, and documentation links without launching the game.
- Canonical Runner supports `fixture-smoke` and `platform-group-copy`, `-LaunchMode Background|Foreground`, `-GameArg`, and opt-in `--skip-main-menu` / `-SkipMainMenu` (`Background` launch only, requires `test-save.txt` savegame version `>= 1130`).
