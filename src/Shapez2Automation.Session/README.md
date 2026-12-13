# Shapez2Automation.Session

Session lifecycle, journaling, and probe orchestration SDK (`net8.0` / `net9.0`) for `Shapez2AutomationBridge`, built on top of [`Shapez2Automation.Sdk`](https://github.com/yencymake/shapez2-automation-sdk/blob/main/src/Shapez2Automation.Sdk/README.md).

> **Unofficial Project Notice**: Not affiliated with, endorsed by, or sponsored by tobspr Games. Shapez 2 is a trademark of tobspr Games. This package contains no Shapez 2 game files or assemblies; launching or managing live game sessions requires a local checkout of `shapez2-automation-sdk` (with `Shapez2AutomationRunner` / `Shapez2AutomationTooling`) and a legitimately owned copy of Shapez 2.

## Installation

```powershell
dotnet add package Shapez2Automation.Session --version 0.1.0
```

## Quick Start

```csharp
using Shapez2Automation;

await using AutomationSessionScope session = await AutomationSessionManager.PrepareScopeAsync(
    new SessionPrepareOptions
    {
        LaunchGame = true,
        AllowWrite = true
    });

DoctorReport doctor = (await session.Sdk.Meta.GetDoctorAsync()).RequireData();
```

For external probe executables launched by `Shapez2AutomationRunner`, use `SessionProbeContext.FromArgs(args)` to bind the active session journal, write authorization, and observation deadline.

## Safety Model

Session preparation validates the isolated fixed test save configured in `Shapez2AutomationBridge/test-save.txt` and enforces write-gate and preserved-owner cleanup semantics. Never run write automation against real player saves.

## Documentation

- [Repository Overview](https://github.com/yencymake/shapez2-automation-sdk/blob/main/README.md)
- [Session Probe & Runner Guide](https://github.com/yencymake/shapez2-automation-sdk/blob/main/docs/guides/session-probe-runner.md)
- [Test Save Profile](https://github.com/yencymake/shapez2-automation-sdk/blob/main/docs/guides/test-save-profile.md)
- [SessionProbeSample](https://github.com/yencymake/shapez2-automation-sdk/tree/main/samples/csharp/SessionProbeSample)
- [MIT License](https://github.com/yencymake/shapez2-automation-sdk/blob/main/LICENSE)
