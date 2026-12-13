# Contributing to Shapez 2 Automation SDK

Thank you for your interest in contributing to `shapez2-automation-sdk`.

## Priority Areas

- File-based bridge protocol (`schemas/shapez2-automation/`) and write-safety gates
- `Shapez2Automation.Sdk`, `Shapez2Automation.Session`, and `Shapez2Automation.Contracts`
- C# CLI (`Shapez2Automation.Cli`), Runner (`Shapez2AutomationRunner`), and stdio MCP server (`Shapez2AutomationMcp`)
- Cross-platform offline xUnit tests (`tests/Shapez2Automation.Sdk.Tests`) and isolated package validation
- English primary documentation (`README.md`, `docs/guides/`) and Simplified Chinese mirrors (`README.zh-CN.md`, `docs/zh-CN/`)

## Core Rules

1. **Pure C#/.NET Toolchain**: All build, test, validation, packaging, and helper tools must use pure C#/.NET. Do not add Python scripts or invoke Python from workflows or tooling.
2. **Safety Gates**: Mutating bridge commands must require `targetTestSaveLoaded=true`, `writeCommandsAllowed=true`, and explicit `allowWrite=true`; destructive commands must declare `destructive=true` and require explicit confirmation parameters.
3. **Native Authority**: Reuse existing game events/controllers or registered provider services rather than reimplementing game behavior or adding silent fallbacks (see [`docs/internal/automation-control-authority.md`](docs/internal/automation-control-authority.md)).
4. **Protocol & Doc Sync**: Register every new bridge command in `capabilities`, document it in [`docs/guides/automation-bridge-protocol.md`](docs/guides/automation-bridge-protocol.md), and keep English guides and `docs/zh-CN/` mirrors synchronized.

## Verification Before Opening a PR

Run the portable cross-platform suite (works without a Shapez 2 installation):

```powershell
dotnet build Shapez2AutomationSdk.Portable.sln
dotnet test Shapez2AutomationSdk.Portable.sln --filter "Category!=GameDependent"
dotnet run --project tools/Shapez2AutomationTooling -- toolchain-check
dotnet run --project tools/Shapez2AutomationTooling -- validate
```

On Windows with Shapez 2 installed, run the full verification gate:

```powershell
dotnet run --project tools/Shapez2AutomationTooling -- verify
```

See the full guides for details:
- English: [`docs/guides/automation-bridge-contributing.md`](docs/guides/automation-bridge-contributing.md)
- 简体中文: [`docs/zh-CN/guides/automation-bridge-contributing.md`](docs/zh-CN/guides/automation-bridge-contributing.md)
