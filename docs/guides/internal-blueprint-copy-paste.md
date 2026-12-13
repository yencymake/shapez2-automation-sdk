**English** | [简体中文](../zh-CN/guides/internal-blueprint-copy-paste.md)

# Clipboard-Free Platform Copy/Paste

`copy-selection` and `paste-selection` are the only platform copy/paste commands (`controlPath=game-event`, `stability=experimental`). Both invoke native blueprint events using an in-memory session export buffer without reading or writing the OS clipboard, leaving manual player `Ctrl+C` / `Ctrl+V` shortcuts untouched.

## Usage

```powershell
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- next-step
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- select-islands --island-ids 12,13 --allow-write
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- copy-selection --allow-write
```

Capture `data.blueprintToken` from the response. `copy-selection` starts an active native blueprint preview immediately, so a single placement can proceed directly to experimental `confirm-blueprint-placement-at-coordinate --x X --y Y --z Z --rotation 0 --allow-write`; to cancel and re-paste via token:

```powershell
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- stop-blueprint --allow-write
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- paste-selection --token TOKEN --allow-write
```

- Both commands require the fixed test save, `writeCommandsAllowed=true`, `allowWrite=true`, and no active placer.
- Success indicates only that the native preview started; callers must independently verify placed island IDs, building counts, rotations, and configuration bytes via [Batch Operations](batch-operations.md).

## Lifecycle & Auto-Copy Suppression

- Each bridge instance retains only the latest exported blueprint code and `blueprintToken`. Switching sessions, returning to the main menu, or unloading clears the buffer; nothing is persisted to disk.
- `copy-selection` triggers `StartIslandBlueprintPlacementFromPlayerSelection`, captures the resulting native blueprint, and round-trip validates platform definitions, local transforms, and serialized configuration bytes through the session exporter/importer.
- `NativeBlueprintClipboardScope` temporarily suppresses the audited in-memory `_Value` field for `AutoCopyBpToClipboard` synchronously across the native event invocation and restores it in `finally` (audited `SPZGameAssembly` MVID `e28180c4-b9eb-451f-9843-74884d821060` and `Game.Hud` MVID `c0898f8e-038b-45b2-ac1c-a58f6a3c64a6`) without firing preference notifications or writing settings to disk; mismatched module identities fail closed before dispatching events.
- Native automation copy/paste still consumes selection and appends to in-game blueprint history (capped at 20 entries).

## Verification

Offline `check`/`verify` test token invalidation and in-memory clipboard scope behavior. For a bounded live preview pilot:

```powershell
dotnet run --project .\tools\Shapez2AutomationRunner\Shapez2AutomationRunner.csproj -- session-ready -SessionProbeProject <repo-root>\tools\Shapez2InternalBlueprintProbe\Shapez2InternalBlueprintProbe.csproj -ArtifactsDir <abs-run-dir> -StatusPath <abs-status-path>
```

Coordinate placement compatibility gates are documented in [`native-placement-compatibility.md`](../internal/native-placement-compatibility.md).
