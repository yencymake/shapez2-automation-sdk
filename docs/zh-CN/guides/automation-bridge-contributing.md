[English](../../guides/automation-bridge-contributing.md) | **简体中文**

# 贡献指南

## 接受范围

优先接受以下针对自动化桥核心与公开 SDK 的改动：

- 文件桥协议与 Schema 契约
- `Shapez2Automation.Sdk`、`Shapez2Automation.Session` 与 `Shapez2Automation.Contracts`
- C# CLI / MCP 包装器
- 通用离线 scenario / fixture / xUnit 验证
- 发布门禁与双语文档（对外英文主版 + `docs/zh-CN/` 中文备选同步更新）
- 安全写入门禁与资产隔离

## 开发规范

- 新增桥命令必须出现在 `capabilities` 与协议文档中。
- 写入命令必须要求 `allowWrite`，破坏性命令必须标记 `destructive=true` 并附显式确认参数。
- 新 Runner scenario 必须通过 C# Tooling `validate` 与 Runner `dry-run`。
- 新增 AI/MCP 能力应优先提供 compact / summary 输出以降低 token 开销。
- 仓库内所有脚本与辅助工具统一使用 C# / .NET，禁止引入 Python。

## 验证门禁

提交前在仓库根目录运行：

```powershell
dotnet build .\Shapez2AutomationSdk.Portable.sln
dotnet test .\Shapez2AutomationSdk.Portable.sln --filter "Category!=GameDependent"
dotnet run --project .\tools\Shapez2AutomationTooling\Shapez2AutomationTooling.csproj -- verify
```

无本机游戏安装环境时，可通过 `Shapez2AutomationSdk.Portable.sln`、多目标打包构建（`-p:MultiTargetSdk=true`）及 `.github/workflows/ci.yml` 中的纯 .NET 检查验证 SDK、CLI、MCP 与离线 xUnit 测试；涉及游戏实机的验证应通过 canonical Runner 在隔离运行记录中单独记录，不替代离线门禁。

## 文档同步

- **Core 能力变更**：同步更新 [`automation-bridge.md`](automation-bridge.md)、[`automation-bridge-protocol.md`](automation-bridge-protocol.md)、[`automation-ai-skill.md`](automation-ai-skill.md) 及其英文主版。
- **发布材料变更**：同步更新 [`../../../README.md`](../../../README.md)、[`../../../README.zh-CN.md`](../../../README.zh-CN.md)（打包时 `build-release` 自动从 `README.md` 生成包内 `docs/automation-bridge-readme.md`）、[`automation-bridge-release.md`](automation-bridge-release.md)、[`automation-bridge-install.md`](automation-bridge-install.md)、[`automation-bridge-compatibility.md`](automation-bridge-compatibility.md)、[`automation-bridge-known-limitations.md`](automation-bridge-known-limitations.md) 与 [`automation-bridge-changelog.md`](automation-bridge-changelog.md)。
