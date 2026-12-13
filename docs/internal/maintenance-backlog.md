# Maintenance Backlog

This backlog tracks structural cleanup items intended to reduce code-review and AI-context overhead without authorizing unrelated large-scale rewrites.

## `AutomationBridge.cs` (Completed 2026-12-08 / 2026-12-09: Microkernel, Directory Layering & Legacy Cleanup)

- Split the former 5,654-line monolith into a 318-line microkernel host (`AutomationBridge.cs`), `Core/` (declarative O(1) command router and write gates, JSON/IO, response builders), `Modules/` (general domain modules), and `Diagnostics/` (experimental diagnostic and observation probes).
- Removed retired OS-input placeholder commands (`press_shortcut`, `press_key`, `type_text`, `click_screen`, `confirm_blueprint_placement`) and the duplicate `delete_island_action` alias, enforced regression guards in validation, and extracted session lifecycle orchestration and `AutomationSessionClient` into `Shapez2Automation.Sdk` / `Shapez2Automation.Session`.

## Runner `Program.cs`

Extract incrementally by single responsibility when touched:

1. CLI option parsing and scenario selection.
2. Game launch/shutdown and graphics backend verification.
3. Scenario/fixture loading and schema models.
4. Step executor, assertions, and artifact/failure bundle generation.

Migrate one boundary at a time; preserve scenario JSON compatibility, run `dry-run` checks first, and verify lifecycle changes against the fixed test save when launch/shutdown semantics are touched.

## Release README Deduplication (Completed 2026-12-08)

`build-release` now generates `docs/automation-bridge-readme.md` inside release ZIPs directly from the root `README.md`, eliminating duplicate copies and stale sync checks.

## Split Triggers

Refactor a large file only when one of the following triggers applies:

- Adding an independent command family or changing behavior that spans multiple distant code sections.
- Targeted symbol reads are no longer sufficient for localized code review.
- Multiple tasks repeatedly conflict in the same large file.

Until a trigger is hit, keep items in this backlog rather than performing line-count-only reorganization.

Ownership cleanup keeps feature-specific lifecycle, candidate, and cache acceptance in downstream consumer repositories. The shared Runner's session, transport, fixture, and scenario helpers live in `Runner.Session.cs`, `Runner.Transport.cs`, `Runner.Fixtures.cs`, and `Runner.Scenarios.cs`; downstream callers share these single sources with no conditional feature-specific code retained in the bridge.
