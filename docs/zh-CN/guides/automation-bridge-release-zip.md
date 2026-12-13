[English](../../guides/automation-bridge-release-zip.md) | **简体中文**

# Automation Bridge Release ZIP 清单

目标发布包命名：

```text
Shapez2AutomationBridge-0.1.0.zip
```

打包器收集生产桥与门卫 Mod、全部 3 个 NuGet 包、`sdk/` 与 `session/` 独立源码、`cli/`（含 Release 预编译运行文件与完整源码）、`mcp/`、JSON Schema、C# 示例及完整英文/中文文档。使用 `Shapez2AutomationTooling verify-release ABSOLUTE_ZIP` 可在仓库外独立验证运行包构建与 CLI/MCP 握手；`verify-release-cli` 仅检查 CLI 编译与 `version` 入口。

## 必需条目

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

## 排除项

- `artifacts/`、`tmp/`、`scratch/`
- `bin/`、`obj/`（`cli/bin/Release/net9.0/*` 预编译 CLI 运行文件除外）
- `__pycache__/` 及根目录 `tmp_*.json`

## 打包前检查

```powershell
dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- verify
dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- build-release
```

发布说明中必须标明：**所有写入命令仅用于 `test-save.txt` 指定的固定测试存档。**
