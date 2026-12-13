**English** | [简体中文](../zh-CN/guides/automation-bridge-known-limitations.md)

# Known Limitations

General workflow semantics, strict exit codes, session recovery, and declarative matrices are covered in [Usability Workflows](usability-workflows.md). `blueprint-place` composes the native starter and coordinate placement controller explicitly and remains `experimental`; UI A/B qualification is tracked separately. Multi-building plans execute in a single native action and verify post-conditions, without database-style automatic rollback on partial failures. Endpoint read, geometry, topology, and signal value qualification flags must be interpreted independently without zero-filling unknown data.

- `copy-selection` and `paste-selection` are experimental clipboard-free commands whose synchronous in-memory settings suppression applies only to audited assembly MVIDs. Session tokens are invalidated on session switch, returning to menu, or unload; copying updates the selection, active preview, and up to 20 entries in native blueprint history. See [`internal-blueprint-copy-paste.md`](internal-blueprint-copy-paste.md).
- The file-based transport polls on the bridge dispatch cadence (250 ms default in client helpers) and is designed for deterministic automation rather than high-frequency real-time desktop input.
- The bridge transport uses local disk files only and exposes no network server, authentication, or remote socket access.
- Write commands are restricted exclusively to the fixed test save configured in `test-save.txt`; never run write automation against real player saves.
- `doctor` requires both the game process and bridge loop to be responsive; clients should query `next-step` or `launch-status` first to avoid sending commands to a stopped game.
- `list-islands` returns at most 500 islands per page via `--offset`; use read-only `island-origin-lookup` (up to 8 origins per call, returning full match counts and up to 2 summaries per origin) for exact lookup without assuming a single page covers the entire map.
- `place-fixture-island --dry-run` validates building definitions and parameters offline against metadata, which does not prove long-term runtime stability after placement.
- In-island building configuration and geometry edits (`building-configuration`, `set-building-configuration`, `edit-building`) are experimental. Cumulative generator quotas exist only in isolated `EnableFixtureExtensions=true` test builds and are excluded from production bridge DLLs and release packages. See [`building-editing.md`](building-editing.md) and [`building-acceptance.md`](../internal/building-acceptance.md).
- Coordinate blueprint placement (`confirm-blueprint-placement-at-coordinate` / `blueprint-place` / `PlaceBlueprintAsync`) remains bounded by audited controller version profiles and tested fixture coverage rather than arbitrary layout guarantees.
- `building-runtime-snapshot` provides single-point read-only diagnostics: confirmed connectors require audited native wrapper, unique endpoint/pivot, and building membership validation; unknown types stay unconfirmed. Aggregated conveyor paths expose true boundary ports only, and `traversalIndex` does not represent simulation update order.
- Mode/research field inspection performs bounded object-graph traversal and may omit fields due to depth or entry limits; observed IDs are diagnostic values rather than rule or difficulty authorities.
- `fixture-smoke` is a minimal generic smoke scenario and does not replace full UI, multi-platform placement, or sustained throughput regressions.
- `Shapez2AutomationMcp` is a lightweight stdio MCP wrapper exposing read-only resources and tool dispatch; complex lifecycle regressions should be driven through `Shapez2Automation.Session` or the canonical Runner.
- `NU1900` NuGet vulnerability-feed warnings may appear during offline or restricted builds without affecting build correctness or outputs.
