[English](../../guides/session-probe-runner.md) | **简体中文**

# 会话探针与 Runner 诊断入口

## 经由 Runner 运行外部诊断（`-SessionProbeProject`）

`session-ready -SessionProbeProject <absolute .csproj> -ArtifactsDir <absolute directory>` 会在固定测试存档加载就绪后，执行调用方已构建的外部 .NET 探针，并在完成后按规则安全关闭实际跟踪的游戏进程（无论探针成功或失败均回收游戏，此模式禁止 `-KeepGameOpen`）。

- 可显式附加 `-HandoffOnFailure`：probe 失败后先恢复临时画质并保留准确游戏 owner，随后在 artifacts 写入 `handoff.json` 交由人工或上层工具接管。
- Windows 下默认采用 `Background` 后台启动，若需要前台窗口可传 `-LaunchMode Foreground`（兼容别名 `Steam`），并通过 `runtime-conditions-snapshot` 的 `window.foreground` 核对窗口焦点。
- 附加 `-RequireTargetPrepareCompletion` 可要求 Runner 严格观测到 `Player.log` 中同一目标存档的 `Core:: Stage 4 - Init existing savegame` 与 `<Prepare>d__132:MoveNext took` 后再判定就绪（不改变 300 秒加载上限）。
- Runner 启动探针命令为 `dotnet run --no-build --project <project> -- --game-pid <owner> --bridge-root <transport> --artifacts-dir <dir>`，默认子进程预算为 `min(120s, 剩余全局期限)`（支持 `-SessionProbeTimeoutSeconds 1..600` 与 `-TimeoutScale`），所有输出与 PID 清单均记录在 `session-probe.*`。

## 经由 CLI 编排预构建探针（`session-run --probe`）与 `Shapez2Automation.Session`

此开发工作流需要完整源码仓库（独立发布 ZIP 不包含外部探针收集器或 Runner）。

- 探针清单暴露 `probeObservationDeadlineUtc`，子进程据此在单一共享剩余总预算内工作，不因单个轮询重置截止。
- 执行 `dotnet run --project src/Shapez2Automation.Cli -- session-run --run-dir ABS --probe ABS_PREBUILT_DLL [--allow-write]` 会通过 Tooling collector 托管启动探针（`--file` 与 `--probe` 互斥），传入 `--game-pid`、`--bridge-root`、`--artifacts-dir`、`--session-run-dir`（及显式传递 `--allow-write`）。
- 外部 .NET 探针可直接引用 [`Shapez2Automation.Session`](../../../src/Shapez2Automation.Session/Shapez2Automation.Session.csproj)（传递依赖 `Shapez2Automation.Sdk`），通过 `AutomationSessionClient.Open(runDirectory, bridgeRoot, remainingBudget, allowWrite)` 与 `.AsSdk()` 访问强类型领域接口及持久化 `session.json` 台账：
  - 写入命令仍需同时满足 `Open(..., allowWrite: true)` 与父进程 `--allow-write`；客户端自动绑定并校验 `expectedBridgeInstanceId` 与 `expectedSavegameUuid`。
  - `ObserveOperationAsync(originalCommandId, budget)` 按原命令 ID 观察异步终态，绝不重发可能造成重复副作用的写命令。
  - `PlaceBlueprintAsync` 复用原生放置工作流、核验新建岛清单并在成功或失败后自动取消自身预览；会话级 `port_flow_observation` 仅在确认匹配 token 与零剩余 hook 后释放恢复项。
- 建议使用 `--strict-exit-code` 区分拒绝（`3`）、`pending`（`4`）与 `unknown`（`5`），并在崩溃恢复前优先审计 `session.json`、`session-probe.stdout.log.process.json` 与进程身份。
