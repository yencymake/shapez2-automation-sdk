**English** | [简体中文](../zh-CN/guides/session-probe-runner.md)

# Session Probes & Runner Diagnostics

## External Probes via Canonical Runner (`-SessionProbeProject`)

`session-ready -SessionProbeProject <absolute .csproj> -ArtifactsDir <absolute directory>` launches Shapez 2, loads the fixed test save, runs your prebuilt `.NET` probe, and closes the tracked game owner afterward whether the probe passes or fails (incompatible with `-KeepGameOpen`).

- Pass `-HandoffOnFailure` when a failed probe should restore temporary graphics settings, keep the exact game owner alive, and emit `handoff.json` for interactive inspection.
- Windows defaults to `Background` launch mode; pass `-LaunchMode Foreground` (compatibility alias `Steam`) when foreground UI is required, and check `window.foreground` via `runtime-conditions-snapshot`.
- Pass `-RequireTargetPrepareCompletion` to require matching `Core:: Stage 4 - Init existing savegame` and `<Prepare>d__132:MoveNext took` completion lines in `Player.log` for the active `test-save.txt` target save before declaring readiness (within the standard 300 s load deadline).
- Runner invokes: `dotnet run --no-build --project <project> -- --game-pid <owner> --bridge-root <transport> --artifacts-dir <dir>` with child budget `min(120s, remaining global deadline)` (configurable via `-SessionProbeTimeoutSeconds 1..600` and `-TimeoutScale`), saving outputs and PID manifests to `session-probe.*`.

## Prebuilt Probes via CLI (`session-run --probe`) & `Shapez2Automation.Session`

This workflow requires a full source checkout with prebuilt CLI and canonical Tooling/Runner (standalone release ZIPs omit the external probe collector and Runner).

- The probe manifest exposes `probeObservationDeadlineUtc` so children operate inside the shared remaining action budget rather than resetting deadlines per poll.
- `dotnet run --project src/Shapez2Automation.Cli -- session-run --run-dir ABS --probe ABS_PREBUILT_DLL [--allow-write]` runs one prebuilt `.NET` probe through Tooling's output collector (`--file` and `--probe` are mutually exclusive), supplying `--game-pid`, `--bridge-root`, `--artifacts-dir`, `--session-run-dir`, and optional `--allow-write`.
- External `.NET` probes reference [`Shapez2Automation.Session`](../../src/Shapez2Automation.Session/Shapez2Automation.Session.csproj) (transitively bringing in `Shapez2Automation.Sdk`) and call `AutomationSessionClient.Open(runDirectory, bridgeRoot, remainingTotalBudget, allowWrite)` + `.AsSdk()` for typed domains and journaled resource tracking:
  - Writes require both `Open(..., allowWrite: true)` and parent `session-run --allow-write`; the client binds `expectedBridgeInstanceId` and `expectedSavegameUuid` automatically.
  - `ObserveOperationAsync(originalCommandId, budget)` tracks existing async producers without ever re-sending writes.
  - `PlaceBlueprintAsync` reuses the native placement chain, records verified new island IDs, and stops its started preview; session-owned `port_flow_observation` releases recovery entries only after matching token confirmation and zero remaining hooks.
- Use `--strict-exit-code` to distinguish rejected (`3`), pending (`4`), and unknown (`5`) envelopes, and inspect `session.json` + `session-probe.stdout.log.process.json` before recovering after a controller crash.
