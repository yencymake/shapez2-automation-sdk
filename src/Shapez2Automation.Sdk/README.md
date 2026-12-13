# Shapez2Automation.Sdk

Standalone .NET Client SDK (`net8.0` / `net9.0`) for communicating with the Shapez 2 in-game automation bridge (`Shapez2AutomationBridge`).

> **Unofficial Project Notice**: Not affiliated with, endorsed by, or sponsored by tobspr Games. Shapez 2 is a trademark of tobspr Games. This package contains no Shapez 2 game files or assemblies; a legitimately owned copy of Shapez 2 with the bridge mod installed is required for live game automation.

## Installation

```powershell
dotnet add package Shapez2Automation.Sdk --version 0.1.0
```

To drive bounded game sessions and Runner probes, also install [`Shapez2Automation.Session`](https://github.com/yencymake/shapez2-automation-sdk/blob/main/src/Shapez2Automation.Session/README.md).

## Quick Start

```csharp
using Shapez2Automation;

Shapez2AutomationSdk sdk = Shapez2AutomationSdk.ConnectDefault();
DoctorReport doctor = (await sdk.Meta.GetDoctorAsync()).RequireData();
IReadOnlyList<IslandSummary> islands = await sdk.Islands.ListAllAsync();

if (doctor.TargetTestSaveLoaded && doctor.WriteCommandsAllowed)
{
    var writeSdk = sdk.WithWriteAuthorization(true);
    await using GraphicsSettingsScope gfx = await writeSdk.Graphics.EnterMinimalScopeAsync();
    // Graphics quality is automatically restored when exiting the scope.
}
```

## Safety Model

Write commands are denied unless the isolated fixed test savegame configured in `Shapez2AutomationBridge/test-save.txt` is currently loaded and the caller explicitly authorizes writes (`WithWriteAuthorization(true)` / `allowWrite=true`). Do not run write automation against real player saves.

## Documentation

- [Repository Overview](https://github.com/yencymake/shapez2-automation-sdk/blob/main/README.md)
- [Bridge Installation Guide](https://github.com/yencymake/shapez2-automation-sdk/blob/main/docs/guides/automation-bridge-install.md)
- [Usability & Workflows](https://github.com/yencymake/shapez2-automation-sdk/blob/main/docs/guides/usability-workflows.md)
- [Protocol Reference](https://github.com/yencymake/shapez2-automation-sdk/blob/main/docs/guides/automation-bridge-protocol.md)
- [C# Samples](https://github.com/yencymake/shapez2-automation-sdk/tree/main/samples/csharp)
- [MIT License](https://github.com/yencymake/shapez2-automation-sdk/blob/main/LICENSE)
