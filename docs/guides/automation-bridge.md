**English** | [简体中文](../zh-CN/guides/automation-bridge.md)

# Automation Bridge Guide

Shapez 2 Automation SDK provides the in-game file-command bridge mod, cross-platform .NET Client and Session SDKs, C# CLI, canonical Runner, stdio MCP server, and release tooling. The bridge focuses strictly on discovering, invoking, awaiting, and verifying native game and optional feature-provider capabilities rather than owning domain-specific algorithms.

For session preparation/recovery, declarative matrices, multi-building layout plans, blueprints, and I/O observation, see [Usability Workflows](usability-workflows.md).

Clipboard-free platform copy/paste uses experimental `copy-selection` and `paste-selection --token TOKEN`; see [Clipboard-Free Platform Copy/Paste](internal-blueprint-copy-paste.md). Linear global conveyor-speed testing uses the fixed-save fixture `set-research-level-fixture --research-id LRUGlobalSpeed --level <tier> --allow-write --confirm-research-fixture` (no currency spent or saved; callers must restore the original tier afterward).

## File-Based Transport

Default transport directory on Windows:

```text
%USERPROFILE%\AppData\LocalLow\tobspr Games\shapez 2\Shapez2AutomationBridge
```

- `state.json`: Bridge process heartbeat and current game session phase snapshot.
- `inbox/*.cmd`: Atomic `key=value` command files written by clients.
- `outbox/*.json`: JSON response envelopes (`protocolVersion`, `id`, `op`, `ok`, `errorCode`, `message`, `data`, and structured `failure` on rejection).
- `processed/*.cmd`: Archived processed command files.

Automated callers should evaluate `ok` and `errorCode` programmatically and reserve `message` for human diagnostics.

## Common Entry Points

```powershell
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- next-step
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- doctor
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- capabilities --summary
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- definition-status --filter Sandbox
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- place-fixture-island --dry-run --x 12000 --y 12000
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- viewport-snapshot
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- smoke
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- version
```

## Safety Boundaries & Runtime Diagnostics

- **Double write gate**: Mutating commands require both the configured fixed test save in `test-save.txt` to be loaded and `allowWrite=true` on the request; destructive operations require dedicated confirmation parameters. Never run write automation against real player saves.
- `delete-building-action` additionally requires `confirmDeleteBuilding=true` (`--confirm-delete-building`) and verifies disappearance via a follow-up runtime snapshot.
- `place-fixture-island` uses the native blueprint placement chain from caller-supplied building definitions and coordinates; `definition-status` and `building-definition-status` enumerate registered definitions read-only without hardcoding third-party mod IDs.
- `building-runtime-snapshot` is an experimental read-only point-in-time diagnostic querying placed buildings by `definitionFilter` or `islandId`. It reports configuration scalars, simulation state, audited connector bindings, native `NextLane` reference edges (for audited assembly MVIDs), and `BeltPathLane` slot counts (`beltPathPhysicalSlotCount`) without attaching runtime hooks or mutating state. `traversalIndex` does not represent simulation update order.

```powershell
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- building-runtime-snapshot --definition-filter Belt --limit 40
```

> **History note**: Legacy heavy MVID-bound simulation detour traces (`stacker_hook_trace`, `platform_lane_event_trace`, `native_lane_fault_watch`) have been permanently removed from the core bridge, SDK, and CLI (original source remains in Git commits `c123ebe` / `1fd48a5`).

- `viewport-snapshot` reads camera/viewport coordinates; only restore with `focus-position` when `captureWithinTolerance=true`.
- `confirm-blueprint-placement-at-coordinate` activates only when the game version, placer controller, and processor structure pass an audited compatibility profile (see [`native-placement-compatibility.md`](../internal/native-placement-compatibility.md)).

## Verification & Runner Entry Points

```powershell
dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- check
dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- verify
dotnet run --project .\tools\Shapez2AutomationRunner\Shapez2AutomationRunner.csproj -- session-ready -Build -KeepGameOpen
```

On Windows, Runner defaults to `Background` launch mode (pass `-LaunchMode Foreground` or alias `Steam` when foreground UI is required). See [Graphics Settings](graphics-settings.md), [Fixed Test Save Profile](test-save-profile.md), and [Batch Operations](batch-operations.md) for related workflows.
