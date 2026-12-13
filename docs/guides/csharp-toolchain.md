**English** | [简体中文](../zh-CN/guides/csharp-toolchain.md)

# C# Toolchain Policy

All build, validation, test, packaging, and automation helper workflows in this repository use pure C#/.NET (without Python or external shell wrappers), and development builds stay isolated from the live game `mods/` directory.

## Isolated Build Outputs

- `Shapez2AutomationBridge` compiles to `artifacts/build-candidate/Shapez2AutomationBridge/`.
- `Shapez2AutomationModGate` compiles to `artifacts/build-candidate/Shapez2AutomationModGate/`.
- Isolated fixture-extension test builds (`-p:EnableFixtureExtensions=true`) output to `artifacts/build-fixture/Shapez2AutomationBridge/` and are rejected by both `install-bridge` and `build-release`.

## Core Developer Commands

```powershell
dotnet build .\Shapez2AutomationSdk.Portable.sln
dotnet test .\Shapez2AutomationSdk.Portable.sln --filter "Category!=GameDependent"
dotnet run --project .\tools\Shapez2AutomationTooling -- start
dotnet run --project .\tools\Shapez2AutomationTooling -- check
dotnet run --project .\tools\Shapez2AutomationTooling -- verify
dotnet run --project .\tools\Shapez2AutomationTooling -- pack-nuget
dotnet run --project .\tools\Shapez2AutomationTooling -- build-release
```

- Cross-platform development without Shapez 2 installed runs `Shapez2AutomationSdk.Portable.sln` and `Category!=GameDependent` xUnit tests.
- Full tooling and `Shapez2NativeSdkReference` automatically detect standard Windows Steam and LocalLow installations.
- Explicit installation and rollback use `install-bridge --candidate ABS_DLL --artifacts ABS_FRESH_DIR --confirm-install` and `restore-bridge --installation-run ABS_RUN_DIR --confirm-restore`, preserving captured original backups and hashes.
- Skill verification and backup use `verify-skill ABS_SKILL_DIR` and `backup-skill ABS_SKILL_DIR ABS_FRESH_BACKUP_DIR`.

## Logged Subprocess Host & No-Python Gate

Wrap long-running non-game commands (such as `verify` or `build-release`) with the C# logged subprocess host:

```powershell
dotnet run --project tools/Shapez2AutomationTooling -- exec --cwd <repo-root> --timeout 300 --log <repo-root>\artifacts\my-run\verify.log -- dotnet run --no-build --project tools/Shapez2AutomationTooling -- verify
```

- Arguments pass directly via `ArgumentList` without shell expansion, and `.process.json` records wrapper/owner PIDs, timeout, exit code, elapsed time, and termination source.
- **Never wrap a running game session with `exec`**: game lifecycle management must use the canonical Runner or `Shapez2Automation.Session` retained-owner semantics.
- `CSharpToolchainPolicy` runs during `check` and `verify`, failing immediately if any active `.py` files, Python dependency manifests, or Python subprocess invocations appear in the active tree.
