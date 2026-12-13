**English** | [简体中文](../zh-CN/guides/native-sdk-reference.md)

# Native Simulation Reference

Runs Shapez 2 native simulation components deterministically against fixed inputs and DAG update order, inspecting admissions, digest snapshots, and final state without launching the game or installing the bridge mod. Game logic comes from your locally installed Shapez 2 DLLs; topology setup, stepping, assertions, and reports live in this repository.

## Quick Start

Requires this repository, the .NET 9 SDK, and `SPZ2_PATH` pointing to your matching Shapez 2 `shapez 2_Data/Managed` directory (auto-discovered when running via `Shapez2AutomationTooling verify`). Both loaded assembly MVIDs and on-disk SHA-256 hashes are verified before execution.

```powershell
dotnet run --project tools/Shapez2NativeSdkReference -- verify artifacts/my-sdk-check
dotnet run --project tools/Shapez2NativeSdkReference -- replay artifacts/my-sdk-check/phase-119.spec.json artifacts/my-sdk-check/phase-119.replay.json
```

Inspect `summary.json`, `audit.json`, and each `*.spec.json` / `*.replay.json` pair (`admissions`, `digest`, and `finalState` are compared with zero tolerance). Wrap long runs with the [C# Toolchain](csharp-toolchain.md) logger. Each replay output captures provenance (`specSha256` plus `name`, `mvid`, `loadedSha256`, and `installedSha256` for all four audited game assemblies).

## Commands

Prefix: `dotnet run --project tools/Shapez2NativeSdkReference --` (`--help` lists options):

| Subcommand | Purpose |
| --- | --- |
| `verify OUT_DIR` | Runs built-in offline gates, emitting audit reports, replay specs, and .NET cost samples |
| `audit OUT` | Writes version-bound assembly, type, and method evidence |
| `suite CAPTURE OUT_DIR` | Generates & validates scenarios from `fixtures/native-sdk/native-sdk-path.json` captures |
| `replay SPEC OUT` | Replays a single `suite` or `verify` scenario spec |
| `calibrate OUT` | Collects standalone .NET timing samples for fixed operation families |
| `compare-cost DOTNET MONO MODEL` | Fits a cost model from paired .NET/Mono samples and verifies holdouts |
| `predict-cost MODEL FAMILY ITERATIONS` | Queries qualified cost ranges from a fitted model |

Exit codes: `0` success, `1` error/validation failure, `2` `compare-cost` wrote a model with at least one failed family holdout check.

## Library Boundary

Core native simulation graphs and replay live in [`src/Shapez2Automation.NativeSdk/Shapez2Automation.NativeSdk.csproj`](../../src/Shapez2Automation.NativeSdk/Shapez2Automation.NativeSdk.csproj) (`namespace Shapez2Automation.NativeSdk`), referenced cleanly by `Shapez2NativeSdkReference`. Generic modules hold no third-party feature mod names, external codec adapters, or domain policies (see [`project-split.md`](../internal/project-split.md)).

## Evidence Tiers & Version Rules

- **Assembly audit**: SHA-256 and MVID equality for the four audited game assemblies, plus publicizer, method IL, and reference signatures.
- **Offline behavior**: Zero-tolerance execution across 12 baseline phase, stall, upgrade, mixed-shape, non-empty resume, and starvation specs at 119/61 Hz.
- **Cost samples (v2)**: Recorded in native `Ticks`, `Steps`, `StepRateRaw=37800`, `9604980000 ticks/s` using optimized builds (`DOTNET_TieredCompilation=0` for .NET); Mono hosts plug in via `Runner -SessionProbeProject`. `Shapez2NativeSdkReference` runs from source checkouts only and is omitted from runtime release ZIPs; current fingerprints live in [`current.md`](../current.md).
