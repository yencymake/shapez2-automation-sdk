[English](../../guides/feature-services.md) | **简体中文**

# 功能 Mod 服务契约

自动化桥只提供发现、权限核验、请求转发和结果观察。可选功能 Mod 各自持有业务动作、原生控制器调用、运行期绑定、配置与虚拟端口生命周期；游戏内 UI 与自动化调用应进入同一个 Mod 服务，不在桥内拼装专用 payload。

本协议标记为 `experimental`。未安装任何 Provider 时，`feature-services` 正常返回空列表，桥其余能力不受影响；若指定了不存在或实例已变更的 Provider，桥明确拒绝请求，不反射搜寻私有类型，也不通过 UI 按钮兜底。

多个 Mod 可同时注册不同的服务 ID。`feature-services` 的 `services` 返回描述符有效的服务；无效描述符会列出在 `invalidServices` 中（含 `serviceId`、`serviceInstanceId`、`errorCode`、`message`），对其调用直接返回 `service/invalid-descriptor`。

## 消费入口

以下 CLI 命令（或通过 MCP `shapez2_automation_feature_*` 工具及 `Shapez2AutomationSdk.Features`）均可直接使用：

```text
CLI feature-services
CLI feature-action --service-id SERVICE --expected-service-instance-id INSTANCE --action ACTION --island-ids IDS --allow-write --confirm-action
CLI feature-operation-status --service-id SERVICE --expected-service-instance-id INSTANCE --operation-id ORIGINAL_OPERATION_ID
CLI feature-io-snapshot --service-id SERVICE --expected-service-instance-id INSTANCE --island-ids IDS
```

写操作同时要求固定测试存档写门、`allowWrite`、显式 `--confirm-action` 与匹配的当前 `serviceInstanceId`。`--dry-run` 仅在 Provider 声明 `supportsDryRun=true` 并实现 preflight 时可用。

桥在派发前以持久化命令 ID 作为 `operationId`；Provider 必须保留该 ID 并按幂等语义重放相同请求或拒绝目标冲突，在超时或未知错误时允许调用方持原 ID 查询 `feature-operation-status`（若会话或服务实例身份改变则拒绝恢复）。

虚拟端口由 Provider 提供稳定逻辑 key、介质/角色、物理实体身份与位置、读取状态及独立完整度；桥不将历史蓝图 ID 冒充当前对象，也不编造库存或吞吐结论。

## Provider 接入（零外部 DLL 依赖）

Provider Mod 只需链接源码包 `Shapez2Automation.Contracts.Sources`（或源码中的 `src/Shapez2Automation.Contracts/FeatureServiceRegistry.cs` + `FeatureServiceSdk.cs`；发布包位于 `contracts/`）。注册表在当前 AppDomain 仅通过 BCL 类型与委托通信，无需额外安装契约 DLL，也不引用 `Shapez2AutomationBridge.dll`。

推荐配合零依赖强类型封装 `FeatureServiceSdk.cs`：

- 使用 `FeatureServiceHost.Create(serviceId, maxTrackedOperations)` 声明动作、preflight、状态查询与 I/O 快照处理器，自动生成合规 `descriptorJson`。
- 通过 `FeatureInvocationRequest.TryGet*` 读取参数，使用有界幂等操作台账与 `UseBuiltInOperationStatus()`（配合 `MarkOperationSucceeded` / `MarkOperationFailed` 并校验 `savegameInternalUuid`）输出标准 `FeatureInvocationResponse`。
- 使用 `FeatureJsonObject`、`FeatureIoEndpoint` 与 `FeatureIoSnapshotBuilder` 构造规范化的虚拟端口快照。
- 初始化时调用 `FeatureServiceRegistry.Register(id, descriptorJson, callback)` 保留返回的释放句柄（`IDisposable`），在 Mod `Dispose` 时精确注销自身注册。

回调在桥的主线程命令泵上触发，动作应排入 Mod 既有动作队列并遵守固定测试存档与 `allowWrite` 检查；失败时返回稳定的 `errorCode`、`message` 与 `data.nextAction`。描述符格式详见 `schemas/shapez2-automation/feature-service.schema.json`。
