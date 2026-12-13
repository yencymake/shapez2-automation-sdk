## Summary

<!-- Briefly describe what changed and why. -->

## Related Issue

<!-- Closes #... -->

## Verification Checklist

- [ ] `dotnet build Shapez2AutomationSdk.Portable.sln` passed
- [ ] `dotnet test Shapez2AutomationSdk.Portable.sln --filter "Category!=GameDependent"` passed
- [ ] `dotnet run --project tools/Shapez2AutomationTooling -- toolchain-check` and `validate` passed (pure C#/.NET only; no Python dependencies)
- [ ] `dotnet run --project tools/Shapez2AutomationTooling -- verify` passed (if modifying bridge/game-dependent behavior on Windows)
- [ ] Live fixed-save smoke run performed via `Shapez2AutomationRunner` (if applicable; state verification tier clearly)
- [ ] Documentation synchronized (`README.md`, `README.zh-CN.md`, `docs/guides/`, `docs/zh-CN/`, `docs/current.md` as applicable)
