**English** | [简体中文](../zh-CN/guides/automation-bridge-roadmap.md)

# Automation Bridge Roadmap

This project is responsible for generic invocation, observation, verification, and resource lifecycle management. Protocol and authority semantics are governed by the [Protocol Specification](automation-bridge-protocol.md) and [Control Authority](../internal/automation-control-authority.md); verified runtime status lives in [`current.md`](../current.md).

## Completed (`0.1.0` Scope)

- File-based command/response transport, `capabilities` discovery, session/profile binding, fixed-test-save write gates, and explicit destructive confirmations.
- Standalone cross-platform .NET packages (`Shapez2Automation.Sdk`, `Shapez2Automation.Session`, and zero-dependency `Shapez2Automation.Contracts.Sources`).
- C# CLI, stdio MCP wrapper, strict exit codes, structured `failure` diagnostics, and one-command `failure-bundle` collection.
- Bounded session lifecycle engine, `AutomationSessionClient`, external `.NET` probe composition, original operation ID observation, resource journaling, and `session-close` / `session-audit`.
- Native blueprint export/inspect/coordinate placement, clipboard-free platform copy/paste, in-island building configuration and geometry edits, and native completion/undo verification.
- Bounded port-flow observers and item/fluid/signal endpoint snapshots reporting read, geometry, topology, and value qualification separately.
- Optional feature provider mod service discovery, action forwarding, bounded idempotent status queries, and virtual port contracts.
- Optional pre-load mod gate (`Shapez2AutomationModGate`) with native `HUDToggleControl` multi-language UI and config/launch-arg filtering.
- Isolated build candidates, reversible install/restore, standalone release ZIP and NuGet packaging, out-of-repo package verification, and standard xUnit tests.

All completed capabilities preserve their explicit `experimental` designations and tested fixture bounds rather than claiming arbitrary layout coverage. Production builds and release ZIPs exclude generator quota hooks (isolated to `EnableFixtureExtensions=true`).

## Planned Follow-Up Work

- [ ] Push to `origin`, verify dual-platform GitHub Actions CI (`windows-ci` + `linux-build`), and tag `v0.1.0` with automated release packaging.
- [ ] Decouple `Shapez2Automation.Sdk.Tests` from direct project reference on `Shapez2AutomationTooling`, and split large files along natural domain boundaries when needed (see [`maintenance-backlog.md`](../internal/maintenance-backlog.md)).
- [ ] Expand connector, topology, and runtime value qualification for additional device types and layouts while keeping unknown types explicitly unconfirmed.
- [ ] Expand arbitrary configuration decoding and exact entity/transform coverage for non-platform blueprints.
- [ ] Add dedicated geometry/functional comparators for Runner scenarios.
- [ ] Add explicit offline savegame copy structural editing (reusing official serialization and reload verification) and version/clock/manifest-bound capture/replay bundles when explicitly required.

We do not re-implement game-native simulation behavior or expand deployment gates ahead of concrete requirements.
