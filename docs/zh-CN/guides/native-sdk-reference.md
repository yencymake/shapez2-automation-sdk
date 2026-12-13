[English](../../guides/native-sdk-reference.md) | **简体中文**

# 原生模拟对照（Native Simulation Reference）

使用固定输入与更新顺序直接运行 Shapez 2 原生模拟组件，观察每个输入窗口的准入、状态摘要与最终产出。游戏逻辑来自本机安装的游戏 DLL，离线执行无需启动游戏或安装桥 Mod。

## 快速开始

需要本仓库源码、.NET 9 SDK，以及 `SPZ2_PATH` 指向匹配游戏版本的 `shapez 2_Data/Managed`（或通过 `Shapez2AutomationTooling verify` 自动发现）。工具同时核验已加载程序集的 MVID 与磁盘原件 SHA-256。

```powershell
dotnet run --project tools/Shapez2NativeSdkReference -- verify artifacts/my-sdk-check
dotnet run --project tools/Shapez2NativeSdkReference -- replay artifacts/my-sdk-check/phase-119.spec.json artifacts/my-sdk-check/phase-119.replay.json
```

先查看 `summary.json`、`audit.json` 与 `*.spec.json` / `*.replay.json`（按每个窗口的 `admissions`、`digest` 与 `finalState` 严格零容差对照）。长时间运行可通过 [C# 工具链](csharp-toolchain.md) 留存日志与进程清单。回放结果的 `provenance` 记录 `specSha256` 与 4 个通过审计的游戏程序集（`name`、`mvid`、`loadedSha256`、`installedSha256`）。

## 命令一览

命令前缀：`dotnet run --project tools/Shapez2NativeSdkReference --`（`--help` 查看帮助）：

| 子命令 | 用途 |
| --- | --- |
| `verify OUT_DIR` | 运行内置离线门禁，生成审计报告、场景回放与 .NET 成本样本 |
| `audit OUT` | 输出版本绑定的程序集、类型及方法证据 |
| `suite CAPTURE OUT_DIR` | 从 `fixtures/native-sdk/native-sdk-path.json` 格式输入生成并验证场景 |
| `replay SPEC OUT` | 回放单个 `suite` 或 `verify` 生成的场景规格 |
| `calibrate OUT` | 采集 .NET 固定操作族计算成本样本 |
| `compare-cost DOTNET MONO MODEL` | 对齐 .NET 与 Mono 样本拟合成本模型并核验留出样本 |
| `predict-cost MODEL FAMILY ITERATIONS` | 查询已校验操作族成本区间 |

退出码：`0` 成功，`1` 失败，`2` 表示 `compare-cost` 已写出模型但至少一个操作族未通过留出检验。

## 共享类库与扩展边界

核心原生模拟图与回放逻辑已收敛至独立 .NET 9 类库 [`src/Shapez2Automation.NativeSdk/Shapez2Automation.NativeSdk.csproj`](../../../src/Shapez2Automation.NativeSdk/Shapez2Automation.NativeSdk.csproj)（命名空间 `Shapez2Automation.NativeSdk`），由 `Shapez2NativeSdkReference` 引用。通用层不持有特定功能 Mod 名称、外部编解码器名称或业务判据，见 [模块职责划分](../../internal/project-split.md)。

## 证据层级与版本规则

- **代码审计**：4 个安装游戏程序集 SHA-256 与加载 MVID 完全匹配；另记 Publicizer、方法 IL 与引用。
- **离线行为**：119/61Hz 下的相位、阻塞、升级、混合形状、非空恢复、饥饿共 12 个基础场景零容差通过。
- **成本样本（v2）**：按原生 `Ticks`、`Steps`、`StepRateRaw=37800`、`9604980000 ticks/s` 与优化构建（.NET 设置 `DOTNET_TieredCompilation=0`）采集；Mono 宿主通过标准 `Runner -SessionProbeProject` 接入。该工具仅在源码仓库使用，不包含在运行时发布 ZIP 内；最新指纹见 [当前状态](../../current.md)。
