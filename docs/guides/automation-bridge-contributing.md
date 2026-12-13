**English** | [简体中文](../zh-CN/guides/automation-bridge-contributing.md)

# Contributing Guide

## Scope

Contributions focused on the core automation bridge and public SDKs are prioritized:

- File-based bridge protocol and JSON schemas
- `Shapez2Automation.Sdk`, `Shapez2Automation.Session`, and `Shapez2Automation.Contracts`
- C# CLI and stdio MCP wrapper
- Generic offline scenario, fixture, and xUnit verification coverage
- Release gates and bilingual documentation (English primary + `docs/zh-CN/` Chinese mirror)
- Write-safety gates and isolated candidate/package validation

## Development Rules

- Any new bridge command must be registered in `capabilities` and documented in the protocol reference.
- Mutating commands must require `allowWrite`; destructive commands must declare `destructive=true` and explicit confirmation flags.
- New Runner scenarios must pass `Shapez2AutomationTooling validate` and `Shapez2AutomationRunner dry-run`.
- AI/MCP-facing commands should provide compact/summary output modes to keep token usage low.
- All build, test, validation, and helper scripts use pure C#/.NET; do not introduce Python scripts or dependencies.

## Verification Gates

Run before committing changes:

```powershell
dotnet build .\Shapez2AutomationSdk.Portable.sln
dotnet test .\Shapez2AutomationSdk.Portable.sln --filter "Category!=GameDependent"
dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- verify
```

On machines without a local Shapez 2 installation (including Linux/macOS), use `Shapez2AutomationSdk.Portable.sln`, multi-target SDK builds (`-p:MultiTargetSdk=true`), and the cross-platform checks in [`.github/workflows/ci.yml`](../../.github/workflows/ci.yml) to verify the SDK, Session SDK, CLI, MCP, and offline xUnit suite. Game-dependent live smoke runs must be recorded separately via the canonical Runner and never replace offline gates.

## Documentation Sync

- **Core features & protocol**: Update [`automation-bridge.md`](automation-bridge.md), [`automation-bridge-protocol.md`](automation-bridge-protocol.md), and [`automation-ai-skill.md`](automation-ai-skill.md) along with their [`docs/zh-CN/guides/`](../zh-CN/guides/automation-bridge.md) mirrors.
- **Release & packaging docs**: Update [`../../README.md`](../../README.md), [`../../README.zh-CN.md`](../../README.zh-CN.md) (`build-release` generates `docs/automation-bridge-readme.md` in the ZIP from root `README.md`), [`automation-bridge-release.md`](automation-bridge-release.md), [`automation-bridge-install.md`](automation-bridge-install.md), [`automation-bridge-compatibility.md`](automation-bridge-compatibility.md), [`automation-bridge-known-limitations.md`](automation-bridge-known-limitations.md), and [`automation-bridge-changelog.md`](automation-bridge-changelog.md).
