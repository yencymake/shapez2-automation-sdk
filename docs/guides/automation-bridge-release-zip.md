**English** | [简体中文](../zh-CN/guides/automation-bridge-release-zip.md)

# Release ZIP Manifest

Target archive name:

```text
Shapez2AutomationBridge-0.1.0.zip
```

The packager bundles the production Bridge and ModGate mods, all 3 NuGet packages, standalone `sdk/` and `session/` project sources, `cli/` (full sources plus prebuilt Release binaries), `mcp/`, schemas, C# samples, and English/Chinese documentation. Run `Shapez2AutomationTooling verify-release ABSOLUTE_ZIP` to validate CLI/MCP builds and handshakes completely outside the repository without installing mods or launching the game (`verify-release-cli` checks CLI build/version only).

## Required Contents

```text
Shapez2AutomationBridge-0.1.0/
  LICENSE
  README.md
  README.zh-CN.md
  mod/
    Shapez2AutomationBridge.dll
    manifest.json
  mod-gate/
    Shapez2AutomationModGate.dll
    manifest.json
  contracts/
    FeatureServiceRegistry.cs
    FeatureServiceSdk.cs
  nuget/
    Shapez2Automation.Sdk.0.1.0.nupkg
    Shapez2Automation.Session.0.1.0.nupkg
    Shapez2Automation.Contracts.Sources.0.1.0.nupkg
  sdk/
    Shapez2Automation.Sdk.csproj
    Shapez2AutomationPaths.cs
    Shapez2AutomationSdk.cs
    AutomationBridgeClient.cs
    BridgeResponse.cs
    AtomicFilePublication.cs
    Models/
      SdkModels.cs
      SdkRequestBuilders.cs
    Scopes/
      SdkScopes.cs
  session/
    Shapez2Automation.Session.csproj
    AutomationSession*.cs
    AutomationSessionScope.cs
    AutomationWorkflowFailure.cs
    OwnedGameExitWaiter.cs
    SessionSnapshot.cs
    WorkflowTransport.cs
  mcp/
    Shapez2AutomationMcp.csproj
    Program.cs
    Program.FeatureServices.cs
    Program.GraphicsSettings.cs
  cli/
    Shapez2Automation.Cli.csproj
    AutomationCliHost.cs
    AutomationCli.Diagnostics.cs
    AutomationCli.Options.cs
    Program.cs
    bin/Release/net9.0/*
  docs/
    automation-bridge-readme.md
    README.md
    guides/*
    zh-CN/*
    internal/*
  schemas/
    shapez2-automation/*.schema.json
  samples/
    fixture-batch.json
    session-matrix.json
    test-save.txt
    csharp/
      DirectClientSample/
      SessionProbeSample/
      FeatureProviderSample/
```

## Excluded Paths

- `artifacts/`, `tmp/`, `scratch/`
- `bin/`, `obj/` (except `cli/bin/Release/net9.0/*` prebuilt CLI runtime files)
- `__pycache__/` and root-level `tmp_*.json`

## Pre-Release Verification

```powershell
dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- verify
dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- build-release
```

Release notes must state: **Write commands are intended strictly for the fixed automation test savegame configured in `test-save.txt`.**
