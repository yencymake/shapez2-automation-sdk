[English](../../guides/internal-blueprint-copy-paste.md) | **简体中文**

# 无系统剪贴板的平台复制粘贴

`copy-selection` 与 `paste-selection` 是唯二的平台复制粘贴接口，均为 `controlPath=game-event`、`stability=experimental` 的写命令。它们复用游戏原生蓝图事件与 session 内存导出代码，**绝不读写系统剪贴板**，也不影响玩家手动 `Ctrl+C` / `Ctrl+V`。

## 使用方式

```powershell
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- next-step
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- select-islands --island-ids 12,13 --allow-write
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- copy-selection --allow-write
```

记录响应返回的 `data.blueprintToken`。`copy-selection` 已同步开启原生蓝图预览，单次放置可直接衔接实验性 `confirm-blueprint-placement-at-coordinate --x X --y Y --z Z --rotation 0 --allow-write`；如需取消预览后再粘贴：

```powershell
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- stop-blueprint --allow-write
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- paste-selection --token TOKEN --allow-write
```

- 两者均要求目标固定测试存档、`writeCommandsAllowed=true`、`allowWrite=true` 且当前无活动 placer。
- 成功响应只代表原生预览已就绪，不代表放置成功；实际位置、建筑数量、旋转与配置完整性需由调用方按 [批量快照](batch-operations.md) 独立核验。

## 生命周期与自动复制抑制

- 每个 bridge 实例只保留最新一份导出编码与 `blueprintToken`，新复制覆盖旧 token；切换 session、返回主菜单或卸载时自动清空，不落盘、不跨存档复用。
- `copy-selection` 调用原生 `StartIslandBlueprintPlacementFromPlayerSelection` 并通过当前 session exporter/importer 往返校验蓝图定义、坐标与配置字节。
- `NativeBlueprintClipboardScope` 仅在原生事件同步作用域内暂时抑制已审计模块（`SPZGameAssembly` MVID `e28180c4-b9eb-451f-9843-74884d821060`、`Game.Hud` MVID `c0898f8e-038b-45b2-ac1c-a58f6a3c64a6`）的 `_Value` 内存标志位并在 `finally` 中恢复原值，**不触发设置通知或写盘持久化**；模块身份或字段不匹配时 fail-closed 拒绝执行。
- 自动化操作仍会按游戏原生逻辑消耗当前选择并推入蓝图历史（最多保留 20 项）。

## 验证入口

离线 `check`/`verify` 覆盖 token 失效、作用域抑制与恢复；实机窄范围 pilot 可执行：

```powershell
dotnet run --project .\tools\Shapez2AutomationRunner\Shapez2AutomationRunner.csproj -- session-ready -SessionProbeProject <repo-root>\tools\Shapez2InternalBlueprintProbe\Shapez2InternalBlueprintProbe.csproj -ArtifactsDir <abs-run-dir> -StatusPath <abs-status-path>
```

坐标放置兼容门禁详见 [`native-placement-compatibility.md`](../../internal/native-placement-compatibility.md)。
