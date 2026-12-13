[English](../../guides/automation-bridge-changelog.md) | **简体中文**

# Automation Bridge 变更日志

## 0.1.0（2026-12-13）— 首个公开预览

- **文件命令／响应桥（`Shapez2AutomationBridge`）**：基于 Shapez 2 持久数据目录（`Shapez2AutomationBridge`）的本地文件传输协议，内置固定测试存档（`test-save.txt`）写入门禁与破坏性操作显式确认开关。
- **独立 .NET 客户端 SDK（`Shapez2Automation.Sdk`）**：支持 `net8.0`/`net9.0` 跨平台构建，覆盖 9 个强类型领域（`Meta`、`Islands`、`Buildings`、`Blueprints`、`Viewport`、`Graphics`、`Features`、`Diagnostics`、`Ui`）共 71 条生产桥命令，提供强类型快照 DTO（`BridgeResponse<TData>`、`IslandBatchSnapshot`、`RuntimeConditionsSnapshot`、`IslandOriginLookupResult`、`BuildingConfigurationSnapshot`、`PortFlowSnapshot`、`PortFlowObservationStatus`）、`IAsyncDisposable` 托管作用域、`FixtureBatchBuilder` / `LayoutPlanBuilder`、离线 Mod 目录辅助及启动参数构建器。
- **会话与探针编排 SDK（`Shapez2Automation.Session`）**：提供 `AutomationSessionManager`、`AutomationSessionClient`、`AutomationSessionScope` 与 `SessionProbeContext`，用于配合 `Shapez2AutomationRunner` 驱动有界日志化游戏会话及外部 `.NET` 探针。
- **零依赖游戏内 Provider SDK（`Shapez2Automation.Contracts.Sources`）**：纯 BCL 源码包 `FeatureServiceRegistry.cs` 与 `FeatureServiceSdk.cs`（含 `FeatureServiceHost`、`FeatureJsonObject`、`FeatureIoSnapshotBuilder`、有界幂等操作台账与 `UseBuiltInOperationStatus()`）。
- **C# CLI（`Shapez2Automation.Cli`）**：配套 `shapez2-automation` 命令行工具，支持诊断、工作流编排、脚本执行及离线本地 Mod 启停（`mods-list` / `mods-enable` / `mods-disable` / `mods-snapshot` / `mods-restore`）。
- **可选前置门卫 Mod（`Shapez2AutomationModGate`）**：轻量级前置 Mod，在 `HUDModMenuEntry` 上嵌入游戏原生 `HUDToggleControl` 开关，依据游戏语言自动切换英文、简体中文与繁体中文，可在程序集加载前屏蔽已禁用的本地或 Steam 创意工坊 Mod。
- **Stdio MCP 服务（`Shapez2AutomationMcp`）**：同时支持 `NDJSON` 与 `Content-Length` 帧格式的 stdio MCP 包装器，在进程内直接调用 `Shapez2Automation.Sdk`。
- **Runner、验证工具与原生模拟对照**：标准游戏生命周期启动器（`Shapez2AutomationRunner`，默认 `Background` 启动并支持 `--skip-main-menu` 显式直进测试存档）、纯 C# 校验与打包门禁（`Shapez2AutomationTooling`）以及无头原生模拟回放（`Shapez2NativeSdkReference`）。
- **Schema、测试、示例与分发包**：包含 JSON Schema（`schemas/shapez2-automation/`）、离线 xUnit 测试套（`Shapez2Automation.Sdk.Tests`）、可运行 C# 示例（`samples/csharp/`）、3 个 NuGet 包（`pack-nuget`）以及独立发布 ZIP（`build-release`）。
- **实验性能力说明**：71 条生产桥命令中有 44 条标记为 `stable`，27 条仍标记为 `experimental`（含坐标蓝图放置、建筑配置与布局编辑、I/O 快照及 feature service 委托）。
