[English](../../guides/automation-bridge-protocol.md) | **简体中文**

# Shapez 2 Automation Bridge 协议规范（Protocol v1）

本文定义自动化桥的外部 JSON/文件传输契约、权限语义与兼容保证。机器可读 Schema 位于 `schemas/shapez2-automation/`（共 11 个 Schema，加上 `capabilities` 等示例校验证）。

## 会话握手与控制权约束

- `Shapez2Automation.Session` 提供的 `AutomationSessionClient` 与 `session-run --probe` 绑定当前 `bridgeInstanceId` 与 `savegameInternalUuid`，所有操作均在同一持久化 `session.json` 台账记录原命令 ID 与实际返回资源，不新增游戏内业务协议。
- `place_fixture_island` 与 `create_fixture_batch` 为 `experimental` / `game-controller`：从官方蓝图进入原生放置链。批次初次返回 `accepted=true,state=pending`，后续由 `fixture_batch_status` 核验所有平台、建筑（遵循原生世界对齐 `IslandTileTransform`）、旋转与配置字节；观察截止超时（`completionDeadlineExceeded=true`）时若 `nativePlacementFinished=false` 保持 `pending`，禁止私自重发或清理。
- `delete_islands`（`game-event`）采用 `dryRun -> select_islands -> delete_islands(planToken)` 三段式校验，终态通过 `island_operation_status` 核对目标消失、范围外摘要不变与 undo stack 推进。
- `port_flow_observation`（`mod-service`）按 token 管理有界事件计数观察（1000–600000 ms）；普通快照绝不挂载计数 hook。
- `copy_selection` / `paste_selection`（`game-event`）复用 session 内存蓝图与安全抑制，详见 [平台复制粘贴](internal-blueprint-copy-paste.md)；`set_research_level_fixture`（`fixture-only`）仅在固定测试存档调整线性研究等级，测试后必须恢复。
- 默认生产构建与发布 ZIP 排除 `fixture-only` 配额命令（调用返回 `test-build-required`，状态 `buildProfile` 明确区分 `bridge` 与 `fixture-extensions`）；已有岛内配置与几何编辑见 [建筑编辑](building-editing.md)。

## 文件系统传输层

```text
<bridgeRoot>/
  state.json        # 桥实时心跳、阶段与写门状态快照
  inbox/*.cmd       # 客户端原子重命名写入 (*.cmd.tmp -> *.cmd)
  outbox/*.json     # 桥原子发布的响应 envelope
  processed/*.cmd   # 已消费命令归档
```

桥在发布 `state.json` 与 `outbox/*.json` 时使用独占创建临时文件及原子重命名（Windows `FileRenameInfoEx` / POSIX `rename`），不删旧目标再移动；读者应使用共享读取打开并保留 `issuedUnixMs` 防止重启遗留命令。

## 响应 Envelope（`response-envelope.schema.json`）

每条响应均包含：

- `protocolVersion`：整数（当前为 `1`）。
- `id`：命令唯一 ID。
- `op`：执行的操作名。
- `ok`：布尔成功标志。
- `errorCode`：`ok=true` 时为空字符串，失败时为机器可读稳定错误码。
- `message`：可读诊断说明。
- `data`：命令结构化返回对象。
- `failure`（失败时提供）：包含 `reasonCode`、`category`、`nextAction`、`retryable`、`writeOutcome`。传输超时绝不伪装成拒绝或自动重试写入。

## 等待语义与阶段生命周期

- 客户端 `timeout` 为最大上限而非固定 sleep；`save_game` 等同步命令在 `ok=true` 且 `data.completed=true` 时即完成。
- `click_ui_button` 返回 `ok=true` 仅表示触发 `onClick`（应先读 `ui_button_status` 等待 `ready=true`，再核验业务后置条件）；`data.scheduled=true` 只代表已入队，禁止通过重复写命令探测完成。
- `state.json` 阶段依次为：`mod-loaded` -> `main-menu-initializing` -> `main-menu-ready` -> `game-session-loading` -> `game-session-ready` -> `target-session-ready`。
- `runtimeConditions`（`schemas/shapez2-automation/runtime-conditions-snapshot.schema.json`）支持 `--policy focused|visible-unfocused|unrestricted` 旁路只读观测。

## Capabilities 与端点检查

`capabilities`（`schemas/shapez2-automation/capabilities.schema.json`）是命令目录唯一权威来源，声明每条命令的 `op`、`cli`、`phase`、`category`、`stability`（`stable` / `experimental`）、`controlPath`、`requiresWrite`、`destructive`、`summary` 与 `parameters`。

- `island-origin-lookup`：按 `IslandModel.Position` 精确匹配最多 8 组原点坐标。
- `viewport-snapshot` / `focus-position`：支持基于原生 float 精度容差的镜头恢复。
- `confirm-blueprint-placement-at-coordinate`：实验性 `game-controller` 坐标放置确认（严格绑定兼容 profile）。
- `building-runtime-snapshot`：实验性只读快照，对通过 MVID 门禁的对象返回 audited connector、`NextLane` 引用边及 `BeltPathLane.Slots` 物理槽位计数；`traversalIndex` 不代表模拟更新顺序。
- 此前绑定重型 MVID 的仿真 detour 追踪（`stacker_hook_trace`、`platform_lane_event_trace`、`native_lane_fault_watch`）已永久移除（原始源码保留于 Git 历史 `c123ebe` / `1fd48a5`）。

## 错误码命名约定、版本策略与离线校验

- 错误码前缀：`bridge/*`、`command/*`、`write/*`、`game/*`、`filesystem/*`、`timeout/*`（兼容保留顶层 `command_failed`）。
- 只有当 JSON 契约发生不兼容破坏时才递增 `protocolVersion`；新增命令、可选参数或 `data` 字段不递增协议版本。
- 运行离线门禁：`dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- validate` 校验全部 Schema、Scenario、命令注册与文档链接。
- 通用 Runner 场景支持 `fixture-smoke`、`platform-group-copy`，支持 `-LaunchMode Background|Foreground`、`-GameArg` 与测试专用 `--skip-main-menu` / `-SkipMainMenu`（仅限 `Background` 且需加载版本 `>= 1130` 的 `test-save.txt` 目标存档）。
