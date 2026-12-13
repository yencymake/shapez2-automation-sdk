# Contributor & Agent Guide

## Repository Scope & Entry Points

- `shapez2-automation-sdk` provides the Shapez 2 automation toolkit: the in-game bridge mod (`Shapez2AutomationBridge`), optional pre-load mod gate (`Shapez2AutomationModGate`), standalone .NET Client SDK (`Shapez2Automation.Sdk`), Session & Probe Orchestration SDK (`Shapez2Automation.Session`), zero-dependency in-game Provider SDK (`Shapez2Automation.Contracts`), C# CLI, canonical Runner, tooling, stdio MCP server, Native Simulation Reference, JSON schemas, and xUnit test suite.
- The bridge only discovers, invokes, waits on, and verifies existing game or registered provider capabilities. Consumer-specific algorithms, custom payloads, and performance policies belong outside this repository.
- Start by reading [`docs/README.md`](docs/README.md) and [`docs/current.md`](docs/current.md). Authoritative references:
  - Protocol & wire contracts: [`docs/guides/automation-bridge-protocol.md`](docs/guides/automation-bridge-protocol.md)
  - Write-path authority: [`docs/internal/automation-control-authority.md`](docs/internal/automation-control-authority.md)
  - Module boundaries: [`docs/internal/project-split.md`](docs/internal/project-split.md)
  - Planned work: [`docs/guides/automation-bridge-roadmap.md`](docs/guides/automation-bridge-roadmap.md)
- Root [`README.md`](README.md) is the single public source for release packaging; `build-release` copies it to `docs/automation-bridge-readme.md` inside release ZIPs.

## Pure C#/.NET Toolchain & Verification Commands

- All development, tests, validation, packaging, and helper scripts use pure C#/.NET. Do not add Python files or invoke Python from tooling or workflows.
- For logged subprocess execution with explicit working directory, timeout seconds, and process manifests, use `Shapez2AutomationTooling exec`.
- Game lifecycle orchestration must use the canonical Runner or public `Shapez2Automation.Session` preserved-owner semantics rather than wrapping an entire game run inside a short-lived `exec` call.

```powershell
dotnet build Shapez2AutomationSdk.Portable.sln
dotnet test Shapez2AutomationSdk.Portable.sln --filter "Category!=GameDependent"
dotnet run --project tools/Shapez2AutomationTooling -- start
dotnet run --project tools/Shapez2AutomationTooling -- check
dotnet run --project tools/Shapez2AutomationTooling -- verify
dotnet run --project tools/Shapez2AutomationTooling -- pack-nuget
dotnet run --project tools/Shapez2AutomationTooling -- build-release
```

- `start` prints read-only working-tree status and next steps.
- `check` runs builds, schema/link validation, offline xUnit tests (`Shapez2Automation.Sdk.Tests`), and scenario dry-run validation.
- `verify` runs the full offline + game-DLL-dependent gate (including `[Trait("Category", "GameDependent")]` bridge installation checks, MCP smoke tests, and native simulation replay).

## Safety & Architecture Boundaries

- Default to offline verification. Live game runs must use the canonical Runner against an isolated fixed test save (`test-save.txt`); never rename or overwrite user saves to fit tooling.
- Write commands require `targetTestSaveLoaded=true`, `writeCommandsAllowed=true`, and explicit `--allow-write` / `allowWrite=true`; destructive commands require their own confirmation flags.
- New bridge capabilities must reuse native game events/controllers or registered provider services. Do not invent synthetic game behavior, silent fallbacks, guessed configurations, or forced successes.
- Keep responsibilities modular: avoid accumulating unrelated logic in `AutomationBridge.cs` or Runner `Program.cs` (see [`docs/internal/maintenance-backlog.md`](docs/internal/maintenance-backlog.md)).
- Always report the exact verification tier performed; offline builds, schema checks, and dry-runs do not constitute live in-game verification.

## Documentation & Cleanup Rules

- Keep documentation synchronized when changing protocol contracts, installation, safety rules, or packaging: update the English primary guide in `docs/guides/`, its Simplified Chinese mirror in `docs/zh-CN/guides/`, [`docs/current.md`](docs/current.md), and [`CONTRIBUTING.md`](CONTRIBUTING.md) as needed.
- Tests, tooling, and temporary scripts must track run-scoped files, processes, and leases and clean them up on both normal exit and failure paths without touching unrelated external state.
