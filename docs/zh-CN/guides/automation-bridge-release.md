[English](../../guides/automation-bridge-release.md) | **简体中文**

# Shapez 2 Automation Bridge 发布说明

发布打包器直接从隔离候选输出读取生产 `Shapez2AutomationBridge.dll` 与 `Shapez2AutomationModGate.dll`，并打包预构建 Release CLI、CLI/MCP 源码、`Sdk`/`Session`/`Contracts` NuGet 包、独立源码目录、JSON Schema、可编译 C# 示例与双语文档（参见 [工作流指南](usability-workflows.md)）。打包过程绝不改动游戏安装目录。

普通生产候选与 `-p:EnableFixtureExtensions=true` 测试构建使用完全隔离的输出和 `obj` 目录；`build-release`、`verify-release` 与 `install-bridge` 会检查 DLL 元数据，明确拒绝任何携带测试扩展的 DLL。

可选功能服务在发布包内附带零依赖契约源码 `contracts/FeatureServiceRegistry.cs` 与 `contracts/FeatureServiceSdk.cs`，不引入额外运行时依赖；运行包验证确保在无任何功能 Mod 安装的环境中 CLI 与 MCP 依然完整可用。

[原生模拟对照](native-sdk-reference.md) 与开发门禁工具 `Shapez2AutomationTooling` / `Shapez2AutomationRunner` 属于完整源码仓库范围，不将残缺项目打入轻量运行包。

## 发布包结构

完整文件清单见 [Release ZIP 清单](automation-bridge-release-zip.md)：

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
    automation-bridge-readme.md（打包时由根 README.md 自动生成）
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

## 仓库外验证与发布前检查清单

- `build-release` 默认先运行完整 `verify`，生成 ZIP 后再执行 `verify-release ABS_ZIP`：在仓库外的临时目录编译运行包内 CLI/MCP、执行独立 MCP 握手与错误拒收测试并在完成后自动回收临时目录。若使用 `--skip-verify`，会标注 `packageVerified=false`。
- `verify-release-cli ABS_ZIP` 仅针对独立 CLI 与公开 SDK 客户端做轻量编译及 `version` 冒烟。

检查清单：

- [x] `dotnet run --project tools/Shapez2AutomationTooling -- verify` 全部通过（含离线 xUnit 用例、`GameDependent` 桥安装测试与程序集审计）。
- [x] `Shapez2AutomationBridge/manifest.json` 与 `Shapez2AutomationModGate/manifest.json` 均保持 `AffectsSaveGames=false`、`Author="yencymake"`。
- [x] `Shapez2Automation.Sdk`、`Shapez2Automation.Session` 支持 `net8.0;net9.0` 双目标零警告打包。
- [x] C# CLI `doctor --strict-exit-code` 与 `version`、`MCP` `initialize`（`2024-11-05`）、`Runner` 场景 `dry-run` 与 `failure-bundle` 均验证通过。
- [x] README 与指南明确写入命令仅限配置 `test-save.txt` 的固定测试存档使用（样例保持中性的 `Automation Test`）。
