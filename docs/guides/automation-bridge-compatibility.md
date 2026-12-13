**English** | [简体中文](../zh-CN/guides/automation-bridge-compatibility.md)

# Compatibility & Migration Guide

## Blueprint Copy/Paste Migration

Platform copy/paste exposes only `copy-selection` and `paste-selection --token TOKEN`. Both commands use native session-internal blueprints without touching the OS clipboard; `paste-selection` requires the `data.blueprintToken` returned by `copy-selection`. Legacy `internal/clipboard` commands have been removed and must not be relied upon. Player hotkeys and persistent user preferences remain untouched. See [clipboard-free platform copy/paste](internal-blueprint-copy-paste.md) for version audits and bounds.

## Current Versions

- Mod version: `0.1.0`
- CLI version: `0.1.0`
- SDK / Session / Contracts NuGet version: `0.1.0`
- Protocol version: `1`
- Bridge Mod ID: `local.Shapez2AutomationBridge` (ModGate ID: `local.Shapez2AutomationModGate`)

## Shapez 2 & Shapez Shifter Baseline

Current `manifest.json` declarations:

- `GameVersionSupportRange = "*"`
- Shapez Shifter dependency: `steam:3542611357`, `1.2.*`
- MonoMod.RuntimeDetour dependency: `steam:3542712030`, `>=25.2.3` (declared by both `Shapez2AutomationBridge` and `Shapez2AutomationModGate`)
- `AffectsSaveGames = false`
- `DisablesAchievements = false`

The project is in `0.1.0` early-adopter preview: Windows is the primary runtime for the in-game mods and Runner (while the pure .NET SDK, Session SDK, CLI, MCP, and offline xUnit tests build and run cross-platform). Out of 71 production bridge commands, 44 are marked `stable` and 27 are `experimental`.

Always verify `AffectsSaveGames = false` holds before publishing a release.

When running alongside other mods, check co-existence rules and affected command boundaries in [bridge compatibility boundary](../internal/bridge-compatibility-boundary.md#using-the-bridge-alongside-other-mods).

General manifest support does **not** grant placement controller compatibility across un-audited game updates. `confirm-blueprint-placement-at-coordinate` relies on an explicit compatibility profile enforcing game `version` metadata, executable/assembly SHA-256 hashes, `ProductVersion`, and native tracker/processor structural gates; see [native placement compatibility](../internal/native-placement-compatibility.md) and [bridge compatibility boundary](../internal/bridge-compatibility-boundary.md).

## Protocol Versioning Policy

`protocolVersion` increments only on breaking changes to the external JSON contract. Non-breaking changes that keep `protocolVersion = 1` include:

- Adding new commands
- Adding optional parameters
- Adding response `data` fields
- Adding `capabilities` metadata or categories

Breaking changes that require bumping `protocolVersion`:

- Removing response envelope fields
- Changing field types
- Weakening or altering write-gate semantics
- Changing an existing command's `phase`, `requiresWrite`, or `destructive` policy

## Supported Entry Points

CLI entry point:

```powershell
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj --
```

MCP stdio wrapper entry point:

```powershell
dotnet run --project .\tools\Shapez2AutomationMcp\Shapez2AutomationMcp.csproj
```
