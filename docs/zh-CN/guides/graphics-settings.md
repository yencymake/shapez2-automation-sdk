[English](../../guides/graphics-settings.md) | **简体中文**

# 原生图形设置与性能对照

`graphics-settings-snapshot` 只读当前 session 的 12 个原生画质选项，返回 `id`、`currentValue`、`allowedValues`、`actualValue`、`appliedMatchesRequested`（旧别名 `effective`）、`requiresRestart` 与实际渲染消费者 `evidence`（Schema 见 `schemas/shapez2-automation/graphics-settings-snapshot.schema.json`）。默认同时生成绑定当前会话的 `snapshotToken`，传 `--observe-only` 时不签发 token。

## 原生控制权威与白名单

适配器通过当前 session 容器中的 `GraphicSettings` 执行：`GameSetting.TrySetFromString` 修改单项，`GraphicSettings.ApplyGraphicPreset` 应用原生 `minimal` 预设，并由 `GameSessionOrchestrator.OnGraphicSettingsChanged` 与 `DrawManager` / `MapCuller` 自动重算 LOD，**绝不直接改写 Unity QualitySettings 或跳过预设**。

最低预设修改 10 项（`chromatic-aberration` 与 `vignette` 不在原生预设中，保持原值），**不改变分辨率、窗口模式、显示器、VSync、帧率上限或模拟速率**（这些保留项在快照与恢复前后严禁被外部篡改）。

| 白名单 `id` | 允许取值 | 实际生效消费者证据 |
| --- | --- | --- |
| `antialiasing` | `Off, Smaa, MSAA2, MSAA4` | Camera AA 模式、allowMSAA、URP MSAA |
| `shader-quality` | `Minimum, Low, Medium, High, Extreme` | Shader LOD 与材质最小 LOD |
| `ambient-occlusion` | `Off, Low, Medium, High, Extreme` | HBAO active、强度、半径与 renderer feature |
| `shadow-quality` | `Off, Low, Medium, High, Extreme` | 阴影开关、分辨率、软阴影、距离与 cascade |
| `background-details` | `Minimum, Low, Medium, High` | `SpaceTheme` 读取的设置实例 |
| `island-details` | `Minimum, Low, Medium, High` | Island 最小 LOD |
| `building-details` | `Minimum, Low, Medium, High` | Building LOD offset/minimum |
| `chromatic-aberration`, `vignette` | `false, true` | UI 后处理材质 strength |
| `anisotropic-filtering` | `false, true` | Unity 实际 filtering 状态（仅读取） |
| `post-processing` | `false, true` | Volume 组件启用态与 outline override |
| `interface-effects` | `false, true` | 全部 UI 材质 keyword 状态 |

支持范围受当前已审计渲染与设置模块 MVID 约束，遇不支持或 `RequiresRestart=true` 的项明确拒绝。

## CLI、MCP 与 SDK 作用域

```powershell
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- graphics-settings-snapshot
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- graphics-settings-minimal --token TOKEN --allow-write
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- graphics-settings-set --token TOKEN --option shadow-quality --value Off --allow-write
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- graphics-settings-restore --token TOKEN --allow-write
```

- 写操作需要 `test-save.txt` 目标存档、两项写门与未过期的会话级 `TOKEN`（单会话最多 32 个未消费 token，恢复成功后消费）。
- MCP 工具为 `shapez2_automation_graphics_settings`（`action: snapshot|minimal|set|restore`）。
- .NET 客户端推荐使用 `await using var gfx = await writeSdk.Graphics.EnterMinimalScopeAsync();`，离开作用域自动恢复原画质。

## Runner 集成

Runner 在支持 `-GraphicsPreset minimal --allow-write -ArtifactsDir <绝对目录>` 时，会在固定存档就绪后快照并切换 minimal，并在任务成功或异常后的 `finally` 阶段精准恢复与核验存档哈希未变（此模式禁止 `-KeepGameOpen`）。
