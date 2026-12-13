**English** | [简体中文](../zh-CN/guides/automation-bridge-release.md)

# Release Packaging & Pre-Release Gates

The release packager reads production builds from isolated candidate directories (`Shapez2AutomationBridge.dll` and `Shapez2AutomationModGate.dll`) and bundles prebuilt Release CLI bits, full CLI/MCP source, `Sdk`/`Session`/`Contracts` NuGet packages, standalone SDK and Session sources, JSON schemas, compilable C# samples, and bilingual documentation (see [Usability Workflows](usability-workflows.md)). Packaging never mutates installed game directories.

Production candidates and `-p:EnableFixtureExtensions=true` test builds use separate output and `obj` folders; `build-release`, `verify-release`, and `install-bridge` inspect DLL metadata and reject any assembly containing fixture-extension hooks.

Optional feature services ship zero-dependency source contracts (`contracts/FeatureServiceRegistry.cs` and `contracts/FeatureServiceSdk.cs`) with no extra runtime DLL dependencies. Out-of-repo package verification ensures CLI and MCP commands operate cleanly even without any feature provider mod installed.

Developer-only tooling (`Shapez2AutomationTooling`, `Shapez2AutomationRunner`, and `Shapez2NativeSdkReference`) remains in the full source checkout and is intentionally omitted from lightweight standalone runtime ZIPs.

## Standalone Package Structure

See [`automation-bridge-release-zip.md`](automation-bridge-release-zip.md) for the exact manifest:

```text
Shapez2AutomationBridge-<version>/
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
    Shapez2Automation.Sdk.<version>.nupkg
    Shapez2Automation.Session.<version>.nupkg
    Shapez2Automation.Contracts.Sources.<version>.nupkg
  sdk/
    Shapez2Automation.Sdk.csproj
    ...
  session/
    Shapez2Automation.Session.csproj
    ...
  mcp/
    Shapez2AutomationMcp.csproj
    ...
  cli/
    Shapez2Automation.Cli.csproj
    ...
    bin/Release/net9.0/*
  schemas/
    shapez2-automation/*.schema.json
  docs/
    automation-bridge-readme.md (generated from root README.md)
    README.md
    guides/*
    zh-CN/*
    internal/*
  samples/
    fixture-batch.json
    session-matrix.json
    test-save.txt
    csharp/
      DirectClientSample/
      SessionProbeSample/
      FeatureProviderSample/
```

## Out-of-Repo Verification & Pre-Release Checklist

- `build-release` runs full `verify` first and then executes `verify-release ABS_ZIP`: building the extracted CLI/MCP projects from a temporary directory outside the repository, verifying MCP protocol initialization/framing, envelope wrapping, and malformed-output rejection, then cleaning up automatically. Passing `--skip-verify` emits `packageVerified=false` and should be followed by explicit `verify-release`.
- `verify-release-cli ABS_ZIP` provides a lighter smoke check verifying standalone CLI compilation, `version`, and public SDK assembly loading.

Checklist:

- [x] `dotnet run --project tools/Shapez2AutomationTooling -- verify` passes (offline xUnit tests, `GameDependent` bridge install round-trips, and native audits).
- [x] Both `Shapez2AutomationBridge/manifest.json` and `Shapez2AutomationModGate/manifest.json` declare `AffectsSaveGames=false` and `Author="yencymake"`.
- [x] `Shapez2Automation.Sdk` and `Shapez2Automation.Session` pack with zero warnings for `net8.0;net9.0`.
- [x] C# CLI `doctor --strict-exit-code` & `version`, MCP `initialize` (`2024-11-05`), Runner scenario `dry-run`, and `failure-bundle` pass.
- [x] README and guides state clearly that write commands are restricted to the fixed save configured in `test-save.txt` (samples use the neutral name `Automation Test`).
