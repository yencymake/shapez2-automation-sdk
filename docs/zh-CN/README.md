[English](../README.md) | **简体中文**

# 文档入口

本页定义文档职责和权威顺序，避免公开 README、发布材料、协议和路线图互相覆盖。面向外部开发者的中文指南位于 [`guides/`](guides/automation-bridge.md)（英文权威版本位于 [`../guides/`](../guides/automation-bridge.md)），维护者内部边界、验收与深度诊断规范位于 [`../internal/`](../internal/project-split.md)。

## 阅读顺序

1. [`../../README.zh-CN.md`](../../README.zh-CN.md)：公开项目入口、快速开始和安全模型。
2. [`../current.md`](../current.md)：当前主路径、本地工作树注意事项和精确下一步。
3. [`guides/automation-bridge.md`](guides/automation-bridge.md)：完整能力与开发工作流。
4. [`guides/automation-bridge-protocol.md`](guides/automation-bridge-protocol.md)：协议、命令 envelope、状态和兼容语义。
5. [`../internal/automation-control-authority.md`](../internal/automation-control-authority.md)：写操作的游戏与可选 provider 权威入口及 fixture 边界。
6. [`../internal/project-split.md`](../internal/project-split.md)：通用模块边界和目录职责。
7. [`guides/automation-bridge-roadmap.md`](guides/automation-bridge-roadmap.md)：未完成的工程路线，不覆盖已经确认的协议和安全约束。

## 面向外部开发者与工作流 (`docs/zh-CN/guides/`)

- [`guides/usability-workflows.md`](guides/usability-workflows.md)：本地帮助、严格退出码、候选构建、会话恢复、声明式矩阵、布局、蓝图和 I/O。
- [`guides/feature-services.md`](guides/feature-services.md)：可选功能 Mod 的注册、动作转发、独立完成查询和虚拟端口；桥不持有功能行为。
- [`guides/batch-operations.md`](guides/batch-operations.md)：精确原生批量删除、fixture 批次完成观察、批量快照、图标按钮路径及公共 C# 客户端。
- [`guides/building-editing.md`](guides/building-editing.md)：已有岛内建筑的原生配置适配、增删移动旋转替换；累计配额仅属显式 fixture-extension 测试构建。
- [`guides/session-probe-runner.md`](guides/session-probe-runner.md)：公开 session／客户端的外部 probe 组合，以及固定存档就绪后的 Runner 诊断入口。
- [`guides/native-sdk-reference.md`](guides/native-sdk-reference.md)：原生模拟对照工具的离线快速开始、版本审计、场景回放与成本采样。
- [`guides/mod-toggle.md`](guides/mod-toggle.md)：测试用 mod 列出、本地启停、快照恢复、创意工坊状态定位诊断、启动参数透传与 `ModGate` 原生切换 UI。
- [`guides/graphics-settings.md`](guides/graphics-settings.md)：原生画质读取、最低预设、白名单修改及 Runner 精确恢复。
- [`guides/internal-blueprint-copy-paste.md`](guides/internal-blueprint-copy-paste.md)：原生蓝图事件和 session token 的无系统剪贴板平台复制粘贴。
- [`guides/test-save-profile.md`](guides/test-save-profile.md)：独立目标存档配置、只读默认状态和临时安装恢复。
- [`guides/automation-bridge-install.md`](guides/automation-bridge-install.md)：安装与本机配置。
- [`guides/automation-bridge-compatibility.md`](guides/automation-bridge-compatibility.md)：兼容入口和迁移策略。
- [`guides/automation-ai-skill.md`](guides/automation-ai-skill.md)：AI/MCP 使用约定。
- [`guides/csharp-toolchain.md`](guides/csharp-toolchain.md)：C# 工具链、临时进程编排和禁止 Python 回流的门禁。
- [`guides/automation-bridge-release.md`](guides/automation-bridge-release.md) 与 [`guides/automation-bridge-release-zip.md`](guides/automation-bridge-release-zip.md)：发布流程和包结构。
- [`guides/automation-bridge-known-limitations.md`](guides/automation-bridge-known-limitations.md)、[`guides/automation-bridge-contributing.md`](guides/automation-bridge-contributing.md)、[`guides/automation-bridge-changelog.md`](guides/automation-bridge-changelog.md)：发布支持材料。

## 内部架构边界、验收与深度诊断 (`docs/internal/`)

- [`../internal/project-split.md`](../internal/project-split.md)：通用模块边界和目录职责。
- [`../internal/automation-control-authority.md`](../internal/automation-control-authority.md)：写操作的游戏与可选 provider 权威入口及 fixture 边界。
- [`../internal/bridge-compatibility-boundary.md`](../internal/bridge-compatibility-boundary.md)：桥功能所有权、profile-only 更新边界和 API 迁移规则。
- [`../internal/native-placement-compatibility.md`](../internal/native-placement-compatibility.md)：原生蓝图 placement controller 的版本 profile、结构门禁和升级流程。
- [`../internal/building-acceptance.md`](../internal/building-acceptance.md)：真实桥命令、原生地图/WIP/撤销的通用验收，以及隔离测试构建的历史配额对照。
- [`../internal/placement-event-observation.md`](../internal/placement-event-observation.md)：fixed-save A/B probe 使用的有界、旁路式原生放置事件观察器。
- [`../internal/coordinate-blueprint-placement-plan.md`](../internal/coordinate-blueprint-placement-plan.md)：显式坐标放置控制器的 fixed-save A/B 门禁与压力测试前置条件。
- [`../internal/maintenance-backlog.md`](../internal/maintenance-backlog.md)：已识别的维护工作与后续拆分项。
