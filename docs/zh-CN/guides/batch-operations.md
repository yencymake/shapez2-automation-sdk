[English](../../guides/batch-operations.md) | **简体中文**

# 批量操作与直接调用

以下多平台批量操作接口均为 `experimental`。桥通过游戏原生事件与官方蓝图放置链工作，不发送桌面键盘或鼠标输入；MCP `shapez2_automation_run_command` 可传递同样参数。

## 精确批量删除

1. `delete-islands --island-ids 12,13 --dry-run`：只读预检，返回 `planToken`、`expectedCount`、`expectedFingerprint`、`bridgeInstanceId` 与 `savegameInternalUuid`。计划绑定当前 session 实际对象并保留范围外原生布局摘要，不改变选择。
2. `select-islands --island-ids 12,13 --allow-write`：通过原生 controller 选择精确目标集合。
3. 使用预检返回的原值执行删除：

```text
delete-islands --island-ids 12,13 --plan-token TOKEN --expected-count 2 --expected-fingerprint HASH --expected-bridge-instance-id INSTANCE --expected-savegame-uuid UUID --allow-write --confirm-delete
```

执行前会再次核对 session、选择集合、数量/SHA-256 指纹与布局。通过后只调用一次 `RequestIslandMassSelectDeleteSelection`；计划在执行前消费，失败时禁止重用同一计划，也没有逐个删除或 UI 按钮回退。

初始响应 `accepted=true,state=pending` 仅表示事件已发出；使用 `island-operation-status --plan-token TOKEN` 或附加 `--wait-complete` 观察终态（全局 `--timeout` 控制整体等待上限，可与 `--completion-timeout-ms` 配合使用）。

`succeeded` 要求目标 ID 全部消失、范围外平台布局与原生配置摘要不变且 undo stack 增加一个动作（随后可显式调用一次 `undo-player-action --allow-write` 并独立核验恢复）。

## 批量 Fixture 与完成观察

```text
create-fixture-batch --file samples/fixture-batch.json --dry-run
create-fixture-batch --file samples/fixture-batch.json --allow-write --confirm-create --wait-ready
fixture-batch-status --operation-id TOKEN
```

- 输入契约见 `schemas/shapez2-automation/fixture-batch.schema.json`：建筑坐标与旋转遵循原生 `IslandTileTransform` 的世界对齐轴，平台旋转不会自动叠加到建筑朝向。
- 若 `completionDeadlineExceeded=true` 且 `nativePlacementFinished=false`，原生动作仍持有执行，调用方应保留资源所有权并持原 token 继续观察，不要清理或重发。
- `succeeded` 要求全部平台与建筑的数量、definition、变换及原生配置字节都匹配计划；`connectionsVerified=false` 明确表示不代替拓扑或真实吞吐验证。

## 批量快照与坐标空间

`island-batch-snapshot --island-ids 12,13 --coordinate-space global|island-local` 返回精确平台集合（任何缺失 ID 直接失败，不受 `list-islands` 500 项限制），包含 `expectedFingerprint` 与不含实体 ID / 全局偏移的规范化 `layout` 及 `localLayoutSha256`，可直接用于跨位置克隆比对。

## 图标按钮与稳定路径

`ui-buttons --filter HUDIslandMassSelection` 列出匹配按钮的 `buttonPath`、`instanceId`、可用态与子文本（含无文本图标按钮）；调用时使用精确路径与实例锁：

```text
ui-button-status --button-path EXACT_PATH --expected-instance-id INSTANCE
click-ui-button --button-path EXACT_PATH --expected-instance-id INSTANCE --allow-write
```

## 公共 C# 客户端（`Shapez2Automation.Sdk`）

外部 .NET 工程直接引用 `Shapez2Automation.Sdk`（无需派生 CLI 进程）：

```csharp
var client = new AutomationBridgeClient(absoluteBridgeRoot);
JsonObject result = await client.SendAsync("island_batch_snapshot",
    new Dictionary<string, string> { ["islandIds"] = "12,13", ["coordinateSpace"] = "island-local" },
    TimeSpan.FromSeconds(10), cancellationToken);
if (result["ok"]?.GetValue<bool>() != true) throw new InvalidOperationException(result.ToJsonString());
```

`SendAsync` 基于文件就绪与 250ms 回退节奏等待原子响应，不读取 `state.json`；`SendBatchAsync` 顺序发送命令并在首个拒绝时停止；`SendAndWaitAsync` 针对异步操作按原 token 轮询状态，取消或超时只中止等待，不回滚已提交游戏动作。

## 验证边界

有界实机批量回归入口为 `Shapez2BuildingAcceptance batch-live ABS_FRESH_RUN_DIR ABS_CANDIDATE_DLL`，复用可逆安装、canonical Runner 与固定存档哈希比对；部署请使用 `Shapez2AutomationTooling install-bridge`，离线验收细节见 [`building-acceptance.md`](../../internal/building-acceptance.md)。
