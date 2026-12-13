[English](README.md) | **简体中文**

# Shapez 2 Automation SDK

> **非官方声明**：本项目与 tobspr Games 无任何关联、背书或赞助关系；Shapez 2 为 tobspr Games 的商标。本仓库不分发任何 Shapez 2 游戏文件或程序集，编译与运行游戏内 Mod 需用户自备正版游戏。

Shapez 2 Automation SDK（`shapez2-automation-sdk`）是面向 Shapez 2 Mod 作者与自动化测试开发者的独立开发工具包。它包含游戏内桥接 Mod（`Shapez2AutomationBridge`）、可选前置 Mod 门卫（`Shapez2AutomationModGate`）、独立 .NET 客户端 SDK（`Shapez2Automation.Sdk`）、会话与探针编排 SDK（`Shapez2Automation.Session`）、零外部依赖的游戏内 Provider SDK（`Shapez2Automation.Contracts`）、C# CLI、Runner、开发工具集、stdio MCP 服务、原生模拟对照工具、JSON Schema、xUnit 测试套件与 C# 示例工程。无论是否安装可选功能 Provider Mod，本项目均可独立使用。

职责边界请参阅 [模块职责划分](docs/internal/project-split.md)，最新验证基线请参阅 [当前状态](docs/current.md)。

## 成熟度、平台与兼容范围

- **发布状态**：`0.1.0` 早期预览版。独立 .NET Client/Session SDK、Provider SDK、CLI、MCP 服务与离线验证门禁已就绪；71 个生产桥命令中 44 个标记为 `stable`，27 个标记为 `experimental`（含坐标蓝图放置、建筑配置/布局编辑、I/O 快照及功能服务转发）。
- **平台支持**：
  - **Windows** 为游戏内桥 Mod、Runner、`Background` 启动模式及默认路径自动发现（`%USERPROFILE%\AppData\LocalLow\tobspr Games\shapez 2\Shapez2AutomationBridge`）的主要运行环境。
  - **Linux / macOS**：`Shapez2AutomationSdk.Portable.sln`（包含 `Shapez2Automation.Sdk`、`Shapez2Automation.Session`、`Shapez2Automation.Contracts.Sources`、`Shapez2Automation.Cli`、`Shapez2AutomationMcp`、`Shapez2Automation.Sdk.Tests` 与 C# 示例）可在不安装 Shapez 2 的情况下跨平台编译与离线测试，并可通过显式 `--root` / `SHAPEZ2_AUTOMATION_ROOT` 对接自定义传输目录。
- **已验证游戏与 Mod 基线**：
  - Shapez 2 `1.2.0-rc3`（Unity `6000.3.19f1`）
  - Shapez Shifter（`steam:3542611357`，`1.2.*`）
  - MonoMod.RuntimeDetour（`steam:3542712030`，`>=25.2.3`）
  - 游戏更新后，原生坐标放置及 MVID 绑定的诊断读取会 fail-closed 拒绝运行，直到完成新版本兼容性审计（参见 [兼容性说明](docs/zh-CN/guides/automation-bridge-compatibility.md) 与 [原生放置兼容性](docs/internal/native-placement-compatibility.md)）。
- **测试覆盖范围说明**：
  - **离线跨平台套件（`Shapez2AutomationSdk.Portable.sln --filter "Category!=GameDependent"`）**：包含 `15` 个 xUnit `[Fact]` 测试用例，覆盖客户端 SDK 契约与全部 9 个领域、会话生命周期/进程身份校验与探针、Provider SDK、CLI 入口与严格退出码、`ModGate` 与直进策略、原子文件发布以及独立发布包验证，无需安装游戏即可在 Windows/Linux/macOS 运行。
  - **游戏依赖与实机验证**：完整 `Shapez2AutomationTooling verify` 在 Windows 上额外执行 `1` 项标记 `[Trait("Category", "GameDependent")]` 的桥安装/回环测试、MCP 冒烟测试与原生模拟离线回放；完整的游戏内端到端行为仍需通过标准 Runner 在固定测试存档（`test-save.txt`）上执行实机验证。

## 核心组件

- **文件命令／响应桥**：位于 Shapez 2 持久数据目录 `Shapez2AutomationBridge` 下，内置严格的固定测试存档写入门禁。
- **独立 .NET 客户端 SDK（`src/Shapez2Automation.Sdk`）**：
  - `Shapez2AutomationPaths.ResolveDefaultBridgeRoot` / `ResolveSdkRepoRoot` 与 `Shapez2AutomationSdk.ConnectDefault(...)`
  - `AutomationBridgeClient`（回退轮询、`EvaluateLocalHealth`、`SendBatchAsync`、`SendAndWaitAsync`）
  - 覆盖 9 个强类型领域（`Meta`、`Islands`、`Buildings`、`Blueprints`、`Viewport`、`Graphics`、`Features`、`Diagnostics`、`Ui`）共 71 条生产桥命令的 `Shapez2AutomationSdk`，支持强类型 DTO（`BridgeResponse<TData>`、`IslandBatchSnapshot`、`RuntimeConditionsSnapshot`、`IslandOriginLookupResult`、`BuildingConfigurationSnapshot`、`PortFlowSnapshot`、`PortFlowObservationStatus`）、自动 `ListAllAsync` 分页、会话对齐的 `*AndWaitAsync`、流式构造器 `FixtureBatchBuilder` / `LayoutPlanBuilder` 以及 `WithTelemetry`
  - `IAsyncDisposable` 托管作用域（`GraphicsSettingsScope`、`PortFlowObservationScope`、`PlacementObservationScope`、`BlueprintPreviewScope`）
  - 离线 Mod 目录与启动参数辅助（`GameModCatalog`、`ModStateProbe`、`GameLaunchArguments`）
- **会话与探针编排 SDK（`src/Shapez2Automation.Session`）**：
  - `AutomationSessionManager`、`AutomationSessionClient`、`AutomationSessionScope` 与 `SessionProbeContext`（支持带持久日志与准确资源回收的有界会话及外部 `.NET` 探针引导，配合 `Shapez2AutomationRunner` 使用）
- **零依赖游戏内 Provider SDK（`src/Shapez2Automation.Contracts`）**：纯 BCL 源码包 `FeatureServiceRegistry.cs` + `FeatureServiceSdk.cs`（`FeatureServiceHost`、`FeatureJsonObject`、`FeatureIoSnapshotBuilder`、有界幂等操作台账与 `UseBuiltInOperationStatus()`）。
- **C# CLI（`src/Shapez2Automation.Cli`）**：命令行工具 `shapez2-automation`，支持诊断、工作流编排、脚本执行及离线本地 Mod 启停（`mods-list` / `mods-enable` / `mods-disable` / `mods-snapshot` / `mods-restore`）。
- **前置门卫 Mod（`src/Shapez2AutomationModGate`）**：轻量可选 Mod（发布包位于 `mod-gate/`），基于游戏原生 `HUDToggleControl` 提供多语言 UI 开关（英文/简中/繁中）与配置持久化，可在程序集加载前按需屏蔽本地或 Steam 创意工坊 Mod，不移动目录、不退订工坊且不触发缺失弹窗。
- **MCP 服务（`tools/Shapez2AutomationMcp`）**：同时支持 `NDJSON` 与 `Content-Length` 帧格式的 stdio MCP 包装器，在进程内直接调用 `Shapez2Automation.Sdk`。
- **Runner、验证工具与原生模拟对照**：标准游戏生命周期启动器（`tools/Shapez2AutomationRunner`）、发布门禁工具（`tools/Shapez2AutomationTooling`）以及无头原生模拟回放工具（`tools/Shapez2NativeSdkReference`）。

## 快速开始

### 1. .NET SDK（推荐自动化作者使用）

直接项目引用 `src/Shapez2Automation.Sdk/Shapez2Automation.Sdk.csproj`（如需管理有界游戏会话再引用 `src/Shapez2Automation.Session/Shapez2Automation.Session.csproj`），或打包使用本地 NuGet 包（`Shapez2Automation.Sdk`、`Shapez2Automation.Session`、`Shapez2Automation.Contracts.Sources`）：

```powershell
dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- pack-nuget --output .\artifacts\nuget
dotnet nuget add source .\artifacts\nuget --name shapez2-automation-local
dotnet add package Shapez2Automation.Sdk --version 0.1.0
```

```csharp
using Shapez2Automation;

Shapez2AutomationSdk sdk = Shapez2AutomationSdk.ConnectDefault();
DoctorReport doctor = (await sdk.Meta.GetDoctorAsync()).RequireData();
IReadOnlyList<IslandSummary> islands = await sdk.Islands.ListAllAsync();

if (doctor.TargetTestSaveLoaded && doctor.WriteCommandsAllowed)
{
    var writeSdk = sdk.WithWriteAuthorization(true);
    await using GraphicsSettingsScope gfx = await writeSdk.Graphics.EnterMinimalScopeAsync();
    // 退出作用域时自动恢复原画质设置。
}
```

完整可编译示例见 [`samples/csharp/`](samples/csharp/DirectClientSample/Program.cs)（`DirectClientSample`、`SessionProbeSample`、`FeatureProviderSample`）。

### 2. C# CLI 与 Runner

将编译好的桥 Mod DLL 与 `manifest.json` 放入游戏 `mods\Shapez2AutomationBridge\`（参见 [安装说明](docs/zh-CN/guides/automation-bridge-install.md)），配置 `Shapez2AutomationBridge/test-save.txt` 后即可运行：

```powershell
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- next-step
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- doctor
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- capabilities --summary --stability stable
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- place-fixture-island --dry-run --x 12000 --y 12000 --building SandboxItemProducerDefaultInternalVariant:0:0:0:0 --building TrashDefaultInternalVariant:2:0:0:0 --building-resource-item 1:CuCuCuCu
```

Windows 下 Runner 与 `session-prepare --launch` 默认采用 `Background` 后台启动（需要前台窗口时传 `-LaunchMode Foreground` / `--launch-mode Foreground`；详见 [工作流指南](docs/zh-CN/guides/usability-workflows.md)）。测试冷启动若需跳过主菜单背景地图直接载入 `test-save.txt` 目标存档，可额外附加 `--skip-main-menu` / `-SkipMainMenu`（或 `SessionPrepareOptions.SkipMainMenu = true`）；未传 `--spz2-direct-load-test-save` 的正常游玩启动完全不会挂载拦截 Hook。

```powershell
dotnet run --project .\tools\Shapez2AutomationRunner\Shapez2AutomationRunner.csproj -- list-scenarios
dotnet run --project .\tools\Shapez2AutomationRunner\Shapez2AutomationRunner.csproj -- session-ready -Build -KeepGameOpen
dotnet run --project .\tools\Shapez2AutomationRunner\Shapez2AutomationRunner.csproj -- fixture-smoke -Build
dotnet run --project .\tools\Shapez2AutomationRunner\Shapez2AutomationRunner.csproj -- dry-run .\tools\Shapez2AutomationRunner\scenarios\fixture-smoke.json
```

### 3. MCP 服务（AI 客户端）

```powershell
dotnet run --project .\tools\Shapez2AutomationMcp\Shapez2AutomationMcp.csproj
```

在解压后的独立发布包根目录运行 `dotnet run --project cli -- version` 或 `dotnet run --project mcp`（需 .NET 9）。推荐低 token 调用顺序：

```text
next-step -> doctor -> capabilities --summary -> preflight -> write -> verify
```

遇到异常时可一键收集现场诊断包：

```powershell
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- failure-bundle --label my-case
```

## 从源码构建

- **纯 .NET SDK、CLI、MCP、测试与示例（无需安装游戏）**：

```powershell
dotnet build .\Shapez2AutomationSdk.Portable.sln
dotnet test .\Shapez2AutomationSdk.Portable.sln --filter "Category!=GameDependent"
dotnet build .\src\Shapez2Automation.Sdk\Shapez2Automation.Sdk.csproj -p:MultiTargetSdk=true
dotnet build .\src\Shapez2Automation.Session\Shapez2Automation.Session.csproj -p:MultiTargetSdk=true
```

- **完整解决方案（包含游戏内 Mod 与原生审计工具）**：
  - 打开 `Shapez2AutomationSdk.sln` 或运行 `Shapez2AutomationTooling check`，工具会自动探测常见 Windows Steam/LocalLow 路径并填充 `SPZ2_PATH`、`SPZ2_SHIFTER`、`SPZ2_WORKSHOP_CONTENT` 与 `SPZ2_PERSISTENT`（手动配置见 [安装说明](docs/zh-CN/guides/automation-bridge-install.md)）。
  - 编译 `Shapez2AutomationBridge` 与 `Shapez2AutomationModGate` 只会输出到 `artifacts/build-candidate/`，绝不擅自修改你本机游戏 `mods/` 目录。

## 安全模型

除非配置在 `Shapez2AutomationBridge/test-save.txt` 中的唯一目标自动化测试存档当前已加载且调用方显式传入 `allowWrite=true`，否则一切写入命令都会被拒绝；破坏性命令还需各自的额外确认参数。请勿对真实玩家存档执行写入自动化。

## 功能与工作流指南（中文）

| 领域 | 摘要 | 文档 |
| --- | --- | --- |
| 工作流总览 | 本地帮助、严格退出码、候选构建、会话恢复、声明式矩阵、多建筑布局、I/O | [工作流指南](docs/zh-CN/guides/usability-workflows.md) |
| 原生模拟对照 | 不启动游戏执行离线程序集审计与确定性原生模拟器回放 | [原生模拟对照](docs/zh-CN/guides/native-sdk-reference.md) |
| 功能 Mod 服务 | 可选 Mod 注册服务、动作转发、有界幂等台账与虚拟端口 | [功能服务契约](docs/zh-CN/guides/feature-services.md) |
| 会话探针与 Runner | `AutomationSessionManager`、`AutomationSessionClient`、`session-run --probe` 与启动策略 | [会话探针与客户端](docs/zh-CN/guides/session-probe-runner.md) |
| 批量操作 | 原生选组删除、fixture 批次创建与完成观察、快照、图标按钮路径 | [批量操作](docs/zh-CN/guides/batch-operations.md) |
| 建筑编辑与验收 | 已有岛内建筑配置与几何编辑，以及隔离 `fixture-extension` 验收边界 | [建筑编辑](docs/zh-CN/guides/building-editing.md)、[验收流程](docs/internal/building-acceptance.md) |
| 平台复制粘贴 | 基于 session token 与原生事件的无系统剪贴板复制粘贴 | [平台复制粘贴](docs/zh-CN/guides/internal-blueprint-copy-paste.md) |
| 图形设置对照 | 原生画质只读快照、minimal 预设、白名单修改与 Runner 自动恢复 | [图形设置](docs/zh-CN/guides/graphics-settings.md) |
| Mod 启停与前置门卫 | 离线本地 Mod 启停／快照恢复、`--game-arg` 透传与 `ModGate` 原生切换 UI | [Mod 启停与门卫](docs/zh-CN/guides/mod-toggle.md) |
| 协议、AI 约定与测试档 | Wire Envelope、控制所有权、快照边界与 MCP 工具包装 | [协议规范](docs/zh-CN/guides/automation-bridge-protocol.md)、[AI 指南](docs/zh-CN/guides/automation-ai-skill.md)、[测试档配置](docs/zh-CN/guides/test-save-profile.md) |

## 发布门禁与打包

发布或打包前执行全套纯 C# 门禁（不依赖 Python）：

```powershell
dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- check
dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- verify
dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- pack-nuget
dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- build-release
```

工具链约定见 [C# 工具链](docs/zh-CN/guides/csharp-toolchain.md)。

## 贡献与安全政策

- 贡献流程与验证门禁：[`CONTRIBUTING.md`](CONTRIBUTING.md)（中文详细指南见 [贡献指南](docs/zh-CN/guides/automation-bridge-contributing.md)）。
- 安全策略与测试存档写安全边界：[`SECURITY.md`](SECURITY.md)。

## 开源许可

基于 [MIT License](LICENSE) 开源。
