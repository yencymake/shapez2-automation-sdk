**English** | [简体中文](../zh-CN/guides/graphics-settings.md)

# Native Graphics Settings & Performance Baseline

`graphics-settings-snapshot` reads the 12 native graphics options from the active session container, returning stable `id`, `currentValue`, `allowedValues`, `actualValue`, `appliedMatchesRequested` (legacy alias `effective`), `requiresRestart`, and live renderer `evidence` (schema: `schemas/shapez2-automation/graphics-settings-snapshot.schema.json`). Unless `--observe-only` is supplied, the response also issues a session-bound `snapshotToken`.

## Native Control Authority & Whitelist

Settings mutate exclusively through `GraphicSettings` inside the active session container (`GameSetting.TrySetFromString` for single options and `GraphicSettings.ApplyGraphicPreset` for the built-in `minimal` preset), triggering `GameSessionOrchestrator.OnGraphicSettingsChanged`, `DrawManager`, and `MapCuller` natively without writing directly to Unity `QualitySettings`.

The minimal preset modifies 10 settings (`chromatic-aberration` and `vignette` are not part of the preset and keep their values) while **never modifying resolution, window mode, monitor selection, VSync, frame rate limits, or simulation speed**. External tampering with those preserved settings fails verification on restore.

| Whitelisted `id` | Allowed Values | Observed Consumer Evidence |
| --- | --- | --- |
| `antialiasing` | `Off, Smaa, MSAA2, MSAA4` | Camera AA mode/quality, `allowMSAA`, URP MSAA |
| `shader-quality` | `Minimum, Low, Medium, High, Extreme` | Applied LOD shader quality & min material LOD |
| `ambient-occlusion` | `Off, Low, Medium, High, Extreme` | HBAO active state, quality, intensity, radius & renderer feature |
| `shadow-quality` | `Off, Low, Medium, High, Extreme` | Shadow LOD, URP enablement, resolution, soft shadows, distance & cascade |
| `background-details` | `Minimum, Low, Medium, High` | Live settings instance read by `SpaceTheme` |
| `island-details` | `Minimum, Low, Medium, High` | Applied island minimum LOD |
| `building-details` | `Minimum, Low, Medium, High` | Applied building LOD offset/minimum |
| `chromatic-aberration`, `vignette` | `false, true` | Actual strength on UI post-processing materials |
| `anisotropic-filtering` | `false, true` | Active Unity texture filtering state (read-only) |
| `post-processing` | `false, true` | Volume component active flags & outline overrides |
| `interface-effects` | `false, true` | Shader keyword state across UI materials |

Support is locked to audited settings/URP/HBAO MVIDs; any option reporting `RequiresRestart=true` or unreadable consumers fails explicitly.

## CLI, MCP & SDK Scope

```powershell
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- graphics-settings-snapshot
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- graphics-settings-minimal --token TOKEN --allow-write
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- graphics-settings-set --token TOKEN --option shadow-quality --value Off --allow-write
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- graphics-settings-restore --token TOKEN --allow-write
```

- Writes require the configured `test-save.txt` save, write gates, and an active session `TOKEN` (up to 32 open tokens per process; consumed on successful restore).
- MCP exposes `shapez2_automation_graphics_settings` (`action: snapshot|minimal|set|restore`).
- In .NET code, prefer `await using var gfx = await writeSdk.Graphics.EnterMinimalScopeAsync();` for guaranteed automatic restoration on scope exit.

## Runner Integration

Passing `-GraphicsPreset minimal --allow-write -ArtifactsDir <abs-dir>` to `Shapez2AutomationRunner` snapshots settings once the fixed test save is ready, applies `minimal`, and restores + verifies exact original settings and unchanged save hashes inside `finally` (incompatible with `-KeepGameOpen`).
