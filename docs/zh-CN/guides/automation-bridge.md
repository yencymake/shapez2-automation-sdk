[English](../../guides/automation-bridge.md) | **简体中文**

# 自动化桥指南

本项目独立提供游戏内通用文件桥 Mod、跨平台 .NET 客户端／会话 SDK、C# CLI、Runner、stdio MCP 服务及发布门禁。桥只负责发现、调用、等待与核验游戏及可选 Provider Mod 的原生能力；业务语义由调用方或 Provider 各自持有。

会话准备／恢复、声明式矩阵、多建筑布局、蓝图放置与 I/O 观察新入口见 [工作流指南](usability-workflows.md)。

无系统剪贴板的平台复制粘贴使用实验性 `copy-selection` / `paste-selection --token TOKEN`，详细命令、生命周期与 MVID 门禁见 [平台复制粘贴专项文档](internal-blueprint-copy-paste.md)。线性速度动态测试可使用固定存档 fixture `set-research-level-fixture --research-id LRUGlobalSpeed --level <tier> --allow-write --confirm-research-fixture`（不扣点、不保存，测试后需恢复原等级）。

## 文件桥传输

默认传输根目录：

```text
%USERPROFILE%\AppData\LocalLow\tobspr Games\shapez 2\Shapez2AutomationBridge
```

- `state.json`：桥进程与游戏 session 实时状态快照。
- `inbox/*.cmd`：客户端原子写入的待处理命令文件（`key=value` 文本）。
- `outbox/*.json`：桥写入的命令响应 envelope（含 `protocolVersion`、`id`、`op`、`ok`、`errorCode`、`message`、`data`，失败时含结构化 `failure`）。
- `processed/*.cmd`：已消费命令归档。

机器客户端应优先判断 `ok` 与 `errorCode`，将 `message` 作为辅助诊断说明。

## 常用入口命令

```powershell
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- next-step
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- doctor
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- capabilities --summary
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- definition-status --filter Sandbox
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- place-fixture-island --dry-run --x 12000 --y 12000
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- viewport-snapshot
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- smoke
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- version
```

## 安全边界与运行时诊断

- **双写门保护**：桥的写入命令必须同时满足目标固定测试存档已加载且请求显式传入 `allowWrite=true`；破坏性命令另需各自的确认参数，严禁对真实存档运行写入自动化。
- `delete-building-action` 另要求 `confirmDeleteBuilding=true`（CLI `--confirm-delete-building`），并在后续 runtime snapshot 确认目标建筑已消失后才算完成。
- `place-fixture-island` 经官方蓝图放置链工作，建筑 definition 与坐标由调用方传入；`definition-status` / `building-definition-status` 只读枚举已注册 definition。
- `building-runtime-snapshot` 为实验性只读诊断：按 `definitionFilter` 或 `islandId` 查询已放置建筑、配置标量、模拟状态、经审计确认的 connector 边界、原生 `NextLane` 引用身份（严格校验精确 MVID）及 `BeltPathLane` 物理槽位数量（`beltPathPhysicalSlotCount`）。该命令只做单时点采样，不挂载运行时 hook，不写入游戏状态，`traversalIndex` 不代表更新顺序。

```powershell
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- building-runtime-snapshot --definition-filter Belt --limit 40
```

> **说明**：此前绑定特定游戏 MVID 的高复杂度仿真 detour 追踪命令（`stacker_hook_trace`、`platform_lane_event_trace`、`native_lane_fault_watch`）已从核心桥、SDK 与 CLI 永久移除（原始源码保留于 Git 历史提交 `c123ebe` / `1fd48a5`）。

- `viewport-snapshot` 只读返回镜头状态；仅当 `captureWithinTolerance=true` 时才可用于 `focus-position` 精确恢复。
- `confirm-blueprint-placement-at-coordinate` 仅在当前游戏版本、原生 placer 与 processor 结构通过显式兼容 profile 门禁时启用（见 [`native-placement-compatibility.md`](../../internal/native-placement-compatibility.md)）。

## 验证与 Runner 入口

```powershell
dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- check
dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- verify
dotnet run --project .\tools\Shapez2AutomationRunner\Shapez2AutomationRunner.csproj -- session-ready -Build -KeepGameOpen
```

Windows 下 Runner 默认采用 `Background` 后台模式；按需前台启动请传 `-LaunchMode Foreground`（兼容别名 `Steam`）。画质对照与自动恢复见 [图形设置](graphics-settings.md)，目标存档配置见 [独立测试存档配置](test-save-profile.md)，批量选择删除、fixture 批次与图标按钮路径见 [批量操作](batch-operations.md)。
