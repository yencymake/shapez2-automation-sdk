**English** | [简体中文](zh-CN/README.md)

# Documentation Index

This page defines document responsibilities and the order of authority across `shapez2-automation-sdk` so the public README, protocol specification, release documentation, and roadmap never contradict one another. External developer and workflow guides live in [`guides/`](guides/automation-bridge.md) (with a Simplified Chinese mirror under [`zh-CN/`](zh-CN/README.md)), while maintainer boundaries, acceptance notes, and deep diagnostics live in [`internal/`](internal/project-split.md).

## Reading Order

1. [`../README.md`](../README.md): Public entry point, quick start, and safety model.
2. [`current.md`](current.md): Active working tree baseline, live verification status, and next steps.
3. [`guides/automation-bridge.md`](guides/automation-bridge.md): Complete bridge overview, transport directory, and core workflows.
4. [`guides/automation-bridge-protocol.md`](guides/automation-bridge-protocol.md): Protocol v1 wire envelope, capability contracts, and compatibility rules.
5. [`internal/automation-control-authority.md`](internal/automation-control-authority.md): Authoritative write paths and fixture boundaries.
6. [`internal/project-split.md`](internal/project-split.md): Module ownership and repository boundaries.
7. [`guides/automation-bridge-roadmap.md`](guides/automation-bridge-roadmap.md): Planned follow-up items (never overrides confirmed protocol or safety constraints).

## External Developer & Workflow Guides (`docs/guides/`)

- [`guides/usability-workflows.md`](guides/usability-workflows.md): Local help, strict exit codes, candidate builds, session lifecycle & `AutomationSessionClient`, declarative matrices, multi-building layouts, blueprints, and I/O observation.
- [`guides/feature-services.md`](guides/feature-services.md): Optional provider mod registration, action forwarding, bounded operation status queries, and virtual ports.
- [`guides/batch-operations.md`](guides/batch-operations.md): Checked native mass deletion, fixture batch creation with completion observation, batch snapshots, UI button paths, and `AutomationBridgeClient`.
- [`guides/building-editing.md`](guides/building-editing.md): Native in-island building configuration adapters, geometry edits (add/move/rotate/replace/delete), and isolated fixture-extension quotas.
- [`guides/session-probe-runner.md`](guides/session-probe-runner.md): External `.NET` session probes, Runner diagnostics after target test save readiness, and failure handoff.
- [`guides/native-sdk-reference.md`](guides/native-sdk-reference.md): Offline quick start, assembly audit, deterministic simulation replay, and cost sampling via `Shapez2NativeSdkReference`.
- [`guides/mod-toggle.md`](guides/mod-toggle.md): Local mod listing/toggling, snapshot restore, Workshop state diagnostics, verbatim launch argument pass-through, and the `Shapez2AutomationModGate` pre-load gate & UI toggle.
- [`guides/graphics-settings.md`](guides/graphics-settings.md): Native graphics snapshot, minimal preset, whitelisted edits, and Runner restoration.
- [`guides/internal-blueprint-copy-paste.md`](guides/internal-blueprint-copy-paste.md): Clipboard-free platform copy/paste via native blueprint events and session tokens.
- [`guides/test-save-profile.md`](guides/test-save-profile.md): Isolated `test-save.txt` configuration, read-only default behavior, and reversible installation/restore.
- [`guides/automation-bridge-install.md`](guides/automation-bridge-install.md): Installation, environment variables, and local configuration.
- [`guides/automation-bridge-compatibility.md`](guides/automation-bridge-compatibility.md): Compatibility matrix, protocol versioning, and migration guide.
- [`guides/automation-ai-skill.md`](guides/automation-ai-skill.md): Low-token AI/MCP agent workflow conventions and wrapper reference.
- [`guides/csharp-toolchain.md`](guides/csharp-toolchain.md): Pure C#/.NET toolchain, logged subprocess host, and zero-Python policy gate.
- [`guides/automation-bridge-release.md`](guides/automation-bridge-release.md) and [`guides/automation-bridge-release-zip.md`](guides/automation-bridge-release-zip.md): Release gates, NuGet packaging, and standalone ZIP layout.
- [`guides/automation-bridge-known-limitations.md`](guides/automation-bridge-known-limitations.md), [`guides/automation-bridge-contributing.md`](guides/automation-bridge-contributing.md), and [`guides/automation-bridge-changelog.md`](guides/automation-bridge-changelog.md): Limitations, contribution rules, and changelog.

## Internal Architecture, Acceptance & Diagnostics (`docs/internal/`)

- [`internal/project-split.md`](internal/project-split.md): Module responsibilities and repository boundaries.
- [`internal/automation-control-authority.md`](internal/automation-control-authority.md): Authoritative game/provider write paths and fixture boundaries.
- [`internal/bridge-compatibility-boundary.md`](internal/bridge-compatibility-boundary.md): Ownership boundaries, profile-only updates, and API migration rules.
- [`internal/native-placement-compatibility.md`](internal/native-placement-compatibility.md): Version profiles, structural gates, and upgrade flow for native blueprint placement controllers.
- [`internal/building-acceptance.md`](internal/building-acceptance.md): Real bridge/map/WIP/undo acceptance and isolated fixture-extension quota regressions.
- [`internal/placement-event-observation.md`](internal/placement-event-observation.md): Bounded side-channel placement event observer for fixed-save A/B probes.
- [`internal/coordinate-blueprint-placement-plan.md`](internal/coordinate-blueprint-placement-plan.md): Fixed-save A/B gates and stress-test prerequisites for coordinate placement.
- [`internal/maintenance-backlog.md`](internal/maintenance-backlog.md): Identified structural maintenance and split triggers.

## Single-Source Rules

- `README.md` is the single public source for the release package README; `build-release` automatically copies it to `docs/automation-bridge-readme.md` inside the release ZIP.
- Current status lives in [`current.md`](current.md); historical progress belongs in [`guides/automation-bridge-changelog.md`](guides/automation-bridge-changelog.md), the roadmap, or Git history.
- Every implementation and verification claim must specify its verification tier: offline build, schema check, scenario dry-run, or live in-game smoke test.
