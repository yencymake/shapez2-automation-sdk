**English** | [简体中文](../zh-CN/guides/usability-workflows.md)

# Sessions, Layouts, Blueprints & I/O Workflows

This guide connects the end-to-end developer workflows for fixed-test-save session orchestration, declarative test matrices, multi-building layout plans, blueprint placement, and bounded I/O observation. All mutating commands obey fixed-save write gates and retain explicit `experimental` bounds.

## Local Help, Strict Exit Codes & Runtime Conditions

- `<command> --help` prints valid options locally without touching the game bridge.
- Global `--strict-exit-code` codes: `0` succeeded, `3` command rejected, `4` state `pending`, `5` state `unknown` (`2` for invalid CLI syntax).
- Failures expose `reasonCode`, `category`, `nextAction`, `retryable`, and `writeOutcome` at the top-level `failure` object.
- `runtime-conditions-snapshot --policy focused|visible-unfocused|unrestricted` reads Unity focus, Windows foreground ownership (`window.foreground`), frame counters, simulation ticks, and frame-rate limits read-only; comparative rates stay `null` with explicit reasons when simulation did not advance.

## Isolated Builds & Reversible Install

Both Bridge and ModGate compile into `artifacts/build-candidate/`, installed and rolled back reversibly via `Shapez2AutomationTooling install-bridge` / `restore-bridge` using `installation.json` (see [Installation Guide](automation-bridge-install.md)).

## Sessions and Manual Handoff

```text
CLI session-prepare --run-dir D:\bridge-runs\case-01
CLI session-prepare --run-dir D:\bridge-runs\case-02 --launch --launch-timeout 420 --allow-write --skip-main-menu
CLI --timeout 120 session-run --run-dir D:\bridge-runs\case-01 --file samples/session-matrix.json --allow-write
CLI session-status --run-dir D:\bridge-runs\case-01
CLI session-audit --run-dir D:\bridge-runs\case-01
CLI --timeout 60 session-close --run-dir D:\bridge-runs\case-01 --allow-write --handoff
```

- `session-prepare` binds exact PID, start time, `bridgeInstanceId`, and savegame UUID (attaching to an existing game or launching via Runner in Windows `Background` mode; isolated Win32 desktops launch `shapez 2.exe` directly with `SteamAppId=2162800` preserving Steam/Workshop cleanly; pass `--skip-main-menu` for direct fixed-save test boot).
- `session.json` records every command ID, response, created island, and registered restoration. `session-close` restores temporary observers/graphics settings and cleans run-owned resources before verifying save hashes unchanged; owned game processes (`ownsGame=true`) receive graceful shutdown followed after 5 s by exact PID+start-time termination, while attached games (`ownsGame=false`) or `--handoff` runs remain untouched.

## Declarative Scripts & Matrices

`samples/session-matrix.json` expands parameterized axes (such as platform rotation × shape inputs) and cleans up each case's fixtures cleanly. Steps invoke native `capabilities` ops with `${matrix.axis}` / `${steps.name.data.field}` substitution and exact `assert` checks (up to 64 cases per run).

## Multi-Building Layouts

```text
CLI layout-apply --file layout.json --dry-run
CLI layout-apply --file layout.json --allow-write --confirm-edit
```

Plans matching `schemas/shapez2-automation/layout-plan.schema.json` batch `add`/`move`/`rotate`/`replace`/`delete` operations into a single native `ActionModifyBuildings` and single undo entry (existing buildings require fresh `expectedEditToken` values).

## Blueprints: Export, Inspect & Place

```text
CLI blueprint-export --island-ids 123,124 --output D:\bridge-runs\fixture.spz2bp
CLI blueprint-inspect --path D:\bridge-runs\fixture.spz2bp
CLI --timeout 30 blueprint-place --path D:\bridge-runs\fixture.spz2bp --x 12010 --y 12010 --z 0 --rotation 0 --allow-write --confirm-place
```

`export` and `inspect` invoke the active session serializer without touching the OS clipboard or starting previews; `blueprint-place` (`Blueprints.PlaceAsync`) composes native preview start, coordinate placement, created-island verification, and preview cancellation.

## I/O & Operation Completion

Plain `port-flow-snapshot` and `building-runtime-snapshot` never attach runtime hooks. When accepted-item counts are required, explicitly wrap reads in a bounded observer:

```text
CLI port-flow-observation --action start --island-ids 12 --duration-ms 120000 --allow-write
CLI port-flow-observation --action status --token TOKEN
CLI port-flow-snapshot --id 12
CLI port-flow-observation --action stop --token TOKEN --allow-write
CLI --timeout 20 observe-io --island-ids 123,124 --duration-ms 3000 --interval-ms 250 --limit 200
```

`building_io_snapshot` reports `endpointReadComplete`, `geometryComplete`, `topologyComplete`, and `valueReadComplete` independently without inventing zeroes for unprinted signals; virtual ports come from [Feature Mod Services](feature-services.md).

## Programmatic Client (`Shapez2Automation.Sdk` & `Shapez2Automation.Session`)

`Shapez2Automation.Session` exposes `AutomationSessionClient` to in-process consumers and external `.NET` probes over `Shapez2Automation.Sdk`:

```csharp
using System.Text.Json.Nodes;
using Shapez2Automation;

AutomationSessionClient client = AutomationSessionClient.Open(
    runDirectory, bridgeRoot, remainingProbeBudget, allowWrite: true);

JsonObject accepted = await client.SendAsync("create_fixture_batch",
    new Dictionary<string, string> {
        ["fixturesJson"] = fixtureBatchJson,
        ["confirmCreate"] = "true"
    }, TimeSpan.FromSeconds(45));
string commandId = accepted["id"]?.GetValue<string>()
    ?? throw new InvalidDataException("accepted command omitted its original ID");
JsonObject observed = await client.ObserveOperationAsync(commandId, TimeSpan.FromSeconds(45));
JsonObject placement = await client.PlaceBlueprintAsync(
    new BlueprintPlacementRequest(blueprintPath, null, 12010, 12010, 0),
    TimeSpan.FromSeconds(60));
```

- `Open` binds process, bridge instance, and save UUID from `session.json`; clients omit `allowWrite`, `expectedBridgeInstanceId`, and `expectedSavegameUuid` from parameter dictionaries while keeping explicit command confirmations such as `confirmCreate=true`.
- All calls share `remainingProbeBudget`; timed-out writes remain bound to their original command ID with `unknown` state until observed via `ObserveOperationAsync` without re-sending mutations.
- Cancellation aborts client waiting only and never rolls back submitted native actions.
