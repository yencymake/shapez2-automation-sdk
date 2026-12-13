[English](../../guides/building-editing.md) | **简体中文**

# 现有岛内建筑编辑与生成器累计配额

以下接口当前均为 `experimental`；离线构建与 SDK 测试通过不替代游戏内实机验收。

## 读取与修改建筑配置

```text
building-configuration --building-id ID
set-building-configuration --building-id ID --property NAME --value TEXT --expected-value OLD --dry-run
set-building-configuration --building-id ID --property NAME --value TEXT --expected-value OLD --allow-write
```

`building-configuration` 返回 `building`（含几何编辑所需的 `editToken`）、`before.configurationType`、`before.properties` 与合法取值范围；不支持配置的建筑返回 `supported=false`，未知配置类型不猜测字段。当前完整适配全部七种原生 `IBuildingConfiguration`：

| 配置类型 | `property` | `value` 说明 |
| --- | --- | --- |
| 形状生成器 | `shapeCode` | 原生 factory 可解析的 shape hash；空字符串表示清空 |
| 流体生成器 | `fluidColor` | 当前模式颜色代码（如 `r`），响应中返回全部允许值 |
| 标签 | `text` | 原样保留空格与换行，最多 512 字符 |
| 按钮 | `toggleState` | `true` / `false` |
| 常量信号 | `signal` | `null`、`conflict`、32 位整数、`color-r` 或形状代码 |
| 比较器 | `comparison` | `Equal`、`GreaterEqual`、`Greater`、`Less`、`LessEqual`、`NotEqual` |
| 全局信号接收器 | `randomGoalIndex` | 有效零起始随机目标频道索引 |

修改通过原生侧栏 setter 执行，不入撤销栈；`expected-value` 必须匹配当前规范值（若文本以 `--` 开头，CLI 可使用 `--value-json` / `--expected-value-json` 传 JSON 字面量）。

## 已有岛内增删、移动、旋转与替换

```text
edit-building --action add --island-id ID --definition DEFINITION --x X --y Y --z Z --rotation 0 --dry-run
edit-building --action move --building-id ID --expected-edit-token TOKEN --x X --y Y --z Z --dry-run
edit-building --action rotate --building-id ID --expected-edit-token TOKEN --rotation 1 --dry-run
edit-building --action replace --building-id ID --expected-edit-token TOKEN --definition DEFINITION --dry-run
edit-building --action delete --building-id ID --expected-edit-token TOKEN --dry-run
```

正式执行时将 `--dry-run` 替换为 `--allow-write --confirm-edit`（`rotation` 为 0–3 绝对方向，`move` 可选 `--island-id` 指定目标岛）。所有操作均经原生 `ActionModifyBuildings.IsPossible` 与 `PlayerActionManager.TryExecuteActionImmediate` 执行，不强行覆盖障碍物：

- `move` / `rotate` 复用原生撤销快照序列化保留配置与模拟状态；
- `replace` 始终使用新 definition 的原生默认配置；
- `delete` / `replace` 记录原生撤销动作，可通过 `undo-player-action` 撤销；部分失败明确报错而不隐式回滚。

## 累计输出配额（仅隔离测试扩展构建）

> 默认桥与发布 ZIP **不包含**累计配额 hooks，直接调用返回 `test-build-required`。只有显式使用 `-p:EnableFixtureExtensions=true` 构建的隔离测试产物（输出至 `artifacts/build-fixture/Shapez2AutomationBridge/`，`buildProfile=fixture-extensions`）才包含该功能，`install-bridge` 与 `build-release` 拒绝安装或打包测试 DLL。

```text
generator-quota --building-id ID --action set --quantity 100 --unit items --allow-write
generator-quota --building-id ID --action set --quantity 1.25 --unit liters --allow-write
generator-quota --building-id ID --action status
generator-quota --building-id ID --action clear --allow-write
```

- 形状按设置后新增输出件数计数，流体按 `FluidUnit`（`38419920000 units/L`）精确计数下游实际接收量；
- 已设配额须先 `clear` 才能重新设定，`status.bindingValid` 用于核查对象是否被外部重建；
- 配额 hooks 仅挂载在通过 MVID/IL 审计的生成器与流体路径，不写入存档，随 `clear`、会话切换或桥卸载自动释放。

## 离线与验收入口

`verify` 与 `Shapez2BuildingAcceptance` 覆盖请求输入校验（`BuildingEditInputFixtures`）、真实 CLI 传参（`BuildingEditCliFixtures`）、7 种原生配置对象与配额回放（`Shapez2NativeSdkReference`）及游戏 DLL MVID/IL 合同审计（`Shapez2BuildingConfigurationAudit`）。详情见 [`building-acceptance.md`](../../internal/building-acceptance.md)。
