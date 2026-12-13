# Project Scope and Module Boundaries

`shapez2-automation-sdk` independently builds, verifies, and publishes the Shapez 2 automation SDK suite for mod authors (including the in-game bridge mod `Shapez2AutomationBridge`, Client/Session SDKs, Provider SDK, CLI, Runner, MCP server, and native simulation reference), with no dependencies on external consumer source code or tooling.

| Module | Responsibility |
| --- | --- |
| `src/Shapez2AutomationBridge` | In-game microkernel runtime (`AutomationBridge.cs`), declarative command router and write gates (`Core/`), general domain modules (`Modules/`), experimental diagnostics and observation probes (`Diagnostics/`), and unified `Shapez2AutomationBridge` directories (`Boot/`, `Transport/`, `Compatibility/`, `Contracts/`, `Adapters/`) |
| `src/Shapez2AutomationModGate` | Optional lightweight pre-load gate mod using `MonoMod.RuntimeDetour` to skip specified local or Steam Workshop mods before assembly load (`disabled-mods.txt` / launch flags / mod manager toggle UI) without moving directories or unsubscribing |
| `src/Shapez2Automation.Sdk` | Standalone .NET Client SDK: `AutomationBridgeClient`, typed `BridgeResponse` / `BridgeStateSnapshot`, `IBridgeCommandSender` / `ISessionAwareCommandSender`, domain-grouped `Shapez2AutomationSdk`, and offline mod catalog helpers (`GameModCatalog`, `ModStateProbe`, `GameLaunchArguments`; see [`docs/guides/mod-toggle.md`](../guides/mod-toggle.md)) |
| `src/Shapez2Automation.Session` | Standalone .NET session orchestration and Runner probe SDK: `AutomationSessionManager`, `AutomationSessionClient`, `AutomationSessionScope`, `SessionProbeContext`, session journaling, and async operation observation |
| `src/Shapez2Automation.Cli` | Lightweight CLI entrypoint and option parser delegating to `Shapez2Automation.Sdk` and `Shapez2Automation.Session` |
| `src/Shapez2Automation.Contracts` | Zero-external-DLL in-game Provider SDK: BCL registry (`FeatureServiceRegistry.cs`) and declarative host, descriptor builders, and bounded idempotency ledger (`FeatureServiceSdk.cs`) |
| `src/Shapez2Automation.NativeSdk` | Standalone `net9.0` native simulation SDK library (`Shapez2Automation.NativeSdk.csproj`): native simulation graph, deterministic replay, and shared source contracts |
| `tools/Shapez2NativeSdkReference` | Standalone offline entrypoint for native simulation reference, assembly auditing, generic fixtures, and cost calibration |
| `tools/Shapez2AutomationRunner` | Game launch/shutdown, fixed test save readiness, and generic scenario execution |
| `tools/Shapez2AutomationTooling` | Build, validation, logged subprocess host, installation/restoration, and release package gates |
| `tools/Shapez2AutomationMcp` | Stdio MCP server wrapper invoking `Shapez2Automation.Sdk` in-process for bridge commands/resources and calling the C# CLI only for local compound workflows |
| `tests/Shapez2Automation.Sdk.Tests` | Standard xUnit test suite: offline protocol/SDK/CLI/MCP/package fixtures (runnable without game DLLs via `Category!=GameDependent`) plus `[Trait("Category", "GameDependent")]` bridge installation/loopback tests |
| `schemas`, `fixtures`, `samples` | Protocol schemas, bounded test fixtures, and runnable C# / JSON samples |

The bridge only discovers, invokes, and verifies existing game or provider capabilities. Providers own their business actions, payloads, virtual port semantics, and postconditions; the bridge does not duplicate provider algorithms or installation flows. Continuous desktop event policies and performance comparison policies belong to test callers.

In-repo source references must stay inside this checkout; game SDK assemblies are resolved via project declarations, and production bridge DLLs reject undeclared dependencies and fixture-extension builds. Target test save names come from an explicit local profile rather than repository constants.

Generic acceptance covers protocol contracts, accurate targeting and write authorization, native completion, undo/cleanup, and required regressions. Small native fixtures and generic provider contracts suffice to verify public interfaces; consumer-specific scenarios are outside this repository's default gate.
