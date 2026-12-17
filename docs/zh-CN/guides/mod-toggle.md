[English](../../guides/mod-toggle.md) | **简体中文**

# Mod 启停、快照恢复、启动参数透传与前置门卫

本页是测试用 Mod 启停能力的权威参考。SDK 提供离线目录 listing、本地 Mod 启停、快照与恢复、Workshop 状态定位诊断、启动参数原样透传，以及不挪目录的前置门卫 Mod（`Shapez2AutomationModGate`）。

## 能力概览

| CLI | SDK（`Shapez2Automation`） | 写入目标 | 说明 |
| --- | --- | --- | --- |
| `mods-list` | `GameModCatalog.List()` | 无 | 列出本地与 Steam 创意工坊 Mod：`id`、manifest 信息、依赖与状态 |
| `mods-snapshot --file ABS` | `CreateSnapshot(path)` | 仅新建快照文件 | 记录本地 Mod 的目录名、状态与 manifest 哈希 |
| `mods-restore --file ABS --allow-write` | `Restore(path, allowWrite)` | 移动本地 Mod 目录 | 预检全部冲突并幂等恢复（忽略未知项） |
| `mods-enable` / `mods-disable --mod ID --allow-write` | `Enable` / `Disable` / `SetEnabled` | 移动本地 Mod 目录 | 仅操作本地 Mod |
| `mods-locate-state --action capture\|compare --file ABS` | `ModStateProbe` | 仅新建捕获文件 | 只读追踪游戏持久目录文件变更 |
| `session-prepare --launch --game-arg VALUE` | `SessionPrepareOptions.GameArgs` | 启动参数 | 原样透传并记录到 `session.json` |

公共目录选项：`--data-dir PATH`（默认 `SPZ2_PERSISTENT` / `%USERPROFILE%\AppData\LocalLow\tobspr Games\shapez 2`）、`--workshop-dir PATH`（可重复，自动读取 `SPZ2_WORKSHOP_CONTENT` 与 Steam `libraryfolders.vdf`）。

## 本地与创意工坊 Mod 规则

- **本地 Mod**（`local:<目录名>`）：启用目录位于 `mods\`，停用目录位于 `disabled-mods\`；`--mod` 支持 `id`、目录名、manifest `Name` 或 `Title`（存在歧义时拒绝）。写操作必须显式 `--allow-write`、游戏进程 `shapez 2` 未运行、目标路径未被占用且持有 `.shapez2-automation-mods.lock`。
- **创意工坊 Mod**（`steam:<工坊 ID>`）：游戏未公开单 Mod 启用持久化机制，因此离线 `mods-list` 报告 `state=unknown`（`workshop-enable-state-location-unverified`），离线 `mods-enable`/`mods-disable`/`mods-restore` 拒绝改写且绝不订阅或退订工坊条目。

## 启动参数透传

`session-prepare --launch --game-arg VALUE` 与 Runner `-GameArg VALUE` 仅支持 `Background` 启动模式（最多 32 项、单值最长 1024 字符、不可为空或含控制字符），原样记录于 `session.json`（`SessionSnapshot.GameArgs`）与 `runner-status.json`。

## 前置门卫 Mod（`Shapez2AutomationModGate`）

当需要临时屏蔽 Steam 创意工坊 Mod 或避免在本地反复移动目录时，安装可选前置门卫 `src/Shapez2AutomationModGate`（发布包内 `mod-gate/`）：

- **拦截机制**：仅依赖 `steam:3542712030`（`MonoMod.RuntimeDetour`），在拓扑序上先于依赖 HarmonyX / ShapezShifter 的 Mod 实例化；Hook `Game.Core.Modding.Loading.ModAssemblyLoader.TryLoadingModAssemblies`，命中屏蔽规则时跳过 `Assembly.LoadFrom` 与 `IMod` 实例化并返回 `true`，因此**不写入 `_NotLoadedMods`、不弹出缺失依赖警告弹窗、不移动目录、也不退订工坊**。
- **游戏内原生多语言切换 UI**：在游戏主菜单 Mod 列表（`HUDModMenuEntry`）接入原生 `HUDToggleControl` 开关控件（模板不可用时自动降级为精简自适应按钮），并根据游戏 `Core.Localization` 当前语言自动显示英文（默认）、简体中文或繁体中文状态后缀：
  - 受保护核心模块（`local:Shapez2AutomationModGate` 与 `steam:3542712030`）置为不可交互；
  - 其余 Mod 点击后原子写入持久化清单并立即显示 `[Disable on restart]` / `[下次重启后禁用]`、`[Disabled]` / `[已禁用]`、`[Enable on restart]` / `[下次重启后启用]`。
- **配置文件与单次启动覆盖**：
  - 持久清单：`<SPZ2_PERSISTENT>/Shapez2AutomationModGate/disabled-mods.txt`（支持每行或逗号/分号分隔 `steam:<id>`、`local:<folder>`、裸 ID 或标题，`#` 为注释）。
  - 单次参数覆盖：支持通过 `--game-arg` 传递 `--spz2-disable-mod=<id>` 与 `--spz2-enable-mod=<id>`。

## 验证覆盖

离线 `ModToggleAndBootPolicyTests`（[ModToggleFixtures.cs](../../../tests/Shapez2Automation.Sdk.Tests/Fixtures/ModToggleFixtures.cs)）覆盖目录枚举、写门禁、原子锁、快照幂等恢复、`ModGatePolicy` 规则及 `ModGateLocalization` 多语言格式校验；实机证据详见 [当前状态](../../current.md)。
