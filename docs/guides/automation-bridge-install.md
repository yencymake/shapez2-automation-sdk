**English** | [简体中文](../zh-CN/guides/automation-bridge-install.md)

# Installation Guide

Regular builds output to `<repository>/artifacts/build-candidate/Shapez2AutomationBridge/` and never touch your installed game `mods/` directory. Use `Shapez2AutomationTooling install-bridge` for explicit, reversible installation (see [Usability Workflows](usability-workflows.md)).

A bridge-only deployment installs the captured Bridge DLL and `manifest.json` alongside matching CLI/MCP binaries from the same build, without building or swapping any feature provider mod. `Shapez2Automation.Sdk` and `Shapez2Automation.Session` reside purely on the client side, so client updates do not require redeploying the in-game bridge DLL unless protocol commands changed. Always verify SHA-256 hashes after deployment.

Optional feature provider mods remain independent: after updating the bridge and CLI/MCP, query `feature-services` to inspect active providers and instances. Providers link the zero-dependency source registry `FeatureServiceRegistry.cs` rather than referencing bridge runtime assemblies (see [Feature Services](feature-services.md)).

## Reversible Baseline Restoration

```text
dotnet run --project tools/Shapez2AutomationTooling -- restore-bridge --installation-run ABS_INSTALLATION_RUN --confirm-restore
```

`install-bridge` records a `schemaVersion=2` installation receipt (`installation.json`) holding byte-exact copies and SHA-256 hashes of both the previous and newly installed DLL/`manifest.json` pairs, guarded by a target operation lock. Restoration refuses missing receipts, corrupted backups, hash mismatches, or active game processes without overwriting unknown changes.

## Compatibility & Configuration Notes

- Production builds and release packages **exclude** cumulative generator quota hooks (`EnableFixtureExtensions=true` builds exclusively to `artifacts/build-fixture/Shapez2AutomationBridge/` and is rejected by `install-bridge` and `build-release`).
- Before first launch with write automation, create `<SPZ2_PERSISTENT>/Shapez2AutomationBridge/test-save.txt` containing the single-line exact display name of your test save (see [Fixed Test Save Profile](test-save-profile.md)). Missing configuration keeps write gates closed; edits require restarting the game.
- Clipboard-free platform copy/paste and coordinate blueprint placement enforce audited game assembly MVID/structural gates. Successful build or install does not prove runtime readiness; always refresh `capabilities` and write gates (see [Clipboard-Free Copy/Paste](internal-blueprint-copy-paste.md)).

## Prerequisites

- Shapez 2 (currently audited: `1.3.0-rc1`)
- Shapez Shifter `1.2.*` (`steam:3542611357`)
- MonoMod.RuntimeDetour `>=25.2.3` (`steam:3542712030`, shared by `Shapez2AutomationBridge` and `Shapez2AutomationModGate`)
- .NET 9 SDK (see root `global.json`; `Shapez2Automation.Sdk` and `Shapez2Automation.Session` also multi-target `net8.0;net9.0`)

### Build Environment Variables (When Building Mods Directly)

Building `Shapez2AutomationBridge.csproj`, `Shapez2AutomationModGate.csproj`, or `Shapez2NativeSdkReference` directly uses four MSBuild environment variables (`Shapez2AutomationTooling check/verify/build-release` and `Runner -Build` auto-discover standard Windows Steam/LocalLow paths when unset):

| Variable | Purpose | Typical Windows Example |
| --- | --- | --- |
| `SPZ2_PATH` | Shapez 2 managed assembly folder | `...\SteamLibrary\steamapps\common\shapez 2\shapez 2_Data\Managed` |
| `SPZ2_SHIFTER` | Full path to `ShapezShifter.dll` | `...\workshop\content\2162800\3542611357\ShapezShifter.dll` |
| `SPZ2_WORKSHOP_CONTENT` | Steam Workshop App `2162800` folder | `...\SteamLibrary\steamapps\workshop\content\2162800` |
| `SPZ2_PERSISTENT` | Shapez 2 persistent data directory | `%USERPROFILE%\AppData\LocalLow\tobspr Games\shapez 2` |

Portable .NET projects (`Shapez2AutomationSdk.Portable.sln` covering the SDK, Session SDK, CLI, MCP, xUnit tests, and samples) require none of these variables and build cross-platform without Shapez 2 installed.

## Installing the In-Game Mods

Build `Shapez2AutomationBridge`:

```powershell
dotnet build .\src\Shapez2AutomationBridge\Shapez2AutomationBridge.csproj -p:EnableFixtureExtensions=false
```

Install `Shapez2AutomationBridge.dll` and `manifest.json` from `<repository>/artifacts/build-candidate/Shapez2AutomationBridge/` into your Shapez 2 `mods/Shapez2AutomationBridge/` folder (prefer `Shapez2AutomationTooling install-bridge`).

To toggle Workshop or local mods cleanly during testing without moving folders or unsubscribing, optionally build or deploy `Shapez2AutomationModGate` from `mod-gate/` (`artifacts/build-candidate/Shapez2AutomationModGate/`, see [Mod Toggle & ModGate](mod-toggle.md)):

```powershell
dotnet build .\src\Shapez2AutomationModGate\Shapez2AutomationModGate.csproj
```

## CLI, Tooling & MCP Setup

From a source checkout (in an extracted release ZIP, run `dotnet run --project cli -- version` or `dotnet run --project mcp`):

```powershell
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- version
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- next-step
dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- verify
```

Start the stdio MCP server:

```powershell
dotnet run --project .\tools\Shapez2AutomationMcp\Shapez2AutomationMcp.csproj
```

Example local MCP client registration:

```toml
[mcp_servers.shapez2_automation]
command = 'dotnet'
args = ['run', '--project', '<repo-root>\tools\Shapez2AutomationMcp\Shapez2AutomationMcp.csproj']
startup_timeout_sec = 30
```

## Bridge Directory & Post-Install Verification

Default transport root:

```text
%USERPROFILE%\AppData\LocalLow\tobspr Games\shapez 2\Shapez2AutomationBridge
```

Contents: `state.json`, `inbox/*.cmd`, `outbox/*.json`, and `processed/*.cmd`. Override with CLI `--root` or `SHAPEZ2_AUTOMATION_ROOT`.

Verify installation:

```powershell
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- launch-status
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- next-step
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- capabilities --summary --stability stable
```

On Windows, [`session-prepare --launch`](usability-workflows.md#sessions-and-manual-handoff) defaults to `Background` launch through the active Steam client (pass `--launch-mode Foreground` when foreground UI is required). Run `Shapez2AutomationTooling verify` before packaging or releasing.
