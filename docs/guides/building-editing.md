**English** | [简体中文](../zh-CN/guides/building-editing.md)

# Building Editing & Generator Quotas

These commands are currently `experimental`; offline builds and SDK fixture checks do not substitute for in-game verification.

## Reading & Updating Building Configurations

```text
building-configuration --building-id ID
set-building-configuration --building-id ID --property NAME --value TEXT --expected-value OLD --dry-run
set-building-configuration --building-id ID --property NAME --value TEXT --expected-value OLD --allow-write
```

`building-configuration` returns `building` (including the `editToken` required for geometry mutations), `before.configurationType`, `before.properties`, and valid options. Unconfigurable buildings report `supported=false` and unknown configuration types fail explicitly without guessing fields. All seven native `IBuildingConfiguration` implementations are supported:

| Configuration Type | `property` | Accepted `value` |
| --- | --- | --- |
| Shape Producer | `shapeCode` | Shape hash accepted by the active factory (empty clears selection) |
| Fluid Producer | `fluidColor` | Mode fluid color code (e.g., `r`; response enumerates allowed values) |
| Label | `text` | Exact string preserving spaces/newlines (up to 512 chars) |
| Button | `toggleState` | `true` / `false` |
| Constant Signal | `signal` | `null`, `conflict`, 32-bit int, `color-r`, or shape hash |
| Comparator | `comparison` | `Equal`, `GreaterEqual`, `Greater`, `Less`, `LessEqual`, `NotEqual` |
| Global Signal Receiver | `randomGoalIndex` | Valid zero-based random-goal channel index |

Writes invoke the same setters used by the native inspector sidebar and do not enter the undo stack; `expected-value` must match the canonical current value (use `--value-json` / `--expected-value-json` if a value begins with `--`).

## In-Island Add, Move, Rotate, Replace & Delete

```text
edit-building --action add --island-id ID --definition DEFINITION --x X --y Y --z Z --rotation 0 --dry-run
edit-building --action move --building-id ID --expected-edit-token TOKEN --x X --y Y --z Z --dry-run
edit-building --action rotate --building-id ID --expected-edit-token TOKEN --rotation 1 --dry-run
edit-building --action replace --building-id ID --expected-edit-token TOKEN --definition DEFINITION --dry-run
edit-building --action delete --building-id ID --expected-edit-token TOKEN --dry-run
```

Replace `--dry-run` with `--allow-write --confirm-edit` when ready (`rotation` is absolute `0..3`; `move` accepts optional `--island-id` to move across islands). All mutations run through `ActionModifyBuildings.IsPossible` and `PlayerActionManager.TryExecuteActionImmediate` without force-placing or clearing obstacles:

- `move` and `rotate` preserve configuration and simulation state via native undo serialization.
- `replace` applies the new definition's default native configuration and simulation state.
- `delete` and `replace` record native undo actions reversible via `undo-player-action`; partial native failures return diagnostics without implicit rollback.

## Cumulative Output Quotas (Isolated Test Builds Only)

> Default production bridge DLLs and release packages **exclude** generator quota hooks (calls return `test-build-required`). Quotas exist only in explicit isolated test builds (`dotnet build src/Shapez2AutomationBridge -p:EnableFixtureExtensions=true`, output `artifacts/build-fixture/Shapez2AutomationBridge/`, `buildProfile=fixture-extensions`), which are rejected by `install-bridge` and `build-release`.

```text
generator-quota --building-id ID --action set --quantity 100 --unit items --allow-write
generator-quota --building-id ID --action set --quantity 1.25 --unit liters --allow-write
generator-quota --building-id ID --action status
generator-quota --building-id ID --action clear --allow-write
```

- Shapes count newly produced items added after `set`; fluids count exact native `FluidUnit` deliveries (`38419920000 units/L`).
- An active quota must be cleared with `clear` before re-setting; `status.bindingValid` detects external object replacement.
- Quota hooks bind strictly to audited generator and fluid supply/take MVID/IL signatures, are never persisted into save files, and unregister cleanly on `clear`, session switch, or unload.

## Offline Verification

`verify` and `Shapez2BuildingAcceptance` validate input contracts (`BuildingEditInputFixtures`), real CLI argument serialization (`BuildingEditCliFixtures`), seven configuration adapters + quota replay (`Shapez2NativeSdkReference`), and game DLL MVID/IL audits (`Shapez2BuildingConfigurationAudit`). See [`building-acceptance.md`](../internal/building-acceptance.md).
