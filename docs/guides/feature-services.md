**English** | [简体中文](../zh-CN/guides/feature-services.md)

# Feature Mod Service Contracts

The automation bridge handles discovery, write-gate enforcement, request forwarding, and status observation only. Optional feature provider mods own their business actions, native controller invocations, runtime bindings, configuration, and virtual ports. Both in-game UI and automation calls should route into the same mod-owned service rather than assembling feature-specific payloads inside the bridge.

This contract is `experimental`. With no provider installed, `feature-services` returns an empty list while all other bridge capabilities function normally. Specifying a missing or replaced provider instance fails closed without reflecting private mod types or falling back to UI button clicks.

Multiple mods can register distinct service IDs concurrently. Valid descriptors appear under `services`, while malformed descriptors appear under `invalidServices` (`serviceId`, `serviceInstanceId`, `errorCode`, `message`) and reject direct calls with `service/invalid-descriptor`.

## Consumer Entry Points

Use the CLI (or matching MCP `shapez2_automation_feature_*` tools and `Shapez2AutomationSdk.Features`):

```text
CLI feature-services
CLI feature-action --service-id SERVICE --expected-service-instance-id INSTANCE --action ACTION --island-ids IDS --allow-write --confirm-action
CLI feature-operation-status --service-id SERVICE --expected-service-instance-id INSTANCE --operation-id ORIGINAL_OPERATION_ID
CLI feature-io-snapshot --service-id SERVICE --expected-service-instance-id INSTANCE --island-ids IDS
```

Mutating actions require the fixed test save gate, `allowWrite`, explicit `--confirm-action`, and a matching current `serviceInstanceId`. `--dry-run` is supported only when the provider declares `supportsDryRun=true` and implements preflight validation.

The bridge assigns an `operationId` matching its persisted command ID before dispatch. Providers must preserve that ID for idempotent replay or conflict rejection so callers can poll `feature-operation-status` using the original ID after timeouts or `unknown` outcomes (refusing resumption if session or service-instance identity changes).

Virtual ports supply stable logical keys, medium/role descriptors, live physical identities and locations, read statuses, and independent completeness flags; the bridge never fabricates throughput or mixes stale blueprint IDs into live snapshots.

## Provider Registration (Zero External DLL Dependencies)

Providers source-link `Shapez2Automation.Contracts.Sources` (or `src/Shapez2Automation.Contracts/FeatureServiceRegistry.cs` and `FeatureServiceSdk.cs`; packed in `contracts/` inside release ZIPs). The AppDomain registry exchanges only standard BCL types and delegates, eliminating shared contract DLL deployments or `Shapez2AutomationBridge.dll` assembly references.

Recommended strongly typed helper (`FeatureServiceSdk.cs`):

- Build descriptors and route handlers via `FeatureServiceHost.Create(serviceId, maxTrackedOperations)`.
- Parse arguments with `FeatureInvocationRequest.TryGet*` and maintain bounded idempotency ledgers via `UseBuiltInOperationStatus()`, `MarkOperationSucceeded()`, and `MarkOperationFailed()` (binding `savegameInternalUuid`).
- Emit compliant virtual-port snapshots using `FeatureJsonObject`, `FeatureIoEndpoint`, and `FeatureIoSnapshotBuilder`.
- Register during mod initialization with `FeatureServiceRegistry.Register(id, descriptorJson, callback)` and retain the returned `IDisposable` lease to unregister cleanly on mod disposal.

Callbacks execute on the bridge's main-thread command pump; enqueue actions onto your mod's normal simulation/action pipeline and honor fixed-save and `allowWrite` checks. Return stable `errorCode`, `message`, and `data.nextAction` values on rejection (schema: `schemas/shapez2-automation/feature-service.schema.json`).
