**English** | [简体中文](README.zh-CN.md)

# Shapez 2 Automation SDK

> **Unofficial Project Notice**: Not affiliated with, endorsed by, or sponsored by tobspr Games. Shapez 2 is a trademark of tobspr Games. This repository does not distribute any Shapez 2 game files or assemblies; a legitimately owned copy of Shapez 2 is required to build or run the in-game mods.

Shapez 2 Automation SDK (`shapez2-automation-sdk`) is a standalone developer SDK and automation toolkit for Shapez 2 mod authors. It includes the in-game bridge mod (`Shapez2AutomationBridge`), optional pre-load mod gate (`Shapez2AutomationModGate`), standalone .NET Client SDK (`Shapez2Automation.Sdk`), Session & Probe Orchestration SDK (`Shapez2Automation.Session`), zero-dependency in-game Provider SDK (`Shapez2Automation.Contracts`), C# CLI, Runner, tooling, stdio MCP server, Native Simulation Reference, schemas, xUnit test suite, and C# samples. The project is fully usable with or without an optional feature provider mod installed.

See [project split](docs/internal/project-split.md) for ownership boundaries and [current status](docs/current.md) for the latest verification baseline.

## Maturity, Platform & Compatibility Scope

- **Release status**: `0.1.0` early-adopter preview. The standalone .NET Client/Session SDK, Provider SDK, CLI, MCP server, and offline validation gates are feature-complete for preview adoption; 44 of 71 production bridge commands are marked `stable`, while 27 remain `experimental` (including coordinate blueprint placement, building configuration/layout edits, I/O snapshots, and feature service delegation).
- **Platform support**:
  - **Windows** is the primary supported runtime for the in-game bridge mod, Runner, `Background` game launch, and default path discovery (`%USERPROFILE%\AppData\LocalLow\tobspr Games\shapez 2\Shapez2AutomationBridge`).
  - **Linux / macOS**: `Shapez2AutomationSdk.Portable.sln` (`Shapez2Automation.Sdk`, `Shapez2Automation.Session`, `Shapez2Automation.Contracts.Sources`, `Shapez2Automation.Cli`, `Shapez2AutomationMcp`, `Shapez2Automation.Sdk.Tests`, and C# samples) builds cross-platform on .NET 8/9 without a Shapez 2 installation, and can connect to an explicit `--root` / `SHAPEZ2_AUTOMATION_ROOT` directory.
- **Tested game & mod baseline**:
  - Shapez 2 `1.3.0-rc1` (Unity `6000.3.28f1`)
  - Shapez Shifter (`steam:3542611357`, `1.2.*`)
  - MonoMod.RuntimeDetour (`steam:3542712030`, `>=25.2.3`)
  - Native coordinate placement and MVID-bound diagnostic hooks fail closed on un-audited game updates until a new compatibility profile is audited (see [compatibility](docs/guides/automation-bridge-compatibility.md) and [native placement compatibility](docs/internal/native-placement-compatibility.md)).
- **Test coverage scope**:
  - **Offline portable suite (`Shapez2AutomationSdk.Portable.sln --filter "Category!=GameDependent"`)**: `15` xUnit `[Fact]` tests covering client SDK contracts and all 9 typed domains, session lifecycle/process-identity and probes, Provider SDK contracts, CLI entrypoints and strict exit codes, `ModGate` / boot policies, atomic file publication, and isolated package builds (runs cross-platform with no game installation).
  - **Game-dependent & live coverage**: `Shapez2AutomationTooling verify` adds `1` `[Trait("Category", "GameDependent")]` bridge installation/loopback suite on Windows, plus MCP smoke tests and offline native simulation replay. Full end-to-end in-game behavior is verified separately via the canonical Runner against an isolated `test-save.txt` savegame.

## What It Provides

- **File-based Command/Response Bridge**: Local command/response transport under the Shapez 2 persistent data folder (`Shapez2AutomationBridge`) with strict fixed-test-save write gates.
- **Standalone .NET Client SDK (`src/Shapez2Automation.Sdk`)**:
  - `Shapez2AutomationPaths.ResolveDefaultBridgeRoot` / `ResolveSdkRepoRoot` & `Shapez2AutomationSdk.ConnectDefault(...)`
  - `AutomationBridgeClient` (fallback polling, `EvaluateLocalHealth`, `SendBatchAsync`, `SendAndWaitAsync`)
  - `Shapez2AutomationSdk` covering all 71 production bridge commands across 9 typed domains (`Meta`, `Islands`, `Buildings`, `Blueprints`, `Viewport`, `Graphics`, `Features`, `Diagnostics`, `Ui`), strongly typed snapshot DTOs (`BridgeResponse<TData>`, `IslandBatchSnapshot`, `RuntimeConditionsSnapshot`, `IslandOriginLookupResult`, `BuildingConfigurationSnapshot`, `PortFlowSnapshot`, `PortFlowObservationStatus`), automatic `ListAllAsync` pagination, session-reconciled `*AndWaitAsync` helpers, `FixtureBatchBuilder` / `LayoutPlanBuilder`, and `WithTelemetry`
  - `IAsyncDisposable` managed scopes (`GraphicsSettingsScope`, `PortFlowObservationScope`, `PlacementObservationScope`, `BlueprintPreviewScope`)
  - Offline mod catalog & launch argument helpers (`GameModCatalog`, `ModStateProbe`, `GameLaunchArguments`)

- **Session & Probe Orchestration SDK (`src/Shapez2Automation.Session`)**:
  - `AutomationSessionManager`, `AutomationSessionClient`, `AutomationSessionScope` & `SessionProbeContext` (bounded in-process journaled sessions and external `.NET` probe bootstrapper integrating with `Shapez2AutomationRunner`)
- **Zero-Dependency In-Game Provider SDK (`src/Shapez2Automation.Contracts`)**: Source-linked BCL-only `FeatureServiceRegistry.cs` + `FeatureServiceSdk.cs` (`FeatureServiceHost`, `FeatureJsonObject`, `FeatureIoSnapshotBuilder`, bounded idempotency ledger, and `UseBuiltInOperationStatus()`).
- **C# CLI (`src/Shapez2Automation.Cli`)**: Companion command-line tool (`shapez2-automation`) for diagnostics, workflows, scripting, and offline local mod toggling (`mods-list` / `mods-enable` / `mods-disable` / `mods-snapshot` / `mods-restore`).
- **Pre-Load Mod Gate (`src/Shapez2AutomationModGate`)**: Optional lightweight mod (`mod-gate/` in release ZIPs) with a native `HUDToggleControl` multi-language UI toggle (English, Simplified Chinese, Traditional Chinese) that skips disabled local or Steam Workshop mods before assembly load without moving folders, unsubscribing, or triggering missing-mod popups.
- **MCP Server (`tools/Shapez2AutomationMcp`)**: Stdio MCP wrapper supporting both `NDJSON` and `Content-Length` framing, executing bridge commands and resources directly in-process via `Shapez2Automation.Sdk`.
- **Runner, Tooling & Native Simulation Reference**: Canonical lifecycle launcher (`tools/Shapez2AutomationRunner`), release/validation gate (`tools/Shapez2AutomationTooling`), and headless native simulator replay (`tools/Shapez2NativeSdkReference`).

## Quick Start

### 1. .NET SDK (Recommended for Automation Authors)

Reference `src/Shapez2Automation.Sdk/Shapez2Automation.Sdk.csproj` (and optionally `src/Shapez2Automation.Session/Shapez2Automation.Session.csproj` when driving bounded game sessions), or pack and consume the local NuGet packages (`Shapez2Automation.Sdk`, `Shapez2Automation.Session`, and `Shapez2Automation.Contracts.Sources`) from `artifacts/nuget/` or an extracted release ZIP's `nuget/` directory:

```powershell
dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- pack-nuget --output .\artifacts\nuget
dotnet nuget add source .\artifacts\nuget --name shapez2-automation-local
dotnet add package Shapez2Automation.Sdk --version 0.1.0
```

```csharp
using Shapez2Automation;

Shapez2AutomationSdk sdk = Shapez2AutomationSdk.ConnectDefault();
DoctorReport doctor = (await sdk.Meta.GetDoctorAsync()).RequireData();
IReadOnlyList<IslandSummary> islands = await sdk.Islands.ListAllAsync();

if (doctor.TargetTestSaveLoaded && doctor.WriteCommandsAllowed)
{
    var writeSdk = sdk.WithWriteAuthorization(true);
    await using GraphicsSettingsScope gfx = await writeSdk.Graphics.EnterMinimalScopeAsync();
    // Graphics quality is automatically restored when exiting the scope.
}
```

See runnable C# templates under [`samples/csharp/`](samples/csharp/DirectClientSample/Program.cs) (`DirectClientSample`, `SessionProbeSample`, `FeatureProviderSample`).

### 2. C# CLI & Runner

Install the mod DLL and `manifest.json` into the Shapez 2 mods directory (see [installation](docs/guides/automation-bridge-install.md)), configure `Shapez2AutomationBridge/test-save.txt`, and run:

```powershell
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- next-step
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- doctor
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- capabilities --summary --stability stable
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- place-fixture-island --dry-run --x 12000 --y 12000 --building SandboxItemProducerDefaultInternalVariant:0:0:0:0 --building TrashDefaultInternalVariant:2:0:0:0 --building-resource-item 1:CuCuCuCu
```

On Windows, Runner, acceptance harnesses, and `session-prepare --launch` default to `Background` launch mode (pass `-LaunchMode Foreground` / `--launch-mode Foreground` when a foreground window is explicitly needed; see [usability workflows](docs/guides/usability-workflows.md)). For test launches in `Background` mode, pass `--skip-main-menu` / `-SkipMainMenu` (or `SessionPrepareOptions.SkipMainMenu = true`) as an explicit opt-in to skip the main menu background map and load the configured `test-save.txt` save directly; normal gameplay launches without `--spz2-direct-load-test-save` do not install the boot hook.

```powershell
dotnet run --project .\tools\Shapez2AutomationRunner\Shapez2AutomationRunner.csproj -- list-scenarios
dotnet run --project .\tools\Shapez2AutomationRunner\Shapez2AutomationRunner.csproj -- session-ready -Build -KeepGameOpen
dotnet run --project .\tools\Shapez2AutomationRunner\Shapez2AutomationRunner.csproj -- fixture-smoke -Build
dotnet run --project .\tools\Shapez2AutomationRunner\Shapez2AutomationRunner.csproj -- dry-run .\tools\Shapez2AutomationRunner\scenarios\fixture-smoke.json
```

### 3. MCP Server (AI Clients)

```powershell
dotnet run --project .\tools\Shapez2AutomationMcp\Shapez2AutomationMcp.csproj
```

From an extracted standalone ZIP (`LICENSE`, `mod/`, `mod-gate/`, `nuget/`, `sdk/`, `session/`, `cli/`, `mcp/`, `contracts/`, `docs/`, `schemas/`, `samples/`), run `dotnet run --project cli -- version` or `dotnet run --project mcp` (requires .NET 9). Recommended low-token AI call order:

```text
next-step -> doctor -> capabilities --summary -> preflight -> write -> verify
```

When a run fails, generate a diagnostics directory:

```powershell
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- failure-bundle --label my-case
```

## Building From Source

- **Pure .NET SDK, CLI, MCP & Samples (no game installation required)**:

```powershell
dotnet build .\Shapez2AutomationSdk.Portable.sln
dotnet test .\Shapez2AutomationSdk.Portable.sln --filter "Category!=GameDependent"
dotnet build .\src\Shapez2Automation.Sdk\Shapez2Automation.Sdk.csproj -p:MultiTargetSdk=true
dotnet build .\src\Shapez2Automation.Session\Shapez2Automation.Session.csproj -p:MultiTargetSdk=true
```

- **Full Solution (includes in-game mods `Shapez2AutomationBridge` / `Shapez2AutomationModGate` and native audit tools)**:
  - Open `Shapez2AutomationSdk.sln` or run `Shapez2AutomationTooling check`, which auto-discovers standard Windows Steam/LocalLow paths and sets `SPZ2_PATH`, `SPZ2_SHIFTER`, `SPZ2_WORKSHOP_CONTENT`, and `SPZ2_PERSISTENT` when unset (see [installation](docs/guides/automation-bridge-install.md) for manual configuration).
  - Building `Shapez2AutomationBridge` or `Shapez2AutomationModGate` directly outputs to `artifacts/build-candidate/` and never mutates your installed game `mods/` directory.

## Safety Model

Write commands are denied unless the configured fixed automation test save (`Shapez2AutomationBridge/test-save.txt`) is loaded and the caller explicitly passes `allowWrite=true`. Destructive commands require additional confirmation parameters. Dry-run/preflight commands do not mutate game state. Do not run write automation against real saves.

## Feature & Workflow Guides

| Area | Summary | Documentation |
| --- | --- | --- |
| Usability & Workflows | Local help, strict exit codes, candidate builds, session recovery, matrices, layout plans, I/O | [usability workflows](docs/guides/usability-workflows.md) |
| Native Simulation Reference | Offline assembly audit and deterministic native simulator replay without launching the game | [native simulation reference](docs/guides/native-sdk-reference.md) |
| Feature Services (Provider SDK) | Optional mod-owned actions, bounded idempotency ledger, and logical virtual ports | [feature services](docs/guides/feature-services.md) |
| Session Probes & Runner | `AutomationSessionManager`, `AutomationSessionClient`, `session-run --probe`, and launch policies | [session probe and client](docs/guides/session-probe-runner.md) |
| Batch Operations | Native group deletion, fixture batch creation with completion observation, snapshots, UI buttons | [batch operations](docs/guides/batch-operations.md) |
| Building Editing & Acceptance | In-island configuration/edit actions and isolated fixture-extension acceptance | [building editing](docs/guides/building-editing.md), [paired acceptance](docs/internal/building-acceptance.md) |
| Blueprint Copy/Paste | Clipboard-free session-token platform copy/paste via native events | [native internal blueprint copy/paste](docs/guides/internal-blueprint-copy-paste.md) |
| Graphics Settings | Read-only quality snapshot, native minimal preset, whitelisted edits, and Runner restoration | [graphics settings](docs/guides/graphics-settings.md) |
| Mod Toggle & Launch Args | Offline `mods-list` / `mods-enable` / `mods-disable` / `mods-snapshot` / `mods-restore` for local mods (Workshop state is read-only), and verbatim `--game-arg` launch pass-through | [mod toggle](docs/guides/mod-toggle.md) |
| Protocol & AI Guide | Wire envelope, control paths, runtime snapshot bounds, and MCP wrapper tools | [protocol](docs/guides/automation-bridge-protocol.md), [AI workflow](docs/guides/automation-ai-skill.md), [test save profile](docs/guides/test-save-profile.md) |

> **Runtime Diagnostics Note**: Experimental `building-runtime-snapshot` provides bounded single-session read-only diagnostics. See [protocol bounds](docs/guides/automation-bridge-protocol.md).

## Release Gate & Packaging

Before publishing or packaging, run the full C#-only verification gate (Python is not required):

```powershell
dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- check
dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- verify
dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- pack-nuget
dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- build-release
```

See [C# toolchain](docs/guides/csharp-toolchain.md) for active toolchain rules.

## Contributing & Security

- Contribution guidelines and verification gates: [`CONTRIBUTING.md`](CONTRIBUTING.md) (full developer guide: [contributing guide](docs/guides/automation-bridge-contributing.md)).
- Security policy and write-safety scope: [`SECURITY.md`](SECURITY.md).

## License

Licensed under the [MIT License](LICENSE).
