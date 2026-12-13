using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Shapez2Automation;

/// <summary>
/// High-level, domain-grouped .NET SDK over any <see cref="IBridgeCommandSender"/>
/// (either a direct <see cref="AutomationBridgeClient"/> or a journaled session client).
/// </summary>
public sealed class Shapez2AutomationSdk
{
    private static readonly TimeSpan AsyncOperationPollCadence = TimeSpan.FromMilliseconds(80);

    private readonly IBridgeCommandSender sender;
    private readonly TimeSpan defaultTimeout;
    private readonly BridgeSessionBinding? sessionBinding;
    private readonly bool allowWrite;
    private readonly bool injectAllowWriteParameter;
    private readonly Action<BridgeCommandTelemetry>? onCommandCompleted;

    /// <summary>Initialize a typed SDK facade targeting the given <paramref name="bridgeRoot"/> directory.</summary>
    public Shapez2AutomationSdk(
        string bridgeRoot,
        TimeSpan? defaultTimeout = null,
        BridgeSessionBinding? sessionBinding = null,
        bool allowWrite = false,
        Action<BridgeCommandTelemetry>? onCommandCompleted = null)
        : this(new AutomationBridgeClient(bridgeRoot), defaultTimeout, sessionBinding, allowWrite, injectAllowWriteParameter: true, onCommandCompleted)
    {
    }

    /// <summary>Initialize a typed SDK facade over an existing <see cref="IBridgeCommandSender"/>.</summary>
    public Shapez2AutomationSdk(
        IBridgeCommandSender sender,
        TimeSpan? defaultTimeout = null,
        BridgeSessionBinding? sessionBinding = null,
        bool allowWrite = false,
        bool injectAllowWriteParameter = true,
        Action<BridgeCommandTelemetry>? onCommandCompleted = null)
    {
        this.sender = sender ?? throw new ArgumentNullException(nameof(sender));
        this.defaultTimeout = defaultTimeout ?? TimeSpan.FromSeconds(10);
        this.sessionBinding = sessionBinding;
        this.allowWrite = allowWrite;
        this.injectAllowWriteParameter = injectAllowWriteParameter;
        this.onCommandCompleted = onCommandCompleted;

        Meta = new MetaSdk(this);
        Islands = new IslandsSdk(this);
        Buildings = new BuildingsSdk(this);
        Blueprints = new BlueprintsSdk(this);
        Viewport = new ViewportSdk(this);
        Graphics = new GraphicsSdk(this);
        Features = new FeatureServicesSdk(this);
        Diagnostics = new DiagnosticsSdk(this);
        Ui = new UiSdk(this);
    }

    /// <summary>Bridge metadata, lifecycle status, doctor diagnostics, and session-level save/undo operations.</summary>
    public MetaSdk Meta { get; }
    /// <summary>Island listing, origin lookup, selection, batch snapshots, deletion, and fixture placement operations.</summary>
    public IslandsSdk Islands { get; }
    /// <summary>Building definitions, configuration editing, layout plans, and runtime/I/O inspection operations.</summary>
    public BuildingsSdk Buildings { get; }
    /// <summary>Blueprint inspection, export, preview, coordinate placement, and session copy/paste operations.</summary>
    public BlueprintsSdk Blueprints { get; }
    /// <summary>Camera viewport inspection, island/chunk focusing, coordinate overlay, and screenshot operations.</summary>
    public ViewportSdk Viewport { get; }
    /// <summary>Graphics quality snapshot, preset application, whitelisted editing, and restoration operations.</summary>
    public GraphicsSdk Graphics { get; }
    /// <summary>Discovery, action invocation, status polling, and virtual I/O inspection for optional Mod feature services.</summary>
    public FeatureServicesSdk Features { get; }
    /// <summary>Experimental port-flow, placement, fault-watch, and lane-trace diagnostics.</summary>
    public DiagnosticsSdk Diagnostics { get; }
    /// <summary>Unity UI tree inspection, button invocation, and screen hit-probe operations.</summary>
    public UiSdk Ui { get; }

    /// <summary>Connect to the resolved default (or explicit) bridge root.</summary>
    public static Shapez2AutomationSdk ConnectDefault(
        string? bridgeRoot = null,
        TimeSpan? defaultTimeout = null,
        BridgeSessionBinding? sessionBinding = null,
        bool allowWrite = false,
        Action<BridgeCommandTelemetry>? onCommandCompleted = null)
        => new(Shapez2AutomationPaths.ResolveDefaultBridgeRoot(bridgeRoot), defaultTimeout, sessionBinding, allowWrite, onCommandCompleted);

    /// <summary>Create a derived SDK instance pinned to a specific session identity.</summary>
    public Shapez2AutomationSdk WithSessionBinding(BridgeSessionBinding binding) =>
        new(sender, defaultTimeout, binding ?? throw new ArgumentNullException(nameof(binding)), allowWrite, injectAllowWriteParameter, onCommandCompleted);

    /// <summary>Create a derived SDK instance with explicit write authorization enabled or disabled.</summary>
    public Shapez2AutomationSdk WithWriteAuthorization(bool enabled) =>
        new(sender, defaultTimeout, sessionBinding, enabled, injectAllowWriteParameter, onCommandCompleted);

    /// <summary>Create a derived SDK instance with a custom default command timeout.</summary>
    public Shapez2AutomationSdk WithTimeout(TimeSpan timeout) =>
        new(sender, timeout, sessionBinding, allowWrite, injectAllowWriteParameter, onCommandCompleted);

    /// <summary>Create a derived SDK instance with an execution telemetry callback.</summary>
    public Shapez2AutomationSdk WithTelemetry(Action<BridgeCommandTelemetry>? callback) =>
        new(sender, defaultTimeout, sessionBinding, allowWrite, injectAllowWriteParameter, callback);

    /// <summary>Send any catalogued operation directly and return a typed <see cref="BridgeResponse"/>.</summary>
    public async Task<BridgeResponse> SendAsync(
        string operation,
        IDictionary<string, string>? parameters = null,
        bool requiresWrite = false,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var fields = parameters == null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(parameters, StringComparer.Ordinal);
        sessionBinding?.ApplyTo(fields);
        if (requiresWrite)
        {
            if (!allowWrite)
                throw new InvalidOperationException($"Operation '{operation}' requires explicit write authorization on Shapez2AutomationSdk.");
            if (injectAllowWriteParameter)
                fields["allowWrite"] = "true";
        }

        long started = Stopwatch.GetTimestamp();
        try
        {
            JsonObject raw = await sender.SendAsync(operation, fields, timeout ?? defaultTimeout, cancellationToken).ConfigureAwait(false);
            BridgeResponse response = BridgeResponse.FromJson(raw);
            onCommandCompleted?.Invoke(new BridgeCommandTelemetry(
                operation,
                response.Id,
                Stopwatch.GetElapsedTime(started),
                response.Ok,
                string.IsNullOrEmpty(response.ErrorCode) ? null : response.ErrorCode,
                null));
            return response;
        }
        catch (Exception error)
        {
            onCommandCompleted?.Invoke(new BridgeCommandTelemetry(
                operation,
                null,
                Stopwatch.GetElapsedTime(started),
                null,
                null,
                error));
            throw;
        }
    }

    internal TimeSpan ResolveTimeout(TimeSpan? timeout) => timeout ?? defaultTimeout;
    internal bool IsWriteAuthorized => allowWrite;
    internal IBridgeCommandSender UnderlyingSender => sender;

    internal static string Inv(int value) => value.ToString(CultureInfo.InvariantCulture);
    internal static string Inv(long value) => value.ToString(CultureInfo.InvariantCulture);
    internal static string Inv(float value) => value.ToString(CultureInfo.InvariantCulture);
    internal static string Inv(double value) => value.ToString(CultureInfo.InvariantCulture);
    internal static string BoolStr(bool value) => value ? "true" : "false";
    internal static string Csv(IEnumerable<long> ids) => string.Join(",", ids.Select(Inv));
    internal static string Csv(IEnumerable<uint> ids) => string.Join(",", ids.Select(id => id.ToString(CultureInfo.InvariantCulture)));

    private async Task<BridgeResponse> PollPendingAsync(
        BridgeResponse initial,
        Func<BridgeResponse, Dictionary<string, string>?> buildStatusParameters,
        string statusOperation,
        TimeSpan totalTimeout,
        CancellationToken ct)
    {
        if (!initial.Ok) return initial;
        string state = SdkJsonReader.GetString(initial.Data, "state");
        if (!string.Equals(state, "pending", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(state, "accepted", StringComparison.OrdinalIgnoreCase))
        {
            return initial;
        }

        Dictionary<string, string>? statusFields = buildStatusParameters(initial);
        if (statusFields == null)
        {
            throw new InvalidDataException($"Pending operation '{initial.Op}' has no stable token or operationId.");
        }

        var clock = Stopwatch.StartNew();
        BridgeResponse current = initial;
        while (current.Ok)
        {
            string currentState = SdkJsonReader.GetString(current.Data, "state");
            if (!string.Equals(currentState, "pending", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(currentState, "accepted", StringComparison.OrdinalIgnoreCase))
            {
                return current;
            }

            TimeSpan left = totalTimeout - clock.Elapsed;
            if (left <= AsyncOperationPollCadence)
                throw new TimeoutException($"Native completion not observed for '{initial.Op}' within {totalTimeout}; query '{statusOperation}' before retrying.");

            await Task.Delay(AsyncOperationPollCadence, ct).ConfigureAwait(false);
            left = totalTimeout - clock.Elapsed;
            if (left <= TimeSpan.Zero)
                throw new TimeoutException($"Native completion not observed for '{initial.Op}' within {totalTimeout}; query '{statusOperation}' before retrying.");

            current = await SendAsync(statusOperation, statusFields, requiresWrite: false, left, ct).ConfigureAwait(false);
        }

        return current;
    }

    internal async Task<BridgeResponse<AsyncOperationResult>> WaitForAsyncOperationAsync(
        BridgeResponse initial,
        Func<BridgeResponse, Dictionary<string, string>?> buildStatusParameters,
        string statusOperation,
        TimeSpan totalTimeout,
        CancellationToken ct)
    {
        if (!initial.Ok)
            return initial.Map(AsyncOperationResult.FromJson);

        string state = SdkJsonReader.GetString(initial.Data, "state");
        bool isPending =
            string.Equals(state, "pending", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(state, "accepted", StringComparison.OrdinalIgnoreCase) ||
            (string.Equals(initial.Op, "feature_action", StringComparison.OrdinalIgnoreCase) &&
             string.Equals(state, "unknown", StringComparison.OrdinalIgnoreCase));
        if (!isPending)
            return initial.Map(AsyncOperationResult.FromJson);

        if (sender is ISessionAwareCommandSender sessionClient)
        {
            if (string.IsNullOrWhiteSpace(initial.Id))
                throw new InvalidDataException($"Pending session operation '{initial.Op}' is missing a command id.");
            return await sessionClient.ObserveOperationTypedAsync(initial.Id, totalTimeout, ct).ConfigureAwait(false);
        }

        BridgeResponse terminal = await PollPendingAsync(initial, buildStatusParameters, statusOperation, totalTimeout, ct).ConfigureAwait(false);
        return terminal.Map(AsyncOperationResult.FromJson);
    }

    /// <summary>Bridge metadata, lifecycle status, doctor diagnostics, and session-level save/undo operations.</summary>
    public sealed class MetaSdk
    {
        private readonly Shapez2AutomationSdk sdk;
        internal MetaSdk(Shapez2AutomationSdk sdk) => this.sdk = sdk;

        /// <summary>Verify bridge responsiveness during an active game session (<c>ping</c>).</summary>
        public Task<BridgeResponse> PingAsync(TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("ping", null, false, timeout, ct);

        /// <summary>Read the current session state snapshot via bridge command (<c>status</c>).</summary>
        public Task<BridgeResponse> StatusAsync(TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("status", null, false, timeout, ct);

        /// <summary>Query the full capabilities catalog supported by the loaded bridge (<c>capabilities</c>).</summary>
        public Task<BridgeResponse> CapabilitiesAsync(TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("capabilities", null, false, timeout, ct);

        /// <summary>Query and parse the bridge capabilities catalog into a typed <see cref="CapabilityCatalog"/>.</summary>
        public async Task<BridgeResponse<CapabilityCatalog>> GetCapabilitiesAsync(TimeSpan? timeout = null, CancellationToken ct = default)
            => (await CapabilitiesAsync(timeout, ct).ConfigureAwait(false)).Map(CapabilityCatalog.FromJson);

        /// <summary>Run compact bridge diagnostics, write-gate status, and recommended next-step checks (<c>doctor</c>).</summary>
        public Task<BridgeResponse> DoctorAsync(TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("doctor", null, false, timeout, ct);

        /// <summary>Run <c>doctor</c> and parse the response into a typed <see cref="DoctorReport"/>.</summary>
        public async Task<BridgeResponse<DoctorReport>> GetDoctorAsync(TimeSpan? timeout = null, CancellationToken ct = default)
            => (await DoctorAsync(timeout, ct).ConfigureAwait(false)).Map(DoctorReport.FromJson);

        /// <summary>Inspect main menu and savegame availability during the menu phase (<c>menu_status</c>).</summary>
        public Task<BridgeResponse> MenuStatusAsync(TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("menu_status", null, false, timeout, ct);

        /// <summary>Request loading the configured fixed test save from the main menu (<c>open_test_save</c>).</summary>
        public Task<BridgeResponse> OpenTestSaveAsync(TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("open_test_save", null, requiresWrite: true, timeout, ct);

        /// <summary>Return recent failed bridge responses from <c>outbox/</c> (<c>latest_failure</c>).</summary>
        public Task<BridgeResponse> LatestFailureAsync(int limit = 10, TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("latest_failure", new Dictionary<string, string> { ["limit"] = Inv(limit) }, false, timeout, ct);

        /// <summary>Clean up old bridge <c>outbox/</c> and <c>processed/</c> files (<c>cleanup_bridge_files</c>).</summary>
        public Task<BridgeResponse> CleanupBridgeFilesAsync(double? maxAgeHours = null, bool confirmCleanup = false, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string>();
            if (maxAgeHours is double h) fields["maxAgeHours"] = Inv(h);
            if (confirmCleanup) fields["confirmCleanup"] = "true";
            return sdk.SendAsync("cleanup_bridge_files", fields, false, timeout, ct);
        }

        /// <summary>Capture a read-only sample of focus, window state, frame counters, and graphics limits (<c>runtime_conditions_snapshot</c>).</summary>
        public Task<BridgeResponse> RuntimeConditionsSnapshotAsync(string? policy = null, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string>();
            if (!string.IsNullOrWhiteSpace(policy)) fields["policy"] = policy;
            return sdk.SendAsync("runtime_conditions_snapshot", fields, false, timeout, ct);
        }

        /// <summary>Capture a typed <see cref="RuntimeConditionsSnapshot"/> (<c>runtime_conditions_snapshot</c>).</summary>
        public async Task<BridgeResponse<RuntimeConditionsSnapshot>> GetRuntimeConditionsAsync(string? policy = null, TimeSpan? timeout = null, CancellationToken ct = default)
            => (await RuntimeConditionsSnapshotAsync(policy, timeout, ct).ConfigureAwait(false)).Map(RuntimeConditionsSnapshot.FromJson);

        /// <summary>Read native player undo/redo stack counts without mutating history (<c>player_action_history_snapshot</c>).</summary>
        public Task<BridgeResponse> PlayerActionHistorySnapshotAsync(TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("player_action_history_snapshot", null, false, timeout, ct);

        /// <summary>Undo the most recent player action in the active test save (<c>undo_player_action</c>).</summary>
        public Task<BridgeResponse> UndoPlayerActionAsync(TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("undo_player_action", null, requiresWrite: true, timeout, ct);

        /// <summary>Trigger saving the active fixed test save (<c>save_game</c>).</summary>
        public Task<BridgeResponse> SaveGameAsync(TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("save_game", null, requiresWrite: true, timeout, ct);

        /// <summary>Set an unlocked linear research level in the fixed test save without spending points or saving (<c>set_research_level_fixture</c>).</summary>
        public Task<BridgeResponse> SetResearchLevelFixtureAsync(string researchId, int level, bool confirmResearchFixture = false, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string>
            {
                ["researchId"] = researchId,
                ["level"] = Inv(level),
            };
            if (confirmResearchFixture) fields["confirmResearchFixture"] = "true";
            return sdk.SendAsync("set_research_level_fixture", fields, requiresWrite: true, timeout, ct);
        }
    }

    /// <summary>Island listing, origin lookup, selection, batch snapshots, deletion, and fixture placement operations.</summary>
    public sealed class IslandsSdk
    {
        private readonly Shapez2AutomationSdk sdk;
        internal IslandsSdk(Shapez2AutomationSdk sdk) => this.sdk = sdk;

        /// <summary>List a page of islands in the active map (<c>list_islands</c>).</summary>
        public Task<BridgeResponse> ListAsync(int limit = 80, int offset = 0, TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("list_islands", new Dictionary<string, string> { ["limit"] = Inv(limit), ["offset"] = Inv(offset) }, false, timeout, ct);

        /// <summary>List a page of islands parsed into a typed <see cref="IslandListPage"/>.</summary>
        public async Task<BridgeResponse<IslandListPage>> ListPageAsync(int limit = 80, int offset = 0, TimeSpan? timeout = null, CancellationToken ct = default)
            => (await ListAsync(limit, offset, timeout, ct).ConfigureAwait(false)).Map(data => IslandListPage.FromJson(data, offset));

        /// <summary>Automatically paginate through <c>list_islands</c> and return every island in the active map.</summary>
        public async Task<IReadOnlyList<IslandSummary>> ListAllAsync(int pageSize = 500, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            if (pageSize <= 0 || pageSize > 500)
                throw new ArgumentOutOfRangeException(nameof(pageSize), "pageSize must be 1..500.");

            var results = new List<IslandSummary>();
            var seenIds = new HashSet<uint>();
            int offset = 0;
            TimeSpan budget = sdk.ResolveTimeout(timeout);
            var clock = Stopwatch.StartNew();

            while (true)
            {
                TimeSpan remaining = budget - clock.Elapsed;
                if (remaining <= TimeSpan.Zero)
                    throw new TimeoutException("Timed out paging through list_islands.");

                IslandListPage page = (await ListPageAsync(pageSize, offset, remaining, ct).ConfigureAwait(false)).RequireData();
                foreach (IslandSummary item in page.Items)
                {
                    if (!seenIds.Add(item.Id))
                        throw new InvalidOperationException("Island inventory changed while paging list_islands.");
                    results.Add(item);
                }

                offset += page.Items.Count;
                if (offset >= page.Total)
                    return results;
                if (page.Items.Count == 0)
                    throw new InvalidOperationException("Island inventory pagination did not progress.");
            }
        }

        /// <summary>Look up islands at up to eight exact chunk origins (<c>island_origin_lookup</c>).</summary>
        public Task<BridgeResponse> LookupByOriginsAsync(IEnumerable<ChunkCoordinate> origins, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            string encoded = string.Join(";", origins.Select(o => $"{Inv(o.X)},{Inv(o.Y)},{Inv(o.Z)}"));
            return sdk.SendAsync("island_origin_lookup", new Dictionary<string, string> { ["origins"] = encoded }, false, timeout, ct);
        }

        /// <summary>Look up islands by exact chunk origins and parse a typed <see cref="IslandOriginLookupResult"/>.</summary>
        public async Task<BridgeResponse<IslandOriginLookupResult>> LookupByOriginsTypedAsync(IEnumerable<ChunkCoordinate> origins, TimeSpan? timeout = null, CancellationToken ct = default)
            => (await LookupByOriginsAsync(origins, timeout, ct).ConfigureAwait(false)).Map(IslandOriginLookupResult.FromJson);

        /// <summary>Inspect present and missing island IDs for idempotent resource tracking (<c>island_resource_status</c>).</summary>
        public Task<BridgeResponse> ResourceStatusAsync(IEnumerable<long> islandIds, TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("island_resource_status", new Dictionary<string, string> { ["islandIds"] = Csv(islandIds) }, false, timeout, ct);

        /// <summary>Read an exact island group snapshot with layout hash and session identity (<c>island_batch_snapshot</c>).</summary>
        public Task<BridgeResponse> BatchSnapshotAsync(IEnumerable<long> islandIds, string? coordinateSpace = null, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string> { ["islandIds"] = Csv(islandIds) };
            if (!string.IsNullOrWhiteSpace(coordinateSpace)) fields["coordinateSpace"] = coordinateSpace;
            return sdk.SendAsync("island_batch_snapshot", fields, false, timeout, ct);
        }

        /// <summary>Read a typed <see cref="IslandBatchSnapshot"/> for the given island IDs.</summary>
        public async Task<BridgeResponse<IslandBatchSnapshot>> BatchSnapshotTypedAsync(IEnumerable<long> islandIds, string? coordinateSpace = null, TimeSpan? timeout = null, CancellationToken ct = default)
            => (await BatchSnapshotAsync(islandIds, coordinateSpace, timeout, ct).ConfigureAwait(false)).Map(IslandBatchSnapshot.FromJson);

        /// <summary>Generate a port-equivalence comparison snapshot across multiple platforms (<c>platform_equivalence_snapshot</c>).</summary>
        public Task<BridgeResponse> PlatformEquivalenceSnapshotAsync(
            IEnumerable<long> ids,
            IEnumerable<string>? labels = null,
            bool includeInternalFluidPorts = false,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string>
            {
                ["ids"] = Csv(ids),
                ["includeInternalFluidPorts"] = BoolStr(includeInternalFluidPorts),
            };
            if (labels != null)
            {
                string joined = string.Join(",", labels);
                if (!string.IsNullOrWhiteSpace(joined)) fields["labels"] = joined;
            }
            return sdk.SendAsync("platform_equivalence_snapshot", fields, false, timeout, ct);
        }

        /// <summary>Select a single island through the HUD mass-selection controller (<c>select_island</c>).</summary>
        public Task<BridgeResponse> SelectSingleAsync(long islandId, TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("select_island", new Dictionary<string, string> { ["islandId"] = Inv(islandId) }, requiresWrite: true, timeout, ct);

        /// <summary>Select an exact set of islands through the HUD mass-selection controller (<c>select_islands</c>).</summary>
        public Task<BridgeResponse> SelectAsync(IEnumerable<long> islandIds, TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("select_islands", new Dictionary<string, string> { ["islandIds"] = Csv(islandIds) }, requiresWrite: true, timeout, ct);

        /// <summary>Delete a single island through the game HUD deletion event (<c>delete_island</c>).</summary>
        public Task<BridgeResponse> DeleteSingleAsync(long islandId, TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("delete_island", new Dictionary<string, string> { ["islandId"] = Inv(islandId) }, requiresWrite: true, timeout, ct);

        /// <summary>Preflight or dispatch one native mass-delete action for an exact island selection (<c>delete_islands</c>).</summary>
        public Task<BridgeResponse> DeleteBatchAsync(
            IEnumerable<long> islandIds,
            bool dryRun = true,
            string? planToken = null,
            int? expectedCount = null,
            string? expectedFingerprint = null,
            bool confirmDelete = false,
            int? completionTimeoutMs = null,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string>
            {
                ["islandIds"] = Csv(islandIds),
                ["dryRun"] = BoolStr(dryRun),
            };
            if (!string.IsNullOrWhiteSpace(planToken)) fields["planToken"] = planToken;
            if (expectedCount is int count) fields["expectedCount"] = Inv(count);
            if (!string.IsNullOrWhiteSpace(expectedFingerprint)) fields["expectedFingerprint"] = expectedFingerprint;
            if (confirmDelete) fields["confirmDelete"] = "true";
            if (completionTimeoutMs is int ms) fields["completionTimeoutMs"] = Inv(ms);
            return sdk.SendAsync("delete_islands", fields, requiresWrite: !dryRun, timeout, ct);
        }

        /// <summary>Preflight or dispatch a batch island deletion and wait until terminal completion is observed.</summary>
        public async Task<BridgeResponse<AsyncOperationResult>> DeleteBatchAndWaitAsync(
            IEnumerable<long> islandIds,
            bool dryRun = true,
            string? planToken = null,
            int? expectedCount = null,
            string? expectedFingerprint = null,
            bool confirmDelete = false,
            int? completionTimeoutMs = null,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
        {
            TimeSpan totalBudget = sdk.ResolveTimeout(timeout);
            var clock = Stopwatch.StartNew();
            BridgeResponse initial = await DeleteBatchAsync(
                islandIds, dryRun, planToken, expectedCount, expectedFingerprint, confirmDelete, completionTimeoutMs, totalBudget, ct).ConfigureAwait(false);
            if (dryRun || !initial.Ok)
                return initial.Map(AsyncOperationResult.FromJson);

            TimeSpan left = totalBudget - clock.Elapsed;
            if (left <= TimeSpan.Zero) left = TimeSpan.FromMilliseconds(1);
            return await sdk.WaitForAsyncOperationAsync(
                initial,
                resp =>
                {
                    string? token = SdkJsonReader.GetNullableString(resp.Data, "planToken") ?? planToken;
                    return string.IsNullOrWhiteSpace(token) ? null : new Dictionary<string, string> { ["planToken"] = token };
                },
                "island_operation_status",
                left,
                ct).ConfigureAwait(false);
        }

        /// <summary>Query the completion status of a dispatched batch island operation (<c>island_operation_status</c>).</summary>
        public Task<BridgeResponse> OperationStatusAsync(string planToken, TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("island_operation_status", new Dictionary<string, string> { ["planToken"] = planToken }, false, timeout, ct);

        /// <summary>Preflight or place a single fixture island with optional buildings (<c>place_fixture_island</c>).</summary>
        public Task<BridgeResponse> PlaceFixtureAsync(FixtureIslandSpec spec, bool dryRun = true, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(spec);
            var buildings = spec.Buildings ?? Array.Empty<FixtureBuildingSpec>();
            var fields = new Dictionary<string, string>
            {
                ["platformDefinition"] = spec.PlatformDefinition,
                ["x"] = Inv(spec.Coordinate.X),
                ["y"] = Inv(spec.Coordinate.Y),
                ["z"] = Inv(spec.Coordinate.Z),
                ["rotation"] = Inv(spec.Rotation),
                ["buildingCount"] = Inv(buildings.Count),
                ["dryRun"] = BoolStr(dryRun),
            };
            for (int i = 0; i < buildings.Count; i++)
            {
                FixtureBuildingSpec b = buildings[i];
                string prefix = "building" + Inv(i + 1);
                fields[prefix + "Definition"] = b.Definition;
                fields[prefix + "X"] = Inv(b.X);
                fields[prefix + "Y"] = Inv(b.Y);
                fields[prefix + "Z"] = Inv(b.Z);
                fields[prefix + "Rotation"] = Inv(b.Rotation);
                if (!string.IsNullOrWhiteSpace(b.ResourceItemCode))
                    fields[prefix + "ResourceItemCode"] = b.ResourceItemCode;
            }
            return sdk.SendAsync("place_fixture_island", fields, requiresWrite: !dryRun, timeout, ct);
        }

        /// <summary>Preflight or dispatch a fixture island batch creation from raw JSON (<c>create_fixture_batch</c>).</summary>
        public Task<BridgeResponse> CreateFixtureBatchAsync(
            string fixturesJson,
            bool dryRun = true,
            bool confirmCreate = false,
            int? completionTimeoutMs = null,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string>
            {
                ["fixturesJson"] = fixturesJson,
                ["dryRun"] = BoolStr(dryRun),
            };
            if (confirmCreate) fields["confirmCreate"] = "true";
            if (completionTimeoutMs is int ms) fields["completionTimeoutMs"] = Inv(ms);
            return sdk.SendAsync("create_fixture_batch", fields, requiresWrite: !dryRun, timeout, ct);
        }

        /// <summary>Preflight or dispatch a fixture island batch creation using a <see cref="FixtureBatchBuilder"/>.</summary>
        public Task<BridgeResponse> CreateFixtureBatchAsync(
            FixtureBatchBuilder batch,
            bool dryRun = true,
            bool confirmCreate = false,
            int? completionTimeoutMs = null,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(batch);
            return CreateFixtureBatchAsync(batch.ToJsonString(), dryRun, confirmCreate, completionTimeoutMs, timeout, ct);
        }

        /// <summary>Preflight or create a fixture island batch from JSON and poll until terminal completion is observed.</summary>
        public async Task<BridgeResponse<AsyncOperationResult>> CreateFixtureBatchAndWaitAsync(
            string fixturesJson,
            bool dryRun = true,
            bool confirmCreate = false,
            int? completionTimeoutMs = null,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
        {
            TimeSpan totalBudget = sdk.ResolveTimeout(timeout);
            var clock = Stopwatch.StartNew();
            BridgeResponse initial = await CreateFixtureBatchAsync(
                fixturesJson, dryRun, confirmCreate, completionTimeoutMs, totalBudget, ct).ConfigureAwait(false);
            if (dryRun || !initial.Ok)
                return initial.Map(AsyncOperationResult.FromJson);

            TimeSpan left = totalBudget - clock.Elapsed;
            if (left <= TimeSpan.Zero) left = TimeSpan.FromMilliseconds(1);
            return await sdk.WaitForAsyncOperationAsync(
                initial,
                resp =>
                {
                    string? opId = SdkJsonReader.GetNullableString(resp.Data, "operationId");
                    return string.IsNullOrWhiteSpace(opId) ? null : new Dictionary<string, string> { ["operationId"] = opId };
                },
                "fixture_batch_status",
                left,
                ct).ConfigureAwait(false);
        }

        /// <summary>Preflight or create a fixture island batch from a <see cref="FixtureBatchBuilder"/> and wait for completion.</summary>
        public Task<BridgeResponse<AsyncOperationResult>> CreateFixtureBatchAndWaitAsync(
            FixtureBatchBuilder batch,
            bool dryRun = true,
            bool confirmCreate = false,
            int? completionTimeoutMs = null,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(batch);
            return CreateFixtureBatchAndWaitAsync(batch.ToJsonString(), dryRun, confirmCreate, completionTimeoutMs, timeout, ct);
        }

        /// <summary>Query the completion status of a fixture batch creation operation (<c>fixture_batch_status</c>).</summary>
        public Task<BridgeResponse> FixtureBatchStatusAsync(string operationId, TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("fixture_batch_status", new Dictionary<string, string> { ["operationId"] = operationId }, false, timeout, ct);

        /// <summary>List registered platform/island definitions in the loaded game (<c>definition_status</c>).</summary>
        public Task<BridgeResponse> DefinitionsAsync(string? filter = null, int? limit = null, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string>();
            if (!string.IsNullOrWhiteSpace(filter)) fields["filter"] = filter;
            if (limit is int l) fields["limit"] = Inv(l);
            return sdk.SendAsync("definition_status", fields, false, timeout, ct);
        }
    }

    /// <summary>Building definitions, configuration editing, layout plans, and runtime/I/O inspection operations.</summary>
    public sealed class BuildingsSdk
    {
        private readonly Shapez2AutomationSdk sdk;
        internal BuildingsSdk(Shapez2AutomationSdk sdk) => this.sdk = sdk;

        /// <summary>Query registered building definitions in the loaded game (<c>building_definition_status</c>).</summary>
        public Task<BridgeResponse> DefinitionsAsync(string? filter = null, int? limit = null, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string>();
            if (!string.IsNullOrWhiteSpace(filter)) fields["filter"] = filter;
            if (limit is int l) fields["limit"] = Inv(l);
            return sdk.SendAsync("building_definition_status", fields, false, timeout, ct);
        }

        /// <summary>Inspect an existing building's editable native configuration and allowed values (<c>building_configuration</c>).</summary>
        public Task<BridgeResponse> GetConfigurationAsync(long buildingId, TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("building_configuration", new Dictionary<string, string> { ["buildingId"] = Inv(buildingId) }, false, timeout, ct);

        /// <summary>Inspect an existing building's configuration and parse a typed <see cref="BuildingConfigurationSnapshot"/>.</summary>
        public async Task<BridgeResponse<BuildingConfigurationSnapshot>> GetConfigurationTypedAsync(long buildingId, TimeSpan? timeout = null, CancellationToken ct = default)
            => (await GetConfigurationAsync(buildingId, timeout, ct).ConfigureAwait(false)).Map(BuildingConfigurationSnapshot.FromJson);

        /// <summary>Edit an existing building's configuration property through its native setter (<c>set_building_configuration</c>).</summary>
        public Task<BridgeResponse> SetConfigurationAsync(
            long buildingId,
            string property,
            string valueJson,
            string? expectedValueJson = null,
            bool dryRun = false,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string>
            {
                ["buildingId"] = Inv(buildingId),
                ["property"] = property,
                ["valueJson"] = valueJson,
                ["dryRun"] = BoolStr(dryRun),
            };
            if (expectedValueJson != null) fields["expectedValueJson"] = expectedValueJson;
            return sdk.SendAsync("set_building_configuration", fields, requiresWrite: !dryRun, timeout, ct);
        }

        /// <summary>Add, move, rotate, replace, or delete a building within an existing island (<c>edit_building</c>).</summary>
        public Task<BridgeResponse> EditAsync(BuildingEditRequest request, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            var fields = new Dictionary<string, string>
            {
                ["action"] = request.Action,
                ["dryRun"] = BoolStr(request.DryRun),
            };
            if (request.BuildingId is long bid) fields["buildingId"] = Inv(bid);
            if (!string.IsNullOrWhiteSpace(request.ExpectedEditToken)) fields["expectedEditToken"] = request.ExpectedEditToken;
            if (request.IslandId is long iid) fields["islandId"] = Inv(iid);
            if (!string.IsNullOrWhiteSpace(request.Definition)) fields["definition"] = request.Definition;
            if (request.X is int x) fields["x"] = Inv(x);
            if (request.Y is int y) fields["y"] = Inv(y);
            if (request.Z is int z) fields["z"] = Inv(z);
            if (request.Rotation is int r) fields["rotation"] = Inv(r);
            if (request.ConfirmEdit) fields["confirmEdit"] = "true";
            return sdk.SendAsync("edit_building", fields, requiresWrite: !request.DryRun, timeout, ct);
        }

        /// <summary>Delete a single building through the HUD modification action path (<c>delete_building_action</c>).</summary>
        public Task<BridgeResponse> DeleteActionAsync(long buildingId, bool confirmDeleteBuilding = false, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string> { ["buildingId"] = Inv(buildingId) };
            if (confirmDeleteBuilding) fields["confirmDeleteBuilding"] = "true";
            return sdk.SendAsync("delete_building_action", fields, requiresWrite: true, timeout, ct);
        }

        /// <summary>Validate or apply a multi-building layout plan JSON in one native undoable action (<c>layout_apply</c>).</summary>
        public Task<BridgeResponse> ApplyLayoutAsync(
            JsonNode plan,
            bool dryRun = true,
            bool confirmEdit = false,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(plan);
            var fields = new Dictionary<string, string>
            {
                ["planJson"] = plan.ToJsonString(new JsonSerializerOptions { WriteIndented = false }),
                ["dryRun"] = BoolStr(dryRun),
            };
            if (confirmEdit) fields["confirmEdit"] = "true";
            return sdk.SendAsync("layout_apply", fields, requiresWrite: !dryRun, timeout, ct);
        }

        /// <summary>Validate or apply a multi-building <see cref="LayoutPlanBuilder"/> plan (<c>layout_apply</c>).</summary>
        public Task<BridgeResponse> ApplyLayoutAsync(
            LayoutPlanBuilder plan,
            bool dryRun = true,
            bool confirmEdit = false,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(plan);
            return ApplyLayoutAsync(plan.ToJsonObject(), dryRun, confirmEdit, timeout, ct);
        }

        /// <summary>Read native item endpoint identities, geometry, lane state, and connection observations (<c>building_io_snapshot</c>).</summary>
        public Task<BridgeResponse> ObserveIoAsync(IEnumerable<long> islandIds, int? limit = null, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string> { ["islandIds"] = Csv(islandIds) };
            if (limit is int l) fields["limit"] = Inv(l);
            return sdk.SendAsync("building_io_snapshot", fields, false, timeout, ct);
        }

        /// <summary>Read placed building configurations, connectors, and native lane states without attaching hooks (<c>building_runtime_snapshot</c>).</summary>
        public Task<BridgeResponse> RuntimeSnapshotAsync(long? islandId = null, string? definitionFilter = null, int? limit = null, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string>();
            if (islandId is long iid) fields["islandId"] = Inv(iid);
            if (!string.IsNullOrWhiteSpace(definitionFilter)) fields["definitionFilter"] = definitionFilter;
            if (limit is int l) fields["limit"] = Inv(l);
            return sdk.SendAsync("building_runtime_snapshot", fields, false, timeout, ct);
        }

        /// <summary>Run the native notch processor and report the synchronized port pair (<c>notch_port_pair_probe</c>).</summary>
        public Task<BridgeResponse> NotchPortPairProbeAsync(long buildingId, TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("notch_port_pair_probe", new Dictionary<string, string> { ["buildingId"] = Inv(buildingId) }, false, timeout, ct);

        /// <summary>Create or dispose an explicit acceptance fixture actor scope (<c>building_acceptance_scope</c>).</summary>
        public Task<BridgeResponse> AcceptanceScopeAsync(
            string action,
            IEnumerable<long>? islandIds = null,
            string? acceptanceToken = null,
            bool confirmProbe = false,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string> { ["action"] = action };
            if (islandIds != null)
            {
                string encoded = Csv(islandIds);
                if (!string.IsNullOrWhiteSpace(encoded)) fields["islandIds"] = encoded;
            }
            if (!string.IsNullOrWhiteSpace(acceptanceToken)) fields["acceptanceToken"] = acceptanceToken;
            if (confirmProbe) fields["confirmProbe"] = "true";
            return sdk.SendAsync("building_acceptance_scope", fields, requiresWrite: true, timeout, ct);
        }
    }

    /// <summary>Blueprint inspection, export, preview, coordinate placement, and session copy/paste operations.</summary>
    public sealed class BlueprintsSdk
    {
        private readonly Shapez2AutomationSdk sdk;
        internal BlueprintsSdk(Shapez2AutomationSdk sdk) => this.sdk = sdk;

        /// <summary>Inspect a blueprint file or code via the native importer without starting a preview (<c>blueprint_inspect</c>).</summary>
        public Task<BridgeResponse> InspectAsync(string? path = null, string? code = null, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string>();
            if (!string.IsNullOrWhiteSpace(path)) fields["path"] = path;
            if (!string.IsNullOrWhiteSpace(code)) fields["code"] = code;
            return sdk.SendAsync("blueprint_inspect", fields, false, timeout, ct);
        }

        /// <summary>Inspect a blueprint file or code and parse a typed <see cref="BlueprintInspection"/>.</summary>
        public async Task<BridgeResponse<BlueprintInspection>> InspectTypedAsync(string? path = null, string? code = null, TimeSpan? timeout = null, CancellationToken ct = default)
            => (await InspectAsync(path, code, timeout, ct).ConfigureAwait(false)).Map(BlueprintInspection.FromJson);

        /// <summary>Export an island group using the native exporter without modifying the preview or clipboard (<c>blueprint_export</c>).</summary>
        public Task<BridgeResponse> ExportAsync(IEnumerable<long> islandIds, TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("blueprint_export", new Dictionary<string, string> { ["islandIds"] = Csv(islandIds) }, false, timeout, ct);

        /// <summary>Export an island group and parse a typed <see cref="BlueprintExportResult"/>.</summary>
        public async Task<BridgeResponse<BlueprintExportResult>> ExportTypedAsync(IEnumerable<long> islandIds, TimeSpan? timeout = null, CancellationToken ct = default)
            => (await ExportAsync(islandIds, timeout, ct).ConfigureAwait(false)).Map(BlueprintExportResult.FromJson);

        /// <summary>Start an imported blueprint preview from a file path or code (<c>blueprint_start_preview</c>).</summary>
        public Task<BridgeResponse> StartPreviewAsync(string? path = null, string? code = null, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string>();
            if (!string.IsNullOrWhiteSpace(path)) fields["path"] = path;
            if (!string.IsNullOrWhiteSpace(code)) fields["code"] = code;
            return sdk.SendAsync("blueprint_start_preview", fields, requiresWrite: true, timeout, ct);
        }

        /// <summary>Start an imported blueprint preview inside a managed <see cref="BlueprintPreviewScope"/>.</summary>
        public async Task<BlueprintPreviewScope> StartPreviewScopeAsync(string? path = null, string? code = null, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            BridgeResponse start = (await StartPreviewAsync(path, code, timeout, ct).ConfigureAwait(false)).EnsureSuccess();
            return new BlueprintPreviewScope(sdk, start, sdk.ResolveTimeout(timeout));
        }

        /// <summary>Start an official blueprint preview copied from an existing island (<c>start_island_blueprint_preview</c>).</summary>
        public Task<BridgeResponse> StartIslandPreviewAsync(long islandId, TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("start_island_blueprint_preview", new Dictionary<string, string> { ["islandId"] = Inv(islandId) }, requiresWrite: true, timeout, ct);

        /// <summary>Load a <c>.spz2bp</c> file and start an official blueprint preview (<c>start_blueprint_file_preview</c>).</summary>
        public Task<BridgeResponse> StartFilePreviewAsync(string path, TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("start_blueprint_file_preview", new Dictionary<string, string> { ["path"] = path }, requiresWrite: true, timeout, ct);

        /// <summary>Cancel and stop the active blueprint placement preview (<c>stop_blueprint</c>).</summary>
        public Task<BridgeResponse> StopPreviewAsync(TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("stop_blueprint", null, requiresWrite: true, timeout, ct);

        /// <summary>Copy currently selected islands into a session-scoped blueprint token without touching the system clipboard (<c>copy_selection</c>).</summary>
        public Task<BridgeResponse> CopySelectionAsync(TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("copy_selection", null, requiresWrite: true, timeout, ct);

        /// <summary>Start a blueprint preview from a session-scoped blueprint token (<c>paste_selection</c>).</summary>
        public Task<BridgeResponse> PasteSelectionAsync(string blueprintToken, TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("paste_selection", new Dictionary<string, string> { ["blueprintToken"] = blueprintToken }, requiresWrite: true, timeout, ct);

        /// <summary>Confirm placement of the active island blueprint preview at an explicit chunk coordinate (<c>confirm_blueprint_placement_at_coordinate</c>).</summary>
        public Task<BridgeResponse> ConfirmPlacementAtCoordinateAsync(
            ChunkCoordinate coordinate,
            int rotation = 0,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
            => sdk.SendAsync("confirm_blueprint_placement_at_coordinate", new Dictionary<string, string>
            {
                ["x"] = Inv(coordinate.X),
                ["y"] = Inv(coordinate.Y),
                ["z"] = Inv(coordinate.Z),
                ["rotation"] = Inv(rotation),
            }, requiresWrite: true, timeout, ct);

        /// <summary>Inspect, preview, place at explicit coordinates, and verify exact created island and building counts.</summary>
        public async Task<BridgeResponse<BlueprintPlacementResult>> PlaceAsync(
            BlueprintPlacementRequest request,
            bool confirmPlace = true,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            if (!confirmPlace)
                throw new ArgumentException("confirmPlace must be true to place a blueprint.", nameof(confirmPlace));
            if (!sdk.IsWriteAuthorized)
                throw new InvalidOperationException("Operation 'blueprint-place' requires explicit write authorization on Shapez2AutomationSdk.");

            TimeSpan budget = sdk.ResolveTimeout(timeout);
            if (sdk.UnderlyingSender is ISessionAwareCommandSender sessionClient)
            {
                JsonObject raw = await sessionClient.PlaceBlueprintAsync(request, budget, ct).ConfigureAwait(false);
                return BridgeResponse.FromJson(raw).Map(BlueprintPlacementResult.FromJson);
            }

            if (string.IsNullOrWhiteSpace(request.Path) == string.IsNullOrWhiteSpace(request.Code))
                throw new ArgumentException("Provide exactly one of Path or Code in BlueprintPlacementRequest.");
            if (request.Rotation < 0 || request.Rotation > 3)
                throw new ArgumentOutOfRangeException(nameof(request), "Rotation must be 0..3.");

            var clock = Stopwatch.StartNew();
            TimeSpan RemainingOrThrow()
            {
                TimeSpan left = budget - clock.Elapsed;
                return left > TimeSpan.Zero ? left : throw new TimeoutException("Blueprint placement budget expired.");
            }

            BlueprintInspection inspection = (await InspectTypedAsync(request.Path, request.Code, RemainingOrThrow(), ct).ConfigureAwait(false)).RequireData();
            if (inspection.IslandCount < 1)
                throw new ArgumentException("PlaceAsync currently requires an island blueprint.");

            HashSet<uint> before = (await sdk.Islands.ListAllAsync(500, RemainingOrThrow(), ct).ConfigureAwait(false))
                .Select(i => i.Id)
                .ToHashSet();

            bool previewStarted = false;
            try
            {
                (await StartPreviewAsync(request.Path, request.Code, RemainingOrThrow(), ct).ConfigureAwait(false)).EnsureSuccess();
                previewStarted = true;

                BridgeResponse completion = (await ConfirmPlacementAtCoordinateAsync(
                    new ChunkCoordinate(request.X, request.Y, request.Z),
                    request.Rotation,
                    RemainingOrThrow(),
                    ct).ConfigureAwait(false)).EnsureSuccess();

                HashSet<uint> after = (await sdk.Islands.ListAllAsync(500, RemainingOrThrow(), ct).ConfigureAwait(false))
                    .Select(i => i.Id)
                    .ToHashSet();
                uint[] createdIds = after.Except(before).Order().ToArray();
                if (createdIds.Length != inspection.IslandCount)
                    throw new InvalidOperationException($"Native blueprint island count mismatch: expected {inspection.IslandCount}, observed {createdIds.Length}.");

                BridgeResponse snapshotResponse;
                while (true)
                {
                    snapshotResponse = (await sdk.Islands.BatchSnapshotAsync(
                        createdIds.Select(id => (long)id),
                        "island-local",
                        RemainingOrThrow(),
                        ct).ConfigureAwait(false)).EnsureSuccess();
                    int observedBuildings = snapshotResponse.Data["items"]?.AsArray().Sum(row => row?["buildings"]?.AsArray().Count ?? 0) ?? 0;
                    if (observedBuildings == inspection.BuildingCount) break;
                    if (observedBuildings > inspection.BuildingCount)
                        throw new InvalidOperationException("Blueprint created building count exceeded expected inspection count.");
                    TimeSpan left = budget - clock.Elapsed;
                    if (left <= AsyncOperationPollCadence)
                        throw new TimeoutException("Timed out waiting for placed blueprint building count stabilization.");
                    await Task.Delay(AsyncOperationPollCadence, ct).ConfigureAwait(false);
                }

                var createdArray = new JsonArray();
                foreach (uint id in createdIds) createdArray.Add(id);

                var data = new JsonObject
                {
                    ["state"] = "succeeded",
                    ["createdIslandIds"] = createdArray,
                    ["inspection"] = inspection.Raw.DeepClone(),
                    ["snapshot"] = snapshotResponse.Data.DeepClone(),
                    ["completion"] = completion.Data.DeepClone(),
                    ["controlPath"] = "game-controller",
                    ["saveInvoked"] = false,
                };
                var envelope = new BridgeResponse(
                    1,
                    completion.Id,
                    "blueprint-place",
                    true,
                    string.Empty,
                    "native placement and created entity counts observed",
                    data,
                    null,
                    new JsonObject
                    {
                        ["protocolVersion"] = 1,
                        ["id"] = completion.Id,
                        ["op"] = "blueprint-place",
                        ["ok"] = true,
                        ["errorCode"] = string.Empty,
                        ["message"] = "native placement and created entity counts observed",
                        ["data"] = data.DeepClone(),
                    });
                return envelope.Map(BlueprintPlacementResult.FromJson);
            }
            finally
            {
                if (previewStarted)
                {
                    try { await StopPreviewAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(false); }
                    catch { /* Preserve original exception or allow explicit stop scopes to report cleanup issues. */ }
                }
            }
        }
    }

    /// <summary>Camera viewport inspection, island/chunk focusing, coordinate overlay, and screenshot operations.</summary>
    public sealed class ViewportSdk
    {
        private readonly Shapez2AutomationSdk sdk;
        internal ViewportSdk(Shapez2AutomationSdk sdk) => this.sdk = sdk;

        /// <summary>Read the current camera viewport position, zoom, and rotation (<c>viewport_snapshot</c>).</summary>
        public Task<BridgeResponse> SnapshotAsync(TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("viewport_snapshot", null, false, timeout, ct);

        /// <summary>Read the current camera viewport snapshot into a typed <see cref="ViewportSnapshot"/>.</summary>
        public async Task<BridgeResponse<ViewportSnapshot>> SnapshotTypedAsync(TimeSpan? timeout = null, CancellationToken ct = default)
            => (await SnapshotAsync(timeout, ct).ConfigureAwait(false)).Map(ViewportSnapshot.FromJson);

        /// <summary>Focus the camera on the specified island (<c>focus_island</c>).</summary>
        public Task<BridgeResponse> FocusIslandAsync(long islandId, string? viewPreset = null, float? zoom = null, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string> { ["islandId"] = Inv(islandId) };
            if (!string.IsNullOrWhiteSpace(viewPreset)) fields["viewPreset"] = viewPreset;
            if (zoom is float z) fields["zoom"] = Inv(z);
            return sdk.SendAsync("focus_island", fields, false, timeout, ct);
        }

        /// <summary>Focus the camera at an arbitrary world coordinate (<c>focus_position</c>).</summary>
        public Task<BridgeResponse> FocusPositionAsync(
            float x,
            float y,
            int z = 0,
            float? zoom = null,
            float? angle = null,
            float? rotationDegrees = null,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string>
            {
                ["x"] = Inv(x),
                ["y"] = Inv(y),
                ["z"] = Inv(z),
            };
            if (zoom is float zm) fields["zoom"] = Inv(zm);
            if (angle is float a) fields["angle"] = Inv(a);
            if (rotationDegrees is float r) fields["rotationDegrees"] = Inv(r);
            return sdk.SendAsync("focus_position", fields, false, timeout, ct);
        }

        /// <summary>Focus the camera at the center of the specified global chunk (<c>focus_chunk</c>).</summary>
        public Task<BridgeResponse> FocusChunkAsync(ChunkCoordinate chunk, float? zoom = null, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string>
            {
                ["x"] = Inv(chunk.X),
                ["y"] = Inv(chunk.Y),
                ["z"] = Inv(chunk.Z),
            };
            if (zoom is float z) fields["zoom"] = Inv(z);
            return sdk.SendAsync("focus_chunk", fields, false, timeout, ct);
        }

        /// <summary>Request Unity to capture a screenshot to <paramref name="path"/> (<c>capture_screenshot</c>).</summary>
        public Task<BridgeResponse> CaptureScreenshotAsync(string path, int? superSize = null, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string> { ["path"] = path };
            if (superSize is int s) fields["superSize"] = Inv(s);
            return sdk.SendAsync("capture_screenshot", fields, false, timeout, ct);
        }

        /// <summary>Focus an island and capture a screenshot (<c>focus_island_screenshot</c>).</summary>
        public Task<BridgeResponse> FocusIslandScreenshotAsync(
            long islandId,
            string? path = null,
            string? viewPreset = null,
            float? zoom = null,
            float? nativeZoom = null,
            float? angle = null,
            float? rotationDegrees = null,
            int? superSize = null,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string> { ["islandId"] = Inv(islandId) };
            if (!string.IsNullOrWhiteSpace(path)) fields["path"] = path;
            if (!string.IsNullOrWhiteSpace(viewPreset)) fields["viewPreset"] = viewPreset;
            if (zoom is float z) fields["zoom"] = Inv(z);
            if (nativeZoom is float nz) fields["nativeZoom"] = Inv(nz);
            if (angle is float a) fields["angle"] = Inv(a);
            if (rotationDegrees is float r) fields["rotationDegrees"] = Inv(r);
            if (superSize is int s) fields["superSize"] = Inv(s);
            return sdk.SendAsync("focus_island_screenshot", fields, false, timeout, ct);
        }

        /// <summary>Toggle the read-only platform chunk coordinate overlay (<c>coordinate_overlay</c>).</summary>
        public Task<BridgeResponse> SetCoordinateOverlayAsync(bool enabled, int? maxLabels = null, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string> { ["enabled"] = BoolStr(enabled) };
            if (maxLabels is int max) fields["maxLabels"] = Inv(max);
            return sdk.SendAsync("coordinate_overlay", fields, false, timeout, ct);
        }
    }

    /// <summary>Graphics quality snapshot, preset application, whitelisted editing, and restoration operations.</summary>
    public sealed class GraphicsSdk
    {
        private readonly Shapez2AutomationSdk sdk;
        internal GraphicsSdk(Shapez2AutomationSdk sdk) => this.sdk = sdk;

        /// <summary>Read native graphics quality settings and optionally capture a restore token (<c>graphics_settings_snapshot</c>).</summary>
        public Task<BridgeResponse> SnapshotAsync(bool capture = false, TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("graphics_settings_snapshot", new Dictionary<string, string> { ["capture"] = BoolStr(capture) }, false, timeout, ct);

        /// <summary>Read native graphics quality settings into a typed <see cref="GraphicsSettingsSnapshot"/>.</summary>
        public async Task<BridgeResponse<GraphicsSettingsSnapshot>> SnapshotTypedAsync(bool capture = false, TimeSpan? timeout = null, CancellationToken ct = default)
            => (await SnapshotAsync(capture, timeout, ct).ConfigureAwait(false)).Map(GraphicsSettingsSnapshot.FromJson);

        /// <summary>Apply the native minimal graphics quality preset under an existing <paramref name="snapshotToken"/> (<c>graphics_settings_minimal</c>).</summary>
        public Task<BridgeResponse> ApplyMinimalAsync(string snapshotToken, TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("graphics_settings_minimal", new Dictionary<string, string> { ["snapshotToken"] = snapshotToken }, requiresWrite: true, timeout, ct);

        /// <summary>Update one whitelisted graphics quality option under an existing <paramref name="snapshotToken"/> (<c>graphics_settings_set</c>).</summary>
        public Task<BridgeResponse> SetOptionAsync(string snapshotToken, string optionId, string value, TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("graphics_settings_set", new Dictionary<string, string>
            {
                ["snapshotToken"] = snapshotToken,
                ["optionId"] = optionId,
                ["value"] = value,
            }, requiresWrite: true, timeout, ct);

        /// <summary>Restore the graphics settings snapshot captured for <paramref name="snapshotToken"/> (<c>graphics_settings_restore</c>).</summary>
        public Task<BridgeResponse> RestoreAsync(string snapshotToken, TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("graphics_settings_restore", new Dictionary<string, string> { ["snapshotToken"] = snapshotToken }, requiresWrite: true, timeout, ct);

        /// <summary>Capture a graphics snapshot token wrapped in an <see cref="IAsyncDisposable"/> <see cref="GraphicsSettingsScope"/>.</summary>
        public async Task<GraphicsSettingsScope> EnterManagedScopeAsync(TimeSpan? timeout = null, CancellationToken ct = default)
        {
            GraphicsSettingsSnapshot snap = (await SnapshotTypedAsync(capture: true, timeout, ct).ConfigureAwait(false)).RequireData();
            string token = snap.SnapshotToken ?? throw new InvalidDataException("graphics_settings_snapshot did not return a snapshotToken.");
            return new GraphicsSettingsScope(sdk, token, snap, null, sdk.ResolveTimeout(timeout));
        }

        /// <summary>Capture graphics settings, apply the minimal preset, and return an auto-restoring <see cref="GraphicsSettingsScope"/>.</summary>
        public async Task<GraphicsSettingsScope> EnterMinimalScopeAsync(TimeSpan? timeout = null, CancellationToken ct = default)
        {
            GraphicsSettingsSnapshot snap = (await SnapshotTypedAsync(capture: true, timeout, ct).ConfigureAwait(false)).RequireData();
            string token = snap.SnapshotToken ?? throw new InvalidDataException("graphics_settings_snapshot did not return a snapshotToken.");
            try
            {
                BridgeResponse applied = (await ApplyMinimalAsync(token, timeout, ct).ConfigureAwait(false)).EnsureSuccess();
                return new GraphicsSettingsScope(sdk, token, snap, applied, sdk.ResolveTimeout(timeout));
            }
            catch
            {
                try { await RestoreAsync(token, TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(false); } catch { }
                throw;
            }
        }
    }

    /// <summary>Discovery, action invocation, status polling, and virtual I/O inspection for optional Mod feature services.</summary>
    public sealed class FeatureServicesSdk
    {
        private readonly Shapez2AutomationSdk sdk;
        internal FeatureServicesSdk(Shapez2AutomationSdk sdk) => this.sdk = sdk;

        /// <summary>Discover registered optional Mod feature services (<c>feature_services</c>).</summary>
        public Task<BridgeResponse> DiscoverAsync(TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("feature_services", null, false, timeout, ct);

        /// <summary>Discover registered optional Mod feature services into a typed <see cref="FeatureServiceDiscoveryResult"/>.</summary>
        public async Task<BridgeResponse<FeatureServiceDiscoveryResult>> DiscoverTypedAsync(TimeSpan? timeout = null, CancellationToken ct = default)
            => (await DiscoverAsync(timeout, ct).ConfigureAwait(false)).Map(FeatureServiceDiscoveryResult.FromJson);

        /// <summary>Delegate a confirmed action to an owning Mod feature service (<c>feature_action</c>).</summary>
        public Task<BridgeResponse> InvokeActionAsync(
            string serviceId,
            string expectedServiceInstanceId,
            string action,
            IEnumerable<long> islandIds,
            bool dryRun = false,
            bool confirmAction = false,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string>
            {
                ["serviceId"] = serviceId,
                ["expectedServiceInstanceId"] = expectedServiceInstanceId,
                ["action"] = action,
                ["islandIds"] = Csv(islandIds),
                ["dryRun"] = BoolStr(dryRun),
            };
            if (confirmAction) fields["confirmAction"] = "true";
            return sdk.SendAsync("feature_action", fields, requiresWrite: !dryRun, timeout, ct);
        }

        /// <summary>Delegate a feature service action and wait until terminal completion is observed.</summary>
        public async Task<BridgeResponse<AsyncOperationResult>> InvokeActionAndWaitAsync(
            string serviceId,
            string expectedServiceInstanceId,
            string action,
            IEnumerable<long> islandIds,
            bool dryRun = false,
            bool confirmAction = false,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
        {
            TimeSpan totalBudget = sdk.ResolveTimeout(timeout);
            var clock = Stopwatch.StartNew();
            BridgeResponse initial = await InvokeActionAsync(
                serviceId, expectedServiceInstanceId, action, islandIds, dryRun, confirmAction, totalBudget, ct).ConfigureAwait(false);
            if (dryRun || !initial.Ok)
                return initial.Map(AsyncOperationResult.FromJson);

            TimeSpan left = totalBudget - clock.Elapsed;
            if (left <= TimeSpan.Zero) left = TimeSpan.FromMilliseconds(1);
            return await sdk.WaitForAsyncOperationAsync(
                initial,
                resp =>
                {
                    string? opId = SdkJsonReader.GetNullableString(resp.Data, "operationId");
                    return string.IsNullOrWhiteSpace(opId)
                        ? null
                        : new Dictionary<string, string>
                        {
                            ["serviceId"] = serviceId,
                            ["expectedServiceInstanceId"] = expectedServiceInstanceId,
                            ["operationId"] = opId,
                        };
                },
                "feature_operation_status",
                left,
                ct).ConfigureAwait(false);
        }

        /// <summary>Query an owning Mod's original operation status without replaying the action (<c>feature_operation_status</c>).</summary>
        public Task<BridgeResponse> OperationStatusAsync(
            string serviceId,
            string expectedServiceInstanceId,
            string operationId,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
            => sdk.SendAsync("feature_operation_status", new Dictionary<string, string>
            {
                ["serviceId"] = serviceId,
                ["expectedServiceInstanceId"] = expectedServiceInstanceId,
                ["operationId"] = operationId,
            }, false, timeout, ct);

        /// <summary>Read a Mod feature service's logical-to-physical virtual port mapping (<c>feature_io_snapshot</c>).</summary>
        public Task<BridgeResponse> IoSnapshotAsync(
            string serviceId,
            string expectedServiceInstanceId,
            IEnumerable<long> islandIds,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
            => sdk.SendAsync("feature_io_snapshot", new Dictionary<string, string>
            {
                ["serviceId"] = serviceId,
                ["expectedServiceInstanceId"] = expectedServiceInstanceId,
                ["islandIds"] = Csv(islandIds),
            }, false, timeout, ct);
    }

    /// <summary>Experimental port-flow, placement, fault-watch, and lane-trace diagnostics.</summary>
    public sealed class DiagnosticsSdk
    {
        private readonly Shapez2AutomationSdk sdk;
        internal DiagnosticsSdk(Shapez2AutomationSdk sdk) => this.sdk = sdk;

        /// <summary>Sample island boundary item and fluid ports (<c>port_flow_snapshot</c>).</summary>
        public Task<BridgeResponse> PortFlowSnapshotAsync(long islandId, bool includeInternalFluidPorts = false, TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("port_flow_snapshot", new Dictionary<string, string>
            {
                ["islandId"] = Inv(islandId),
                ["includeInternalFluidPorts"] = BoolStr(includeInternalFluidPorts),
            }, false, timeout, ct);

        /// <summary>Sample island boundary ports into a typed <see cref="PortFlowSnapshot"/>.</summary>
        public async Task<BridgeResponse<PortFlowSnapshot>> PortFlowSnapshotTypedAsync(long islandId, bool includeInternalFluidPorts = false, TimeSpan? timeout = null, CancellationToken ct = default)
            => (await PortFlowSnapshotAsync(islandId, includeInternalFluidPorts, timeout, ct).ConfigureAwait(false)).Map(PortFlowSnapshot.FromJson);

        /// <summary>Start, inspect, or stop a bounded passive native item-port observer (<c>port_flow_observation</c>).</summary>
        public Task<BridgeResponse> PortFlowObservationAsync(
            string action,
            string? token = null,
            IEnumerable<long>? islandIds = null,
            int? durationMs = null,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string> { ["action"] = action };
            if (!string.IsNullOrWhiteSpace(token)) fields["token"] = token;
            if (islandIds != null) fields["islandIds"] = Csv(islandIds);
            if (durationMs is int ms) fields["durationMs"] = Inv(ms);
            bool requiresWrite = !string.Equals(action, "status", StringComparison.OrdinalIgnoreCase);
            return sdk.SendAsync("port_flow_observation", fields, requiresWrite, timeout, ct);
        }

        /// <summary>Start, inspect, or stop a passive port-flow observer and parse a typed <see cref="PortFlowObservationStatus"/>.</summary>
        public async Task<BridgeResponse<PortFlowObservationStatus>> PortFlowObservationTypedAsync(
            string action,
            string? token = null,
            IEnumerable<long>? islandIds = null,
            int? durationMs = null,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
            => (await PortFlowObservationAsync(action, token, islandIds, durationMs, timeout, ct).ConfigureAwait(false)).Map(PortFlowObservationStatus.FromJson);

        /// <summary>Start a passive port-flow observer wrapped in an auto-stopping <see cref="PortFlowObservationScope"/>.</summary>
        public async Task<PortFlowObservationScope> StartPortFlowScopeAsync(
            IEnumerable<long> islandIds,
            string? token = null,
            int? durationMs = null,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
        {
            string resolvedToken = string.IsNullOrWhiteSpace(token) ? Guid.NewGuid().ToString("D") : token;
            BridgeResponse started = (await PortFlowObservationAsync("start", resolvedToken, islandIds, durationMs, timeout, ct).ConfigureAwait(false)).EnsureSuccess();
            return new PortFlowObservationScope(sdk, resolvedToken, started, sdk.ResolveTimeout(timeout));
        }

        /// <summary>Attach a bounded pass-through observer to native placement events (<c>placement_observation_start</c>).</summary>
        public Task<BridgeResponse> PlacementObservationStartAsync(TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("placement_observation_start", null, requiresWrite: true, timeout, ct);

        /// <summary>Read the current native placement event observer snapshot (<c>placement_observation_read</c>).</summary>
        public Task<BridgeResponse> PlacementObservationReadAsync(TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("placement_observation_read", null, false, timeout, ct);

        /// <summary>Detach native placement observer callbacks and return the final snapshot (<c>placement_observation_stop</c>).</summary>
        public Task<BridgeResponse> PlacementObservationStopAsync(TimeSpan? timeout = null, CancellationToken ct = default)
            => sdk.SendAsync("placement_observation_stop", null, requiresWrite: true, timeout, ct);

        /// <summary>Start placement event observation inside an auto-detaching <see cref="PlacementObservationScope"/>.</summary>
        public async Task<PlacementObservationScope> StartPlacementObservationScopeAsync(TimeSpan? timeout = null, CancellationToken ct = default)
        {
            BridgeResponse started = (await PlacementObservationStartAsync(timeout, ct).ConfigureAwait(false)).EnsureSuccess();
            return new PlacementObservationScope(sdk, started, sdk.ResolveTimeout(timeout));
        }
    }

    /// <summary>Unity UI tree inspection, button invocation, and screen hit-probe operations.</summary>
    public sealed class UiSdk
    {
        private readonly Shapez2AutomationSdk sdk;
        internal UiSdk(Shapez2AutomationSdk sdk) => this.sdk = sdk;

        /// <summary>Capture visible elements of the Unity UI hierarchy (<c>ui_snapshot</c>).</summary>
        public Task<BridgeResponse> SnapshotAsync(int? limit = null, string? filter = null, bool includeInactive = false, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string> { ["includeInactive"] = BoolStr(includeInactive) };
            if (limit is int l) fields["limit"] = Inv(l);
            if (!string.IsNullOrWhiteSpace(filter)) fields["filter"] = filter;
            return sdk.SendAsync("ui_snapshot", fields, false, timeout, ct);
        }

        /// <summary>List native UI buttons including icon-only buttons with exact hierarchy paths (<c>ui_buttons</c>).</summary>
        public Task<BridgeResponse> ListButtonsAsync(string? filter = null, bool includeInactive = false, int? limit = null, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string> { ["includeInactive"] = BoolStr(includeInactive) };
            if (!string.IsNullOrWhiteSpace(filter)) fields["filter"] = filter;
            if (limit is int l) fields["limit"] = Inv(l);
            return sdk.SendAsync("ui_buttons", fields, false, timeout, ct);
        }

        /// <summary>Inspect a native UI button by exact path/instance ID or text (<c>ui_button_status</c>).</summary>
        public Task<BridgeResponse> ButtonStatusAsync(string? buttonPath = null, int? expectedInstanceId = null, string? text = null, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string>();
            if (!string.IsNullOrWhiteSpace(buttonPath)) fields["buttonPath"] = buttonPath;
            if (expectedInstanceId is int id) fields["expectedInstanceId"] = Inv(id);
            if (!string.IsNullOrWhiteSpace(text)) fields["text"] = text;
            return sdk.SendAsync("ui_button_status", fields, false, timeout, ct);
        }

        /// <summary>Invoke a native UI button by exact path/instance ID or text (<c>click_ui_button</c>).</summary>
        public Task<BridgeResponse> ClickButtonAsync(string? buttonPath = null, int? expectedInstanceId = null, string? text = null, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string>();
            if (!string.IsNullOrWhiteSpace(buttonPath)) fields["buttonPath"] = buttonPath;
            if (expectedInstanceId is int id) fields["expectedInstanceId"] = Inv(id);
            if (!string.IsNullOrWhiteSpace(text)) fields["text"] = text;
            return sdk.SendAsync("click_ui_button", fields, requiresWrite: true, timeout, ct);
        }

        /// <summary>Probe selectable island hits at a screen coordinate without mutating selection (<c>screen_hit_probe</c>).</summary>
        public Task<BridgeResponse> ScreenHitProbeAsync(int x, int y, bool? mustBeSelectable = null, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            var fields = new Dictionary<string, string>
            {
                ["x"] = Inv(x),
                ["y"] = Inv(y),
            };
            if (mustBeSelectable is bool m) fields["mustBeSelectable"] = BoolStr(m);
            return sdk.SendAsync("screen_hit_probe", fields, false, timeout, ct);
        }
    }
}

/// <summary>Global chunk coordinate used by bridge origin lookup, focus, and blueprint placement commands.</summary>
public readonly record struct ChunkCoordinate(int X, int Y, int Z = 0);

/// <summary>Typed parameters for <c>edit_building</c>.</summary>
public sealed record BuildingEditRequest(
    string Action,
    long? BuildingId = null,
    string? ExpectedEditToken = null,
    long? IslandId = null,
    string? Definition = null,
    int? X = null,
    int? Y = null,
    int? Z = null,
    int? Rotation = null,
    bool DryRun = true,
    bool ConfirmEdit = false);
