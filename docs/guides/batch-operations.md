**English** | [简体中文](../zh-CN/guides/batch-operations.md)

# Batch Operations & Direct SDK Client

Multi-platform batch operations below are `experimental`. The bridge invokes native game events and the official blueprint placement chain rather than injecting keyboard or mouse input; MCP `shapez2_automation_run_command` accepts the same CLI arguments.

## Checked Native Mass Deletion

1. `delete-islands --island-ids 12,13 --dry-run`: Read-only preflight returning `planToken`, `expectedCount`, `expectedFingerprint`, `bridgeInstanceId`, and `savegameInternalUuid`. Plans bind exact live session objects and snapshot out-of-scope layout digests without changing current selection.
2. `select-islands --island-ids 12,13 --allow-write`: Selects the exact island set through the native controller.
3. Execute deletion with the exact preflight values:

```text
delete-islands --island-ids 12,13 --plan-token TOKEN --expected-count 2 --expected-fingerprint HASH --expected-bridge-instance-id INSTANCE --expected-savegame-uuid UUID --allow-write --confirm-delete
```

Before dispatch, the bridge re-verifies session identity, selection membership, count/SHA-256 fingerprint, and layout digest, then invokes `RequestIslandMassSelectDeleteSelection` once. Plans are consumed on dispatch with no single-island deletion loop or UI button fallback.

An initial `accepted=true, state=pending` response confirms event invocation only. Poll `island-operation-status --plan-token TOKEN` or pass `--wait-complete` with matching global `--timeout` and `--completion-timeout-ms` budgets.

`succeeded` requires every target ID to disappear, out-of-scope island digests to remain identical, and the native undo stack to advance by one entry (callers can subsequently run `undo-player-action --allow-write` and verify restoration).

## Batch Fixtures & Completion Observation

```text
create-fixture-batch --file samples/fixture-batch.json --dry-run
create-fixture-batch --file samples/fixture-batch.json --allow-write --confirm-create --wait-ready
fixture-batch-status --operation-id TOKEN
```

- Input contract: `schemas/shapez2-automation/fixture-batch.schema.json`. Building positions and rotations follow native world-aligned `IslandTileTransform` coordinates (platform rotation does not rotate building orientations).
- If `completionDeadlineExceeded=true` with `nativePlacementFinished=false`, the native action is still running; keep ownership and resume polling the original token instead of re-sending writes.
- `succeeded` requires all platforms, buildings, transforms, and serialized configuration bytes to match the plan; `connectionsVerified=false` notes that topology and throughput are not implicitly verified.

## Batch Snapshots & Coordinate Spaces

`island-batch-snapshot --island-ids 12,13 --coordinate-space global|island-local` returns the exact requested islands (failing immediately on any missing ID, without the 500-item `list-islands` cap), including `expectedFingerprint` and a normalized entity-ID-free `layout` + `localLayoutSha256` suitable for cross-location clone comparison.

## UI Buttons & Stable Paths

`ui-buttons --filter HUDIslandMassSelection` lists matching buttons (`buttonPath`, `instanceId`, `activeInHierarchy`, `interactable`, child text strings, including icon-only buttons). Trigger buttons deterministically via exact path and instance lock:

```text
ui-button-status --button-path EXACT_PATH --expected-instance-id INSTANCE
click-ui-button --button-path EXACT_PATH --expected-instance-id INSTANCE --allow-write
```

## Public .NET Client (`Shapez2Automation.Sdk`)

Reference `Shapez2Automation.Sdk` in .NET callers instead of spawning CLI subprocesses per call:

```csharp
var client = new AutomationBridgeClient(absoluteBridgeRoot);
JsonObject result = await client.SendAsync("island_batch_snapshot",
    new Dictionary<string, string> { ["islandIds"] = "12,13", ["coordinateSpace"] = "island-local" },
    TimeSpan.FromSeconds(10), cancellationToken);
if (result["ok"]?.GetValue<bool>() != true) throw new InvalidOperationException(result.ToJsonString());
```

`SendAsync` uses atomic file detection (250 ms fallback polling) without spawning a CLI or polling `state.json`. `SendBatchAsync` dispatches ordered commands and halts on the first rejection; `SendAndWaitAsync` polls operation status by original token until terminal state or budget expiry (timeout/cancellation aborts waiting only and never rolls back committed game actions).

## Acceptance Boundary

Bounded live batch verification runs via `Shapez2BuildingAcceptance batch-live ABS_FRESH_RUN_DIR ABS_CANDIDATE_DLL`, combining reversible install, canonical Runner launch, fixed-save checks, and archive-hash audit; deploy candidates using `Shapez2AutomationTooling install-bridge` (details in [`building-acceptance.md`](../internal/building-acceptance.md)).
