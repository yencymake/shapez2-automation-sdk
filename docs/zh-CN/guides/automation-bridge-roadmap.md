[English](../../guides/automation-bridge-roadmap.md) | **简体中文**

# 自动化桥路线图

本项目负责通用调用、观测、验证和资源生命周期。协议与控制权语义分别以 [协议规范](automation-bridge-protocol.md) 和 [权威控制路径](../../internal/automation-control-authority.md) 为准；当前已验证基线与最新进展见 [当前状态](../../current.md)。

## 已完成能力（`0.1.0`）

- 文件命令／响应传输、`capabilities` 目录、精确 session／profile 绑定、固定测试档写门与破坏性确认。
- 独立跨平台 .NET 客户端包（`Shapez2Automation.Sdk`）、会话编排包（`Shapez2Automation.Session`）与零依赖源码 Provider SDK（`Shapez2Automation.Contracts.Sources`）。
- C# CLI、stdio MCP 服务、严格退出码、结构化 `failure` 诊断与 `failure-bundle` 一键现场收集。
- 公开 session 生命周期引擎与 `AutomationSessionClient`、外部 `.NET` probe 组合、原始 operation ID 观察、精确资源台账及 `session-close` / `session-audit`。
- 原生蓝图导出／检查／显式坐标放置、无剪贴板平台复制粘贴、已有建筑配置与几何布局编辑，以及原生完成／undo 核验。
- 显式有界流量观察器与物品／流体／信号端点快照；按读取、几何、拓扑与值分别汇报资格。
- 可选功能 Mod 服务发现、动作转发、有界幂等查询与虚拟端口契约。
- 可选前置门卫 `Shapez2AutomationModGate`（含原生 `HUDToggleControl` 多语言 UI 与 `disabled-mods.txt` / 启动参数屏蔽）。
- 隔离候选输出、可逆安装／精确恢复、独立发布 ZIP／NuGet 打包、仓库外运行包验证与 xUnit 自动化测试套件。

以上能力各自保留 `experimental` 与有限 fixture 边界，不代表任意玩家复杂布局都已通过。默认桥与发布包不包含生成器配额算法（仅隔离 `fixture-extension` 构建含配额 hooks）。

## 后续演进方向（按需推进）

- [ ] 推送仓库并验证 GitHub Actions 双平台 CI 与自动发布工作流（`release.yml`）。
- [ ] 解耦 `Shapez2Automation.Sdk.Tests` 对 `Shapez2AutomationTooling` 的构建依赖，并按需拆分较大单文件（见 [维护清单](../../internal/maintenance-backlog.md)）。
- [ ] 扩展更多设备／布局的连接器、拓扑及运行值资格（未知数据保持未确认）。
- [ ] 扩展更多配置解码与非平台蓝图的精确实体／变换覆盖。
- [ ] 为 Runner scenario 增加专用几何／功能比较器。
- [ ] 在明确需求下支持离线存档副本结构编辑（复用正式序列化与游戏重载验证）以及带精确身份与时钟绑定的通用捕获／重放材料。

项目不重复造游戏已有逻辑，也不为尚未出现的覆盖需求提前提高部署门槛。
