using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Shapez2Automation;

/// <summary>Bounded in-process command client for a prepared automation session. All commands use the session manifest journal.</summary>
public sealed class AutomationSessionClient : ISessionAwareCommandSender
{
    private readonly string runDirectory;
    private readonly string bridgeRoot;
    private readonly TimeSpan observationBudget;
    private readonly long openedTimestamp;
    private readonly bool allowWrite;

    private AutomationSessionClient(string runDirectory, string bridgeRoot, TimeSpan observationBudget, bool allowWrite, long openedTimestamp)
    {
        this.runDirectory = Path.GetFullPath(runDirectory);
        this.bridgeRoot = Path.GetFullPath(bridgeRoot);
        this.observationBudget = observationBudget;
        this.allowWrite = allowWrite;
        this.openedTimestamp = openedTimestamp;
    }

    /// <summary>Create a typed domain-oriented SDK facade backed by this journaled session client.</summary>
    public Shapez2AutomationSdk AsSdk(TimeSpan? defaultCommandBudget = null)
        => new(this, defaultCommandBudget ?? TimeSpan.FromSeconds(30), sessionBinding: null, allowWrite: allowWrite, injectAllowWriteParameter: false);

    /// <summary>Read the local <c>session.json</c> manifest as a typed <see cref="SessionSnapshot"/> without dispatching a bridge command.</summary>
    public SessionSnapshot ReadSnapshot()
        => AutomationSessionManager.TryReadSnapshot(runDirectory)
           ?? throw new FileNotFoundException("Prepared session manifest was not found.", Path.Combine(runDirectory, "session.json"));

    Task<JsonObject> IBridgeCommandSender.SendAsync(
        string operation,
        IReadOnlyDictionary<string, string>? values,
        TimeSpan? timeout,
        CancellationToken cancellationToken)
        => SendAsync(
            operation,
            values ?? new Dictionary<string, string>(StringComparer.Ordinal),
            timeout ?? TimeSpan.FromSeconds(30),
            cancellationToken);

    /// <summary>Open an existing prepared session using an optional or default bridge root.</summary>
    public static AutomationSessionClient Open(string runDirectory, TimeSpan observationBudget, bool allowWrite = false, string? bridgeRoot = null)
        => Open(runDirectory, Shapez2AutomationPaths.ResolveDefaultBridgeRoot(bridgeRoot), observationBudget, allowWrite);

    /// <summary>Open an existing prepared session. observationBudget is one total budget shared by every call.</summary>
    public static AutomationSessionClient Open(string runDirectory, string bridgeRoot, TimeSpan observationBudget, bool allowWrite = false)
    {
        if (observationBudget <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(observationBudget));
        string manifestPath = Path.Combine(Path.GetFullPath(runDirectory), "session.json");
        if (!File.Exists(manifestPath)) throw new FileNotFoundException("Prepared session manifest was not found.");
        long opened = Stopwatch.GetTimestamp();
        string directory = Path.GetDirectoryName(manifestPath)!;
        using var changed = new AutoResetEvent(false);
        using var watcher = new FileSystemWatcher(directory, "session.json") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName, EnableRaisingEvents = true };
        watcher.Changed += (_, _) => changed.Set(); watcher.Created += (_, _) => changed.Set(); watcher.Renamed += (_, _) => changed.Set();
        JsonObject manifest;
        while (true) {
            using FileStream stream = AtomicFilePublication.OpenReadShared(manifestPath);
            manifest = System.Text.Json.Nodes.JsonNode.Parse(stream)?.AsObject() ?? throw new InvalidDataException("Session manifest is invalid.");
            string? probeState = manifest["probeState"]?.GetValue<string>();
            if (probeState is not "starting") break;
            TimeSpan remaining = observationBudget - Stopwatch.GetElapsedTime(opened);
            if (remaining <= TimeSpan.Zero) throw new TimeoutException("Session probe startup identity was not published before the client observation budget expired; inspect the recorded process manifest.");
            changed.WaitOne(remaining < TimeSpan.FromSeconds(1) ? remaining : TimeSpan.FromSeconds(1));
        }
        if (manifest["bridgeRoot"]?.GetValue<string>() != Path.GetFullPath(bridgeRoot)) throw new InvalidOperationException("Client bridge root does not match the prepared session.");
        if (manifest["probeState"]?.GetValue<string>() is "running" or "unknown") {
            if (manifest["probeOwnerPid"]?.GetValue<int>() != Environment.ProcessId || manifest["probeOwnerStartedUtc"]?.GetValue<string>() is not string recordedStart)
                throw new InvalidOperationException("Client process identity does not match the recorded probe owner.");
            using Process process = Process.GetCurrentProcess();
            if (!AutomationSession.ProcessStartTimesMatch(process.StartTime, recordedStart)) throw new InvalidOperationException("Probe process identity was reused.");
        }
        bool inProbe = manifest["probeState"]?.GetValue<string>() is "running" or "unknown";
        if (allowWrite && inProbe && manifest["probeAllowWrite"]?.GetValue<bool>() != true) throw new InvalidOperationException("Probe has no explicit inherited write authorization.");
        if (manifest["probeState"]?.GetValue<string>() == "failed") throw new InvalidOperationException("Session probe startup failed; inspect session.json and the recorded process manifest.");
        return new AutomationSessionClient(runDirectory, bridgeRoot, observationBudget, allowWrite, opened);
    }

    /// <summary>Send one catalogued bridge operation and return its original bridge response. Cancellation is observed before dispatch; once sent, the caller must observe the result or its timeout in the journal.</summary>
    public Task<JsonObject> SendAsync(string operation, IReadOnlyDictionary<string, string> parameters, TimeSpan commandBudget, CancellationToken cancellationToken = default)
    {
        return Task.Run(() => {
            cancellationToken.ThrowIfCancellationRequested();
            TimeSpan remaining = Remaining(commandBudget);
            return AutomationSession.DispatchClientCommand(runDirectory, bridgeRoot, remaining, allowWrite, operation,
                parameters.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));
        }, cancellationToken);
    }

    /// <summary>Send one catalogued bridge operation and return a parsed <see cref="BridgeResponse"/>.</summary>
    public async Task<BridgeResponse> SendEnvelopeAsync(
        string operation,
        IReadOnlyDictionary<string, string>? parameters = null,
        TimeSpan? commandBudget = null,
        CancellationToken cancellationToken = default)
        => BridgeResponse.FromJson(await SendAsync(
            operation,
            parameters ?? new Dictionary<string, string>(StringComparer.Ordinal),
            commandBudget ?? TimeSpan.FromSeconds(30),
            cancellationToken).ConfigureAwait(false));

    /// <summary>Place a blueprint through the existing native placement workflow; created IDs come from verified inventory differences.</summary>
    public Task<JsonObject> PlaceBlueprintAsync(BlueprintPlacementRequest request, TimeSpan commandBudget, CancellationToken cancellationToken = default)
    {
        return Task.Run(() => {
            cancellationToken.ThrowIfCancellationRequested();
            if (!allowWrite) throw new InvalidOperationException("blueprint placement requires explicit allowWrite authority");
            if (request == null) throw new ArgumentNullException(nameof(request));
            TimeSpan remaining = Remaining(commandBudget);
            return AutomationSession.PlaceBlueprintClient(runDirectory, bridgeRoot, remaining, allowWrite, request);
        }, cancellationToken);
    }

    Task<JsonObject> ISessionAwareCommandSender.PlaceBlueprintAsync(
        BlueprintPlacementRequest request,
        TimeSpan? timeout,
        CancellationToken ct)
        => PlaceBlueprintAsync(request, timeout ?? TimeSpan.FromSeconds(60), ct);

    /// <summary>Place a blueprint through the native workflow and parse the result into a typed <see cref="BridgeResponse{BlueprintPlacementResult}"/>.</summary>
    public async Task<BridgeResponse<BlueprintPlacementResult>> PlaceBlueprintTypedAsync(
        BlueprintPlacementRequest request,
        TimeSpan? commandBudget = null,
        CancellationToken cancellationToken = default)
        => BridgeResponse.FromJson(await PlaceBlueprintAsync(request, commandBudget ?? TimeSpan.FromSeconds(60), cancellationToken).ConfigureAwait(false))
            .Map(BlueprintPlacementResult.FromJson);

    /// <summary>Observe a previously returned async command by its exact journal ID; never redispatches the producer. Cancellation is observed before observation begins.</summary>
    public Task<JsonObject> ObserveOperationAsync(string originalCommandId, TimeSpan commandBudget, CancellationToken cancellationToken = default)
    {
        return Task.Run(() => {
            cancellationToken.ThrowIfCancellationRequested();
            TimeSpan remaining = Remaining(commandBudget);
            return AutomationSession.ObserveClientOperation(runDirectory, bridgeRoot, remaining, originalCommandId);
        }, cancellationToken);
    }

    /// <summary>Observe a previously returned async command and parse its effective <see cref="AsyncOperationResult"/>.</summary>
    public async Task<BridgeResponse<AsyncOperationResult>> ObserveOperationTypedAsync(
        string originalCommandId,
        TimeSpan? commandBudget = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(originalCommandId))
            throw new ArgumentException("Original command ID is required.", nameof(originalCommandId));
        JsonObject raw = await ObserveOperationAsync(
            originalCommandId,
            commandBudget ?? TimeSpan.FromSeconds(30),
            cancellationToken).ConfigureAwait(false);
        return ParseObservedOperation(raw);
    }

    internal static BridgeResponse<AsyncOperationResult> ParseObservedOperation(JsonObject raw)
    {
        BridgeResponse envelope = BridgeResponse.FromJson(raw);
        if (!envelope.Ok)
            return new BridgeResponse<AsyncOperationResult>(envelope, null);

        JsonObject effectiveData =
            (envelope.Data["completionResponse"] as JsonObject)?["data"] as JsonObject ??
            (envelope.Data["originalResponse"] as JsonObject)?["data"] as JsonObject ??
            envelope.Data;
        return new BridgeResponse<AsyncOperationResult>(envelope, AsyncOperationResult.FromJson(effectiveData));
    }

    private TimeSpan Remaining(TimeSpan requested)
    {
        if (requested <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(requested));
        TimeSpan left = observationBudget - Stopwatch.GetElapsedTime(openedTimestamp);
        if (left <= TimeSpan.Zero) throw new TimeoutException("The session client's total observation budget expired.");
        return requested < left ? requested : left;
    }
}
