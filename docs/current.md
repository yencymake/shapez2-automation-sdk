# Current Status

## Active Baseline (`0.1.0` Preview)

- **Command Surface**: `71` production bridge commands (`44` `stable`, `27` `experimental`) across 9 typed domains (`Meta`, `Islands`, `Buildings`, `Blueprints`, `Viewport`, `Graphics`, `Features`, `Diagnostics`, `Ui`).
- **Tested Game & Mod Baseline**: Shapez 2 `1.3.0-rc1` (Unity `6000.3.28f1`), Shapez Shifter (`steam:3542611357`, `1.2.*`), and MonoMod.RuntimeDetour (`steam:3542712030`, `>=25.2.3`).
- **Pre-Load Mod Gate**: `Shapez2AutomationModGate` provides a native `HUDToggleControl` switch on `HUDModMenuEntry` with automatic game-language selection (English default, Simplified Chinese, Traditional Chinese).
- **Documentation**: Bilingual structure with English primary docs ([`README.md`](../README.md), [`docs/README.md`](README.md), `docs/guides/*.md`) and a Simplified Chinese mirror (`README.zh-CN.md`, `docs/zh-CN/`).

## Verification Baseline

- **Offline Portable Build & Tests** (no game install required):
  - `Shapez2AutomationSdk.Portable.sln` builds cross-platform on Windows and Linux.
  - `Shapez2Automation.Sdk` and `Shapez2Automation.Session` build with zero warnings under `-p:MultiTargetSdk=true` (`net8.0;net9.0`).
  - `dotnet test Shapez2AutomationSdk.Portable.sln --filter "Category!=GameDependent"` runs 15 xUnit `[Fact]` tests covering client SDK contracts, session orchestration and process-identity checks, provider contracts, CLI entrypoints/strict exit codes, `ModGate` policy, atomic file publication, and isolated package verification.
- **Full C# Verification & Packaging Gates** (Windows with game assemblies):
  - `Shapez2AutomationTooling verify` covers offline xUnit suites, `[Trait("Category", "GameDependent")]` bridge installation checks, schema/link validation, MCP smoke tests, and native simulation replay.
  - `pack-nuget` produces all 3 `.nupkg` packages (`Shapez2Automation.Sdk`, `Shapez2Automation.Session`, `Shapez2Automation.Contracts.Sources`); `build-release` / `verify-release` / `verify-release-cli` verify standalone ZIP compilation and MCP framing outside the repo.
- **Live Fixed-Save Smoke Status**:
  - Live fixed-save checks are run separately via the canonical Runner (`Background` launch mode) against an isolated `test-save.txt` savegame, covering `doctor`, `capabilities`, read/write SDK domains, `--skip-main-menu` direct boot opt-in, `Shapez2AutomationModGate` hook registration, and clean `session-close` / `session-audit` teardown.
  - **Pending live/manual checks**: Re-running the fixed-save live smoke suite against Shapez 2 `1.3.0-rc1` (offline builds and game-assembly `verify` checks pass on `1.3.0-rc1`), and visual layout review of the cloned native `HUDToggleControl` switch inside the in-game main-menu Mods screen.

## Entry Points

- Read-only status & next steps: `dotnet run --project tools/Shapez2AutomationTooling -- start`
- Offline build, schema/link checks, and tests: `dotnet run --project tools/Shapez2AutomationTooling -- check`
- Full verification gate (including `Category=GameDependent`): `dotnet run --project tools/Shapez2AutomationTooling -- verify`
- Isolated mod deployment & restore: `install-bridge` / `restore-bridge` (see [installation](guides/automation-bridge-install.md) and [mod toggle](guides/mod-toggle.md))

## History & Roadmap

- Historical milestones and breaking-change migration notes: [`guides/automation-bridge-changelog.md`](guides/automation-bridge-changelog.md)
- Planned follow-up work: [`guides/automation-bridge-roadmap.md`](guides/automation-bridge-roadmap.md)
