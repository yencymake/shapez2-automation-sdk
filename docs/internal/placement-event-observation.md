# Native placement event observation

`placement-observation-start`, `placement-observation-read`, and
`placement-observation-stop` provide a bounded, pass-through observer for the
current fixed test save. Start and stop require the normal `allowWrite=true`
gate because they attach or detach runtime callbacks. Read is read-only.
The observer never changes input, placement data, map state, costs, or player
actions, and it does not save.

```powershell
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- placement-observation-start --allow-write
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- placement-observation-read
dotnet run --project .\src\Shapez2Automation.Cli\Shapez2Automation.Cli.csproj -- placement-observation-stop --allow-write
```

The observer must start before the native placer. The game raises its first
placement-data change before `OnStartPlacement`; the observer binds that data
to the current placer synchronously. When a placer stops, the runner clears
its pooled data and emits one final change after clearing `CurrentPlacer`; the
observer keeps its preceding deep snapshot and records the subsequent end
event.

Each data snapshot records global input coordinates and rotation, confirmation
and cancellation flags, island/building counts and maximum indices, cost and
affordability fields, extra-removal counts, public cost/additional-data values,
and island/building allowability histograms. `blueprintCostComplete`,
`chunkCostComplete`, `additionalDataComplete`, and the allowability completeness
fields must all be true before callers compare those values. A separate
`copy-selection` `blueprintCodeSha256` digest is the authority for exact native
serialized blueprint content; reflection snapshots are diagnostic evidence.

Valid, invalid, and unexpected-error callbacks capture map and undo/redo counts
at the event time. A valid callback proves that the native runner scheduled a
normal player action, not that the map update has finished. Callers must wait
for and independently verify the resulting map, then verify undo through the
normal player history.

The observer accepts at most 16 execution events, 64 placement-data changes,
10,000 items per public collection, and six nested public-member levels. Any
callback, completeness, identity, or bound failure remains visible in
`observerError` or `eventLimitExceeded`; observer callbacks catch their own
exceptions so a diagnostic failure does not escape into the native event.
Callbacks are checked and detached on stop, session change, main-menu entry,
and bridge disposal. Cleanup failures remain in the response and are retried
once during bridge disposal.

This command is intended for focused fixed-save compatibility probes such as
the UI/controller placement comparison. It is not a production gameplay hook
and does not turn an event snapshot into placement acceptance.
