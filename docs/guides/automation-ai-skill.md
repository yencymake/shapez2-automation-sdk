**English** | [简体中文](../zh-CN/guides/automation-ai-skill.md)

# AI Agent & MCP Usage Guide

This guide defines a low-token, zero-leak interaction sequence for AI coding assistants and autonomous agents using `shapez2-automation-sdk` (see [Automation Bridge Guide](automation-bridge.md) and [Protocol Specification](automation-bridge-protocol.md) for complete reference).

## Safety & Reliability Rules

- **Structured failure envelopes**: Failed responses include `failure.reasonCode`, `category`, `nextAction`, `retryable`, and `writeOutcome`. If a write times out or returns `unknown`, keep the original `operationId` and query `operation-status`—never blindly replay mutating commands.
- **Double write gate**: Only issue `--allow-write` commands when `doctor` reports `targetTestSaveLoaded=true` and `writeCommandsAllowed=true`, and include operation-specific confirmations for destructive commands. Main-menu `sessionReady=true` does not authorize writes.
- **Choose native control paths**: Prefer `game-event` or `game-controller` commands over workarounds; no desktop OS keyboard/mouse injection exists. `fixture-only` builds test fixtures only; optional feature mod actions go through [Feature Mod Services](feature-services.md).
- **Windows launch defaults**: `session-prepare --launch` and Runner default to `Background` launch mode (pass `--skip-main-menu` / `-SkipMainMenu` for fast test-save direct boot without affecting normal play, or `--launch-mode Foreground` when foreground UI is required).

## Recommended Low-Token Call Order

```text
next-step -> doctor -> capabilities --summary -> preflight -> write -> verify
```

1. `dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- next-step` — reads local `launch-status` first and returns one concrete action.
2. `dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- doctor` — confirms `phase`, `targetTestSaveLoaded`, `writeCommandsAllowed`, and English `recommendations`.
3. Query `capabilities --summary` (optionally `--category` / `--stability`) before requesting full parameter schemas.
4. For multi-island workflows or repeated calls, see [Batch Operations](batch-operations.md) and prefer referencing `Shapez2Automation.Sdk` in C# over spawning CLI processes per step.
5. For controlled A/B mod tests, use `mods-snapshot` -> `mods-disable` -> `mods-restore` or `Shapez2AutomationModGate` (see [Mod Toggling & ModGate](mod-toggle.md)).
6. Use `focus-island-screenshot --view-preset single-platform` for top-down north-up verification captures (and `platform-interaction` zoom before interactive UI selection).
7. On failure, run `failure-bundle --label my-case` (unless Runner is actively `running` with a live `runnerPid`) to inspect `doctor`, recent responses, and logs in one bundle.

## Stdio MCP Server (`tools/Shapez2AutomationMcp`)

Supports both `Content-Length` headers and line-delimited `NDJSON` framing, dispatching directly through `Shapez2Automation.Sdk` in-process:

```powershell
dotnet run --project .\tools\Shapez2AutomationMcp\Shapez2AutomationMcp.csproj
```

First-class tools: `shapez2_automation_doctor`, `shapez2_automation_runtime_conditions_snapshot`, `shapez2_automation_graphics_settings`, `shapez2_automation_feature_*`, `shapez2_automation_launch_status`, `shapez2_automation_list_commands`, `shapez2_automation_next_step`, `shapez2_automation_run_command`, `shapez2_automation_latest_failure`, `shapez2_automation_smoke`, `shapez2_automation_failure_bundle`, `shapez2_automation_cleanup_bridge_files`, `shapez2_automation_list_islands`, `shapez2_automation_island_batch_snapshot`, `shapez2_automation_blueprint_inspect`, `shapez2_automation_blueprint_export`, `shapez2_automation_building_io_snapshot`, `shapez2_automation_session_status`, `shapez2_automation_session_audit`.

Read-only resources: `shapez2://automation/state`, `shapez2://automation/commands`, `shapez2://automation/doctor`, `shapez2://automation/latest-failure`, `shapez2://automation/artifacts/recent`.

## Runner Scenarios & Timeout Scaling

```powershell
dotnet run --project .\tools\Shapez2AutomationRunner\Shapez2AutomationRunner.csproj -- list-scenarios
dotnet run --project .\tools\Shapez2AutomationRunner\Shapez2AutomationRunner.csproj -- fixture-smoke -Build -StatusPath <abs-status-path>
```

On slower machines or large saves, increase `-TimeoutScale` rather than modifying code. Runner sends `open_test_save` once and monitors readiness strictly read-only.
