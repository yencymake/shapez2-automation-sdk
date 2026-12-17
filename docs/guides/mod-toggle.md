**English** | [简体中文](../zh-CN/guides/mod-toggle.md)

# Mod Toggling, Snapshots, Launch Args & Pre-Load Mod Gate

This guide covers all mod-management workflows: offline mod discovery, local folder toggling, atomic snapshots & restoration, Workshop state location diagnostics, verbatim launch argument pass-through, and the optional pre-load mod gate (`Shapez2AutomationModGate`).

## Capability Matrix

| CLI | SDK (`Shapez2Automation`) | Writes | Notes |
| --- | --- | --- | --- |
| `mods-list` | `GameModCatalog.List()` | None | Lists local & Workshop mods: IDs, manifest fields, dependencies, state |
| `mods-snapshot --file ABS` | `CreateSnapshot(path)` | New snapshot file only | Captures exact local mod identities & manifest hashes |
| `mods-restore --file ABS --allow-write` | `Restore(path, allowWrite)` | Moves local mod folders | Preflights conflicts and restores idempotently (ignores unknown items) |
| `mods-enable` / `mods-disable --mod ID --allow-write` | `Enable` / `Disable` / `SetEnabled` | Moves local mod folders | Local mods only |
| `mods-locate-state --action capture\|compare --file ABS` | `ModStateProbe` | New capture file only | Read-only diffing to locate Workshop enable-state storage |
| `session-prepare --launch --game-arg VALUE` | `SessionPrepareOptions.GameArgs` | Launches game | Forwards launch args verbatim & logs to `session.json` |

Common path flags: `--data-dir PATH` (defaults to `SPZ2_PERSISTENT` / `%USERPROFILE%\AppData\LocalLow\tobspr Games\shapez 2`) and repeatable `--workshop-dir PATH` (defaults to `SPZ2_WORKSHOP_CONTENT` and Steam `libraryfolders.vdf` discovery).

## Local vs. Steam Workshop Rules

- **Local mods** (`local:<folder>`): Active mods live in `mods\`; disabled mods live in `disabled-mods\`. `--mod` accepts `id`, folder name, manifest `Name`, or `Title` (ambiguous matches fail). Writes require `--allow-write`, no running `shapez 2` process, unoccupied target path, and `.shapez2-automation-mods.lock`.
- **Steam Workshop mods** (`steam:<id>`): Because the game's per-mod Workshop enable-state storage is unverified, offline `mods-list` reports `state=unknown` (`workshop-enable-state-location-unverified`), and offline toggle/restore commands never mutate Workshop folders or subscriptions.

## Verbatim Launch Argument Pass-Through

`session-prepare --launch --game-arg VALUE` and Runner `-GameArg VALUE` support `Background` launch mode only (up to 32 arguments, max 1024 chars each, non-empty, no control characters), forwarding exact values in order and recording them in `session.json` (`SessionSnapshot.GameArgs`) and `runner-status.json`.

## Pre-Load Mod Gate (`Shapez2AutomationModGate`)

When you need to selectively disable Steam Workshop mods—or skip local mods without moving directories—install `src/Shapez2AutomationModGate` (shipped in `mod-gate/` in release ZIPs):

- **How it works**: Depends solely on `steam:3542712030` (`MonoMod.RuntimeDetour`), initializing ahead of HarmonyX / ShapezShifter and downstream mods. It hooks `Game.Core.Modding.Loading.ModAssemblyLoader.TryLoadingModAssemblies` and skips `Assembly.LoadFrom` + `IMod` instantiation for matched mods while returning `true`, leaving `_NotLoadedMods` clean so **no missing-mod popup appears and no folders or subscriptions change**.
- **Native Multi-Language UI Toggle**: Clones Shapez 2's native `HUDToggleControl` directly onto each `HUDModMenuEntry` row in the main-menu Mods screen (falling back cleanly to a minimal sliced button only if no native template exists) and reads `Core.Localization` to display English (default), Simplified Chinese, or Traditional Chinese restart suffixes:
  - Protected core modules (`local:Shapez2AutomationModGate` and `steam:3542712030`) lock non-interactable.
  - Toggling any other mod atomically updates `disabled-mods.txt` and displays `[Disable on restart]`, `[Disabled]`, or `[Enable on restart]` (localized when running in Chinese).
- **Config File & Single-Run Overrides**:
  - Persistent list: `<SPZ2_PERSISTENT>/Shapez2AutomationModGate/disabled-mods.txt` (newline/comma/semicolon-separated `steam:<id>`, `local:<folder>`, bare ID, or `ModTitle`; `#` comments).
  - Launch overrides via `--game-arg`: `--spz2-disable-mod=<id>` and `--spz2-enable-mod=<id>`.

## Verification

Offline `ModToggleAndBootPolicyTests` ([`ModToggleFixtures.cs`](../../tests/Shapez2Automation.Sdk.Tests/Fixtures/ModToggleFixtures.cs)) verifies catalog discovery, write gates, file locks, idempotent restore, `ModGatePolicy` rules, and `ModGateLocalization` formatting; live runs are documented in [`current.md`](../current.md).
