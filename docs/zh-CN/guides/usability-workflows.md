[English](../../guides/usability-workflows.md) | **简体中文**

# 会话、布局、蓝图与 I/O 工作流

本指南串联固定测试存档会话编排、声明式测试矩阵、多建筑布局、蓝图放置与 I/O 端点观察的端到端工作流。所有写操作均受固定测试存档与 `allowWrite` 保护，并各自保留 `experimental` 验证边界。

## 本地帮助、严格退出码与运行条件

- `<command> --help` 在本地直接输出合法选项，不访问游戏桥。
- 全局 `--strict-exit-code` 退出码约定：`0` 成功、`3` 命令拒绝、`4` 状态为 `pending`、`5` 状态为 `unknown`（参数错误返回 `2`）。
- 拒绝响应在顶层 `failure` 提供 `reasonCode`、`category`、`nextAction`、`retryable` 与 `writeOutcome`。
- `runtime-conditions-snapshot --policy focused|visible-unfocused|unrestricted` 只读采样 Unity focus、Windows 前台窗口归属（`window.foreground`）、帧计数、模拟 tick 与限帧状态；无有效推进时性能 rate 保持 `null` 并写明原因。

## 隔离构建与可逆安装

桥与门卫编译均输出到 `artifacts/build-candidate/`，使用 `Shapez2AutomationTooling install-bridge` 可逆安装并使用 `restore-bridge` 按 `installation.json` 精确恢复原 DLL/manifest（详见 [安装说明](automation-bridge-install.md)）。

## 会话与人工接管

```text
CLI session-prepare --run-dir D:\bridge-runs\case-01
CLI session-prepare --run-dir D:\bridge-runs\case-02 --launch --launch-timeout 420 --allow-write --skip-main-menu
CLI --timeout 120 session-run --run-dir D:\bridge-runs\case-01 --file samples/session-matrix.json --allow-write
CLI session-status --run-dir D:\bridge-runs\case-01
CLI session-audit --run-dir D:\bridge-runs\case-01
CLI --timeout 60 session-close --run-dir D:\bridge-runs\case-01 --allow-write --handoff
```

- `session-prepare` 绑定准确 `PID`、启动时间、`bridgeInstanceId` 与存档 `UUID`（已运行游戏仅附着，`--launch` 走 canonical Runner 并在 Windows 默认 `Background` 后台模式，隔离 Win32 桌面下自动携 `SteamAppId=2162800` 直启保留 Steam 与工坊；附加 `--skip-main-menu` 仅限测试冷启动直接跳主菜单载入目标存档）。
- `session.json` 持久化保存命令 ID、响应、创建实体与恢复动作；`session-close` 先恢复临时观察器/画质设置并精确回收本轮资源，对于自有进程（`ownsGame=true`）优雅退出 5 秒未响应后按准确 PID+启动时间终止进程并核验全部存档哈希不变；非自有连接游戏（`ownsGame=false`）或传入 `--handoff` 时绝不强杀。

## 声明式脚本与矩阵

`samples/session-matrix.json` 示范了轴展开（如平台旋转 × 形状输入），每个 case 结束自动回收自身 fixture。步骤使用 `capabilities` 中的 `op`，支持 `${matrix.axis}` 与 `${steps.name.data.field}` 引用以及 `assert` 精确断言（单次上限 64 case）。

## 多建筑布局

```text
CLI layout-apply --file layout.json --dry-run
CLI layout-apply --file layout.json --allow-write --confirm-edit
```

按 `schemas/shapez2-automation/layout-plan.schema.json` 提交 `add` / `move` / `rotate` / `replace` / `delete` 批量计划（现有建筑需带 `expectedEditToken`），在游戏内以单一原生 `ActionModifyBuildings` 与单次撤销条目执行。

## 蓝图导出、检查与放置

```text
CLI blueprint-export --island-ids 123,124 --output D:\bridge-runs\fixture.spz2bp
CLI blueprint-inspect --path D:\bridge-runs\fixture.spz2bp
CLI --timeout 30 blueprint-place --path D:\bridge-runs\fixture.spz2bp --x 12010 --y 12010 --z 0 --rotation 0 --allow-write --confirm-place
```

`export` / `inspect` 调用当前 session 原生编解码器（不启动预览也不碰剪贴板）；`blueprint-place`（SDK 对应 `Blueprints.PlaceAsync`）组合原生 starter、坐标放置器与新建岛核验并自动结束预览。

## I/O 与完成查询

普通 `port-flow-snapshot` 与 `building-runtime-snapshot` 均不挂载计数 hook；需要接收件数统计时显式启停有界观察器：

```text
CLI port-flow-observation --action start --island-ids 12 --duration-ms 120000 --allow-write
CLI port-flow-observation --action status --token TOKEN
CLI port-flow-snapshot --id 12
CLI port-flow-observation --action stop --token TOKEN --allow-write
CLI --timeout 20 observe-io --island-ids 123,124 --duration-ms 3000 --interval-ms 250 --limit 200
```

`building_io_snapshot` 分别返回 `endpointReadComplete`、`geometryComplete`、`topologyComplete` 与 `valueReadComplete`，不伪造未知信号零值；虚拟端口经 [功能 Mod 服务](feature-services.md) 读取。

## 编程客户端接入（`Shapez2Automation.Sdk` & `Shapez2Automation.Session`）

`Shapez2Automation.Session` 向进程内调用方及 `.NET` 探针暴露 `AutomationSessionClient`（基于 `Shapez2Automation.Sdk`）：

```csharp
using System.Text.Json.Nodes;
using Shapez2Automation;

AutomationSessionClient client = AutomationSessionClient.Open(
    runDirectory, bridgeRoot, remainingProbeBudget, allowWrite: true);

JsonObject accepted = await client.SendAsync("create_fixture_batch",
    new Dictionary<string, string> {
        ["fixturesJson"] = fixtureBatchJson,
        ["confirmCreate"] = "true"
    }, TimeSpan.FromSeconds(45));
string commandId = accepted["id"]?.GetValue<string>()
    ?? throw new InvalidDataException("accepted command omitted its original ID");
JsonObject observed = await client.ObserveOperationAsync(commandId, TimeSpan.FromSeconds(45));
JsonObject placement = await client.PlaceBlueprintAsync(
    new BlueprintPlacementRequest(blueprintPath, null, 12010, 12010, 0),
    TimeSpan.FromSeconds(60));
```

- `Open` 绑定并锁定 `session.json` 中的进程、桥实例与存档 UUID；写入参数无需手工填写 `allowWrite` / `expectedBridgeInstanceId` / `expectedSavegameUuid`（由客户端自动注入，仍需传各命令专用确认参数如 `confirmCreate=true`）。
- 全部调用共享初始传入的 `remainingProbeBudget`，超时写操作保持原命令 ID 与 `unknown` 态，由 `ObserveOperationAsync` 恢复观察而不重复发写命令。
- 取消仅中止本地客户端等待，不会自动回滚游戏侧已提交的原生动作。
