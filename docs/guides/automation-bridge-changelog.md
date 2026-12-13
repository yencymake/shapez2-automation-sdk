**English** | [简体中文](../zh-CN/guides/automation-bridge-changelog.md)

# Automation Bridge Changelog

## 0.1.0 (2026-12-13) — Initial Public Preview

- **File-Based Command/Response Bridge (`Shapez2AutomationBridge`)**: Local file transport under the Shapez 2 persistent data folder (`Shapez2AutomationBridge`) with strict fixed-test-save (`test-save.txt`) write gates and explicit confirmation flags for destructive commands.
- **Standalone .NET Client SDK (`Shapez2Automation.Sdk`)**: Cross-platform `net8.0`/`net9.0` client covering all 71 production bridge commands across 9 typed domains (`Meta`, `Islands`, `Buildings`, `Blueprints`, `Viewport`, `Graphics`, `Features`, `Diagnostics`, `Ui`), typed snapshot DTOs (`BridgeResponse<TData>`, `IslandBatchSnapshot`, `RuntimeConditionsSnapshot`, `IslandOriginLookupResult`, `BuildingConfigurationSnapshot`, `PortFlowSnapshot`, `PortFlowObservationStatus`), `IAsyncDisposable` managed scopes, `FixtureBatchBuilder` / `LayoutPlanBuilder`, offline mod catalog helpers, and launch argument builders.
- **Session & Probe Orchestration SDK (`Shapez2Automation.Session`)**: `AutomationSessionManager`, `AutomationSessionClient`, `AutomationSessionScope`, and `SessionProbeContext` for bounded journaled game sessions and external `.NET` probes integrating with `Shapez2AutomationRunner`.
- **Zero-Dependency Provider SDK (`Shapez2Automation.Contracts.Sources`)**: Source-linked BCL-only `FeatureServiceRegistry.cs` and `FeatureServiceSdk.cs` (`FeatureServiceHost`, `FeatureJsonObject`, `FeatureIoSnapshotBuilder`, bounded idempotency ledger, and `UseBuiltInOperationStatus()`).
- **C# CLI (`Shapez2Automation.Cli`)**: Companion `shapez2-automation` CLI for diagnostics, workflows, scripting, and offline local mod toggling (`mods-list` / `mods-enable` / `mods-disable` / `mods-snapshot` / `mods-restore`).
- **Optional Pre-Load Mod Gate (`Shapez2AutomationModGate`)**: Lightweight mod with a native `HUDToggleControl` switch on `HUDModMenuEntry` supporting automatic game-language selection (English, Simplified Chinese, Traditional Chinese) to skip disabled local or Steam Workshop mods before assembly load.
- **Stdio MCP Server (`Shapez2AutomationMcp`)**: Lightweight stdio MCP wrapper supporting `NDJSON` and `Content-Length` framing via in-process `Shapez2Automation.Sdk`.
- **Runner, Tooling & Native Simulation Reference**: Canonical lifecycle launcher (`Shapez2AutomationRunner`, defaulting to `Background` launch mode with opt-in `--skip-main-menu`), C# validation and packaging gates (`Shapez2AutomationTooling`), and headless native simulator replay (`Shapez2NativeSdkReference`).
- **Schemas, Tests, Samples & Packaging**: JSON schemas (`schemas/shapez2-automation/`), offline xUnit test suite (`Shapez2Automation.Sdk.Tests`), runnable C# samples (`samples/csharp/`), 3 NuGet packages (`pack-nuget`), and standalone release ZIP packaging (`build-release`).
- **Experimental Capabilities**: 27 of the 71 production bridge commands remain `experimental` (including coordinate blueprint placement, building configuration/layout edits, I/O snapshots, and feature service delegation) while 44 are `stable`.
