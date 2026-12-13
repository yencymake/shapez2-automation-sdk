# Shapez2Automation.Contracts.Sources

Zero-dependency, source-only in-game Provider SDK (`netstandard2.1`, C# 9 BCL-only) for Shapez 2 mods that expose optional automation services and logical virtual I/O ports through `Shapez2AutomationBridge`.

> **Unofficial Project Notice**: Not affiliated with, endorsed by, or sponsored by tobspr Games. Shapez 2 is a trademark of tobspr Games. This package contains no Shapez 2 game files or assemblies and adds no runtime DLL dependencies to your mod.

## Installation

```powershell
dotnet add package Shapez2Automation.Contracts.Sources --version 0.1.0
```

Installing this development-dependency package compiles `FeatureServiceRegistry.cs` and `FeatureServiceSdk.cs` directly into your mod assembly without adding a third-party runtime DLL dependency.

## Quick Start

```csharp
using Shapez2Automation.Contracts;

var host = new FeatureServiceHost(
    serviceId: "example.provider",
    displayName: "Example Provider");

host.UseBuiltInOperationStatus();
host.AddAction(
    actionId: "ping",
    description: "Check provider availability",
    mutatesState: false,
    handler: request => FeatureInvocationResponse.Succeeded(
        new FeatureJsonObject().Set("pong", true)));

FeatureServiceRegistrationHandle handle = host.Register();
```

## Safety Model

Providers own their own domain validation, idempotent operation ledgers, and state checks. Automation writes are only permitted by the bridge when the configured fixed test save (`test-save.txt`) is loaded and the caller explicitly authorizes writes.

## Documentation

- [Repository Overview](https://github.com/yencymake/shapez2-automation-sdk/blob/main/README.md)
- [Feature Services Guide](https://github.com/yencymake/shapez2-automation-sdk/blob/main/docs/guides/feature-services.md)
- [Automation Control Authority](https://github.com/yencymake/shapez2-automation-sdk/blob/main/docs/internal/automation-control-authority.md)
- [FeatureProviderSample](https://github.com/yencymake/shapez2-automation-sdk/tree/main/samples/csharp/FeatureProviderSample)
- [MIT License](https://github.com/yencymake/shapez2-automation-sdk/blob/main/LICENSE)
