[English](../../guides/automation-bridge-compatibility.md) | **简体中文**

# 兼容性与版本迁移

## 复制粘贴迁移

平台复制粘贴只保留 `copy-selection` / `paste-selection --token TOKEN`。两个命令均使用 session 内原生蓝图，不访问系统剪贴板；paste 必须传复制返回的 `data.blueprintToken`。原 `internal/clipboard` 命令已移除，调用方不得依赖旧 clipboard 响应或状态机。玩家快捷键与持久偏好保持原样。版本审计与验证边界见 [平台复制粘贴专项文档](internal-blueprint-copy-paste.md)。

## 当前版本

- Mod 版本：`0.1.0`
- CLI 版本：`0.1.0`
- SDK / Session / Contracts NuGet 版本：`0.1.0`
- 协议版本：`1`
- 桥 Mod ID：`local.Shapez2AutomationBridge`（门卫 Mod ID：`local.Shapez2AutomationModGate`）

## Shapez 2 / Shapez Shifter

`manifest.json` 当前声明：

- `GameVersionSupportRange = "*"`
- Shapez Shifter 依赖：`steam:3542611357`，`1.2.*`
- MonoMod.RuntimeDetour 依赖：`steam:3542712030`，`>=25.2.3`（桥 Mod 与 `Shapez2AutomationModGate` 共用）
- `AffectsSaveGames = false`
- `DisablesAchievements = false`

当前项目仍处于 `0.1.0` 预览阶段：游戏内桥与 Runner 以 Windows 为主运行平台（纯 .NET SDK / Session / CLI / MCP / xUnit 测试可跨平台构建运行），71 个生产命令中 44 个标记为 `stable`、27 个标记为 `experimental`。

发布前必须确认 `AffectsSaveGames=false` 仍然成立。

同装其他 Mod 时，按 [共存范围与验证要求](../../internal/bridge-compatibility-boundary.md#using-the-bridge-alongside-other-mods) 核对受影响的命令和版本组合。

上述协议/manifest 支持范围不等于原生 placement controller 的支持范围。`confirm-blueprint-placement-at-coordinate` 另有独立的显式兼容 profile，必须同时通过游戏 `version` 文件、可执行文件与程序集 SHA-256、ProductVersion 以及原生 tracker/processor 结构门禁；profile 的记录、升级和 fail-closed 规则见 [`native-placement-compatibility.md`](../../internal/native-placement-compatibility.md)。桥的整体所有权与 profile-only 更新边界见 [`bridge-compatibility-boundary.md`](../../internal/bridge-compatibility-boundary.md)。

## 协议兼容策略

`protocolVersion` 只在外部 JSON 契约发生不兼容变化时递增。以下变化通常不需要提升协议版本：

- 新增命令。
- 新增 optional 参数。
- 新增 response `data` 字段。
- 新增 `capabilities` 分类或说明字段。

以下变化必须提升协议版本：

- 删除 response envelope 字段。
- 改变字段类型。
- 改变写入门禁语义。
- 改变既有命令的 `phase` 或 `destructive` / `requiresWrite` 标记。

## 客户端兼容入口

推荐 CLI 入口：

```powershell
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj --
```

当前 MCP 入口：

```powershell
dotnet run --project .\tools\Shapez2AutomationMcp\Shapez2AutomationMcp.csproj
```
