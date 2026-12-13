# Compatibility boundary

The bridge owns transport, permission checks, session coordination, native game calls and generic diagnostics. Its source references remain within this checkout. External runtime assemblies must be declared by the bridge project; optional providers use the public registration contract.

## Using the bridge alongside other Mods

The bridge declares Shapez Shifter as its required Mod dependency. Compatibility evidence applies to the game build, installed Mod versions, and commands exercised. Other Mods may change the native controller, object types, or hook chain used by a command. Report the game build, enabled Mod IDs and versions, affected command, and its error code when reproducing a conflict.

| Area | Coexistence contract |
| --- | --- |
| CLI, MCP, and Runner | Use the same bridge protocol and fixed-save permissions in a modded session. Local schema, dry-run, and package checks cover the tools independently. |
| Native reads, actions, and cleanup | Use native game objects and the active session's controllers. Qualify changes to the affected native path with the exact Mod combination enabled. |
| Optional Mod services | Services register independent IDs and instance identities. Discovery reports invalid descriptors per service so healthy providers remain discoverable. See [the provider contract](../guides/feature-services.md). |
| Coordinate placement and temporary diagnostics | Require the audited native structure and supported target types. A Mod that changes those assumptions requires separate verification of the affected command and hook cleanup. |
| Offline Native Simulation Reference | Runs audited assemblies in a standalone .NET process. Its reports cover the selected game DLLs and replay inputs. |

To reproduce the generic live check, enable the Mod versions you want to test, [configure a disposable fixed test save](../guides/test-save-profile.md), and close the game. Run the source `verify` gate described in the [C# toolchain guide](../guides/csharp-toolchain.md) to build and verify the production candidate. Then run these commands from the checkout root with a fresh output directory.

```powershell
$modCheckRun = Join-Path (Get-Location).Path 'artifacts/mod-coexistence-live'
$bridgeCandidate = Join-Path (Get-Location).Path 'artifacts/build-candidate/Shapez2AutomationBridge/Shapez2AutomationBridge.dll'
dotnet run --no-build --project tools/Shapez2BuildingAcceptance -- followups-preflight $modCheckRun $bridgeCandidate
dotnet run --no-build --project tools/Shapez2BuildingAcceptance -- followups-live $modCheckRun $bridgeCandidate
```

Run the live command after preflight succeeds. The acceptance scope temporarily installs the Bridge candidate, launches through the public session entry point, restores the original Bridge DLL, and checks save-file hashes. Keep the run manifest and loader evidence with the result to identify the Mod versions that actually loaded.

## Profile-only game updates

A game update may change only the compatibility profile when all of these hold:

1. Referenced public API symbols still compile with the same contracts.
2. Blueprint import/export and native events retain their behavior.
3. The concrete coordinate placer, tracker/processor order and insertion point remain valid.
4. The new executable and assemblies have been freshly audited and recorded in `CoordinateBlueprintPlacementCompatibility.cs`.

A profile update cannot change payload ownership, action semantics, map mutation rules or ordinary UI/event paths.

## API migrations

A changed type, method, field, event or private data contract requires a source adapter change and targeted verification. Updating only a version or hash is insufficient. Unknown layouts and contracts fail explicitly; there is no guessed compatibility path.

## Regression gates

Source checks reject project/import/source paths escaping the checkout. Binary checks compare runtime references with the bridge project's declarations and reject test-extension builds. The configured target-save profile must match exactly, and all runtime states expose the required profile identity.

Offline checks prove source and ABI contracts. Necessary fixed-save live checks separately prove native behavior and cleanup. Exact versions and current acceptance are recorded in [current status](../current.md).
