[English](../../guides/automation-ai-skill.md) | **简体中文**

# 自动化桥 AI 与 MCP 使用指南

本文面向 AI 编码助手与自动化 Agent，规定低 token、零残留的安全交互顺序（完整协议细节请参阅 [自动化桥指南](automation-bridge.md) 与 [协议规范](automation-bridge-protocol.md)）。

## 核心安全与稳定性原则

- **稳定失败封套**：失败响应在顶层 `failure` 提供 `reasonCode`、`category`、`nextAction`、`retryable` 与 `writeOutcome`。写操作超时或返回 `unknown` 时必须保留原 `operationId` 查询 `operation-status`，严禁直接重放写入。
- **双写门保护**：只有同时满足 `targetTestSaveLoaded=true`、`writeCommandsAllowed=true` 且显式传 `--allow-write` 时才能写；破坏性命令另需各自确认参数。主菜单 `sessionReady=true` 不代表固定测试存档已加载。
- **按控制路径选接口**：优先选用 `controlPath` 为 `game-event` 或 `game-controller` 的原生能力；无桌面键盘/鼠标注入路径，`fixture-only` 仅用于构造固定测试载体，可选功能 Mod 动作优先经 [功能 Mod 服务](feature-services.md) 调用。
- **Windows 启动策略**：`session-prepare --launch` 与 Runner 默认使用 `Background` 后台模式（测试冷启动可附加 `--skip-main-menu` / `-SkipMainMenu` 跳过主菜单直进固定测试档，需要前台窗口时传 `--launch-mode Foreground`）。

## 推荐低 Token 调用顺序

```text
next-step -> doctor -> capabilities --summary -> preflight -> write -> verify
```

1. `dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- next-step`：先检查本机 `launch-status` 并在活跃时返回推荐操作，避免无效发包。
2. `dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- doctor`：确认 `phase`、`targetTestSaveLoaded`、`writeCommandsAllowed` 与英文 `recommendations`。
3. 需要命令表时使用 `capabilities --summary` 或 `--category fixture --stability stable`，避免拉取全量参数字典。
4. 多岛操作优先参考 [批量操作](batch-operations.md) 并尽量直接引用 `Shapez2Automation.Sdk` 替代循环派生 CLI。
5. 需要临时屏蔽无关 Mod 对照测试时使用 `mods-snapshot` -> `mods-disable` -> `mods-restore` 或 `Shapez2AutomationModGate`（见 [Mod 启停与门卫](mod-toggle.md)）。
6. 单平台截图聚焦统一使用 `focus-island-screenshot --view-preset single-platform`，星际交互选择先切 `platform-interaction`。
7. 失败或卡住时优先执行 `failure-bundle --label my-case`（Runner 仍在 `running` 且 `runnerPid` 存活时除外）。

## Stdio MCP 服务（`tools/Shapez2AutomationMcp`）

MCP 服务同时支持 `Content-Length` 与 `NDJSON` 帧格式，并在进程内直接通过 `Shapez2Automation.Sdk` 调度命令：

```powershell
dotnet run --project .\tools\Shapez2AutomationMcp\Shapez2AutomationMcp.csproj
```

常用工具：`shapez2_automation_doctor`、`shapez2_automation_runtime_conditions_snapshot`、`shapez2_automation_graphics_settings`、`shapez2_automation_feature_*`、`shapez2_automation_launch_status`、`shapez2_automation_list_commands`、`shapez2_automation_next_step`、`shapez2_automation_run_command`、`shapez2_automation_latest_failure`、`shapez2_automation_smoke`、`shapez2_automation_failure_bundle`、`shapez2_automation_cleanup_bridge_files`、`shapez2_automation_list_islands`、`shapez2_automation_island_batch_snapshot`、`shapez2_automation_blueprint_inspect`、`shapez2_automation_blueprint_export`、`shapez2_automation_building_io_snapshot`、`shapez2_automation_session_status`、`shapez2_automation_session_audit`。

只读资源：`shapez2://automation/state`、`shapez2://automation/commands`、`shapez2://automation/doctor`、`shapez2://automation/latest-failure`、`shapez2://automation/artifacts/recent`。

## Runner 通用场景与调试提示

```powershell
dotnet run --project .\tools\Shapez2AutomationRunner\Shapez2AutomationRunner.csproj -- list-scenarios
dotnet run --project .\tools\Shapez2AutomationRunner\Shapez2AutomationRunner.csproj -- fixture-smoke -Build -StatusPath <abs-status-path>
```

大存档加载较慢时可通过 `-TimeoutScale` 按比例缩放内部超时，但 Runner 始终只派发一次 `open_test_save` 并通过只读状态或日志追踪完成。
