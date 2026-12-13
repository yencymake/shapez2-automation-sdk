using System.Globalization;
using System.Text.Json.Nodes;

namespace Shapez2Automation;

/// <summary>Transport abstraction shared by direct bridge clients and journaled session clients.</summary>
public interface IBridgeCommandSender
{
    /// <summary>Send a single catalogued bridge operation and return the raw bridge response envelope.</summary>
    Task<JsonObject> SendAsync(
        string operation,
        IReadOnlyDictionary<string, string>? values = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);
}

/// <summary>Optional extension implemented by session-bound command senders to reconcile pending operations and blueprint placement with a session journal.</summary>
public interface ISessionAwareCommandSender : IBridgeCommandSender
{
    /// <summary>Observe a pending asynchronous bridge command until terminal state and reconcile resources with the session journal.</summary>
    Task<BridgeResponse<AsyncOperationResult>> ObserveOperationTypedAsync(
        string operationId,
        TimeSpan? timeout = null,
        CancellationToken ct = default);

    /// <summary>Execute a typed blueprint placement workflow with session journaling and automatic preview cleanup.</summary>
    Task<JsonObject> PlaceBlueprintAsync(
        BlueprintPlacementRequest request,
        TimeSpan? timeout = null,
        CancellationToken ct = default);
}

/// <summary>Optional target-session identity binding attached to outbound commands to fail closed across restarts or save switches.</summary>
public sealed record BridgeSessionBinding(
    int? ExpectedBridgeProcessId = null,
    string? ExpectedBridgeInstanceId = null,
    string? ExpectedSavegameUuid = null,
    string? AcceptanceToken = null)
{
    internal void ApplyTo(IDictionary<string, string> fields)
    {
        if (ExpectedBridgeProcessId is int pid)
            fields.TryAdd("expectedBridgeProcessId", pid.ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(ExpectedBridgeInstanceId))
            fields.TryAdd("expectedBridgeInstanceId", ExpectedBridgeInstanceId);
        if (!string.IsNullOrWhiteSpace(ExpectedSavegameUuid))
            fields.TryAdd("expectedSavegameUuid", ExpectedSavegameUuid);
        if (!string.IsNullOrWhiteSpace(AcceptanceToken))
            fields.TryAdd("acceptanceToken", AcceptanceToken);
    }
}

/// <summary>Structured, conservative failure metadata returned by bridge error responses.</summary>
/// <param name="ReasonCode">Machine-readable failure reason code.</param>
/// <param name="Category">Failure category (for example, authorization, state, validation, or execution).</param>
/// <param name="NextAction">Suggested next diagnostic or recovery action.</param>
/// <param name="Retryable">Whether retrying the same operation is known to be safe.</param>
/// <param name="WriteOutcome">Conservative assessment of whether game state may have been mutated.</param>
public sealed record BridgeFailure(
    string ReasonCode,
    string Category,
    string NextAction,
    bool? Retryable,
    string WriteOutcome)
{
    /// <summary>Parse a <c>failure</c> JSON object when present, or return <see langword="null"/>.</summary>
    public static BridgeFailure? TryParse(JsonObject? node)
    {
        if (node == null) return null;
        return new BridgeFailure(
            node["reasonCode"]?.GetValue<string>() ?? "unknown",
            node["category"]?.GetValue<string>() ?? "unknown",
            node["nextAction"]?.GetValue<string>() ?? string.Empty,
            node["retryable"] is JsonValue retry && retry.TryGetValue<bool>(out bool retryable) ? retryable : null,
            node["writeOutcome"]?.GetValue<string>() ?? "unknown");
    }
}

/// <summary>Typed wrapper around the standard protocol v1 command response envelope.</summary>
public sealed class BridgeResponse
{
    /// <summary>Initialize a parsed <see cref="BridgeResponse"/> envelope.</summary>
    public BridgeResponse(
        int protocolVersion,
        string id,
        string op,
        bool ok,
        string errorCode,
        string message,
        JsonObject data,
        BridgeFailure? failure,
        JsonObject raw)
    {
        ProtocolVersion = protocolVersion;
        Id = id;
        Op = op;
        Ok = ok;
        ErrorCode = errorCode;
        Message = message;
        Data = data;
        Failure = failure;
        Raw = raw;
    }

    /// <summary>Bridge wire protocol version (currently <c>1</c>).</summary>
    public int ProtocolVersion { get; }
    /// <summary>Unique command correlation identifier.</summary>
    public string Id { get; }
    /// <summary>Operation name (<c>op</c>) echoed by the bridge.</summary>
    public string Op { get; }
    /// <summary>Whether the bridge accepted and completed the operation.</summary>
    public bool Ok { get; }
    /// <summary>Stable error code when <see cref="Ok"/> is <see langword="false"/>, or empty string on success.</summary>
    public string ErrorCode { get; }
    /// <summary>Human-readable status or diagnostic message.</summary>
    public string Message { get; }
    /// <summary>Operation-specific JSON payload object.</summary>
    public JsonObject Data { get; }
    /// <summary>Structured failure metadata when <see cref="Ok"/> is <see langword="false"/>.</summary>
    public BridgeFailure? Failure { get; }
    /// <summary>Raw JSON envelope object as received from the bridge outbox.</summary>
    public JsonObject Raw { get; }

    /// <summary>Parse a raw bridge response JSON object into a typed <see cref="BridgeResponse"/>.</summary>
    public static BridgeResponse FromJson(JsonObject raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        if (raw["ok"] is not JsonValue okNode || !okNode.TryGetValue<bool>(out bool ok))
            throw new InvalidDataException("Bridge response is missing a boolean 'ok' field.");

        int protocolVersion = raw["protocolVersion"] is JsonValue pv && pv.TryGetValue<int>(out int version) ? version : 1;
        string id = raw["id"]?.GetValue<string>() ?? string.Empty;
        string op = raw["op"]?.GetValue<string>() ?? string.Empty;
        string errorCode = raw["errorCode"]?.GetValue<string>() ?? string.Empty;
        string message = raw["message"]?.GetValue<string>() ?? string.Empty;
        JsonObject data = raw["data"] as JsonObject ?? new JsonObject();
        BridgeFailure? failure = BridgeFailure.TryParse(raw["failure"] as JsonObject);
        return new BridgeResponse(protocolVersion, id, op, ok, errorCode, message, data, failure, raw);
    }

    /// <summary>Throw <see cref="BridgeRejectedException"/> when <see cref="Ok"/> is false; otherwise return this response.</summary>
    public BridgeResponse EnsureSuccess()
    {
        if (!Ok) throw new BridgeRejectedException(this);
        return this;
    }

    /// <summary>Map <see cref="Data"/> into a strongly typed model when <see cref="Ok"/> is true.</summary>
    public BridgeResponse<TData> Map<TData>(Func<JsonObject, TData> parser)
    {
        ArgumentNullException.ThrowIfNull(parser);
        TData? typed = Ok ? parser(Data) : default;
        return new BridgeResponse<TData>(this, typed);
    }
}

/// <summary>Strongly typed wrapper around <see cref="BridgeResponse"/>.</summary>
public sealed class BridgeResponse<TData>
{
    /// <summary>Initialize a strongly typed bridge response from a parsed envelope and optional typed payload.</summary>
    public BridgeResponse(BridgeResponse envelope, TData? data)
    {
        Envelope = envelope ?? throw new ArgumentNullException(nameof(envelope));
        Data = data;
    }

    /// <summary>Underlying untyped response envelope.</summary>
    public BridgeResponse Envelope { get; }
    /// <summary>Bridge wire protocol version.</summary>
    public int ProtocolVersion => Envelope.ProtocolVersion;
    /// <summary>Unique command correlation identifier.</summary>
    public string Id => Envelope.Id;
    /// <summary>Operation name (<c>op</c>) echoed by the bridge.</summary>
    public string Op => Envelope.Op;
    /// <summary>Whether the bridge accepted and completed the operation.</summary>
    public bool Ok => Envelope.Ok;
    /// <summary>Stable error code when <see cref="Ok"/> is <see langword="false"/>.</summary>
    public string ErrorCode => Envelope.ErrorCode;
    /// <summary>Human-readable status or diagnostic message.</summary>
    public string Message => Envelope.Message;
    /// <summary>Strongly typed parsed payload when <see cref="Ok"/> is <see langword="true"/>.</summary>
    public TData? Data { get; }
    /// <summary>Underlying raw JSON <c>data</c> object.</summary>
    public JsonObject RawData => Envelope.Data;
    /// <summary>Structured failure metadata when <see cref="Ok"/> is <see langword="false"/>.</summary>
    public BridgeFailure? Failure => Envelope.Failure;
    /// <summary>Raw JSON envelope object.</summary>
    public JsonObject Raw => Envelope.Raw;

    /// <summary>Throw <see cref="BridgeRejectedException"/> when <see cref="Ok"/> is false; otherwise return this response.</summary>
    public BridgeResponse<TData> EnsureSuccess()
    {
        Envelope.EnsureSuccess();
        return this;
    }

    /// <summary>Ensure success and return the non-null strongly typed <see cref="Data"/> payload.</summary>
    public TData RequireData()
    {
        EnsureSuccess();
        return Data ?? throw new InvalidDataException($"Bridge command '{Op}' succeeded but produced null typed data.");
    }
}

/// <summary>Lightweight command execution telemetry event emitted by <see cref="Shapez2AutomationSdk"/>.</summary>
public sealed record BridgeCommandTelemetry(
    string Operation,
    string? CommandId,
    TimeSpan Elapsed,
    bool? Ok,
    string? ErrorCode,
    Exception? Exception);

/// <summary>Exception thrown when a bridge command explicitly rejects a request (<c>ok == false</c>).</summary>
public sealed class BridgeRejectedException : Exception
{
    /// <summary>Initialize an exception wrapping a rejected <see cref="BridgeResponse"/>.</summary>
    public BridgeRejectedException(BridgeResponse response)
        : base(FormatMessage(response))
    {
        Response = response ?? throw new ArgumentNullException(nameof(response));
    }

    /// <summary>Rejected bridge response envelope.</summary>
    public BridgeResponse Response { get; }
    /// <summary>Operation name that was rejected.</summary>
    public string Operation => Response.Op;
    /// <summary>Error code returned by the bridge.</summary>
    public string ErrorCode => Response.ErrorCode;
    /// <summary>Structured failure metadata returned by the bridge, if present.</summary>
    public BridgeFailure? Failure => Response.Failure;

    private static string FormatMessage(BridgeResponse response)
    {
        string code = string.IsNullOrWhiteSpace(response.ErrorCode) ? "command_failed" : response.ErrorCode;
        return $"Bridge command '{response.Op}' failed ({code}): {response.Message}";
    }
}

/// <summary>Typed view of the local <c>state.json</c> snapshot published by the in-game bridge.</summary>
public sealed class BridgeStateSnapshot
{
    private BridgeStateSnapshot(JsonObject raw) => Raw = raw;

    /// <summary>Raw JSON object read from <c>state.json</c>.</summary>
    public JsonObject Raw { get; }
    /// <summary>Bridge wire protocol version.</summary>
    public int ProtocolVersion => SdkJsonReader.GetInt(Raw, "protocolVersion");
    /// <summary>Bridge identifier string.</summary>
    public string Bridge => SdkJsonReader.GetString(Raw, "bridge");
    /// <summary>Bridge build profile (for example, <c>production</c>).</summary>
    public string BuildProfile => SdkJsonReader.GetString(Raw, "buildProfile");
    /// <summary>Current bridge lifecycle phase.</summary>
    public string Phase => SdkJsonReader.GetString(Raw, "phase");
    /// <summary>Unique instance identifier generated for the running bridge session.</summary>
    public string BridgeInstanceId => SdkJsonReader.GetString(Raw, "bridgeInstanceId");
    /// <summary>OS process ID of the game running the bridge.</summary>
    public int BridgeProcessId => SdkJsonReader.GetInt(Raw, "bridgeProcessId");
    /// <summary>Unix timestamp in milliseconds when the bridge initialized.</summary>
    public long BridgeStartedUnixMs => SdkJsonReader.GetLong(Raw, "bridgeStartedUnixMs");
    /// <summary>Unix timestamp in milliseconds when this state snapshot was published.</summary>
    public long UnixMs => SdkJsonReader.GetLong(Raw, "unixMs");
    /// <summary>Latest heartbeat Unix timestamp in milliseconds, falling back to <see cref="UnixMs"/>.</summary>
    public long HeartbeatUnixMs
    {
        get
        {
            long hb = SdkJsonReader.GetLong(Raw, "heartbeatUnixMs");
            return hb > 0 ? hb : UnixMs;
        }
    }

    /// <summary>Configured bridge transport root directory reported by the mod.</summary>
    public string Root => SdkJsonReader.GetString(Raw, "root");
    /// <summary>Configured fixed test-save name required for write authorization.</summary>
    public string RequiredTestSaveName => SdkJsonReader.GetString(Raw, "requiredTestSaveName");
    /// <summary>Currently loaded savegame display name, if in a session.</summary>
    public string SavegameName => SdkJsonReader.GetString(Raw, "savegameName");
    /// <summary>Internal UUID of the currently loaded savegame, if in a session.</summary>
    public string SavegameInternalUuid => SdkJsonReader.GetString(Raw, "savegameInternalUuid");
    /// <summary>Whether an active game session is loaded and ready.</summary>
    public bool SessionReady => SdkJsonReader.GetBool(Raw, "sessionReady");
    /// <summary>Whether the game main menu is ready.</summary>
    public bool MainMenuReady => SdkJsonReader.GetBool(Raw, "mainMenuReady");
    /// <summary>Current main menu state name reported by the game.</summary>
    public string CurrentMainMenuState => SdkJsonReader.GetString(Raw, "currentMainMenuState");
    /// <summary>Whether the currently loaded save matches <see cref="RequiredTestSaveName"/>.</summary>
    public bool TargetTestSaveLoaded => SdkJsonReader.GetBool(Raw, "targetTestSaveLoaded");
    /// <summary>Whether bridge write commands are currently permitted.</summary>
    public bool WriteCommandsAllowed => SdkJsonReader.GetBool(Raw, "writeCommandsAllowed");
    /// <summary>Total number of islands in the active save session.</summary>
    public int IslandCount => SdkJsonReader.GetInt(Raw, "islandCount");
    /// <summary>Total number of buildings in the active save session.</summary>
    public int BuildingCount => SdkJsonReader.GetInt(Raw, "buildingCount");
    /// <summary>Number of currently selected islands.</summary>
    public int SelectedIslandCount => SdkJsonReader.GetInt(Raw, "selectedIslandCount");

    /// <summary>Build a <see cref="BridgeSessionBinding"/> pinned to this snapshot's process, instance, and save UUID.</summary>
    public BridgeSessionBinding ToSessionBinding() =>
        new(
            BridgeProcessId > 0 ? BridgeProcessId : null,
            string.IsNullOrWhiteSpace(BridgeInstanceId) ? null : BridgeInstanceId,
            string.IsNullOrWhiteSpace(SavegameInternalUuid) ? null : SavegameInternalUuid);

    /// <summary>Wrap a parsed <c>state.json</c> <see cref="JsonObject"/> in a typed <see cref="BridgeStateSnapshot"/>.</summary>
    public static BridgeStateSnapshot FromJson(JsonObject raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        return new BridgeStateSnapshot(raw);
    }
}

/// <summary>Classification of local bridge health derived without dispatching a blocking command.</summary>
public enum BridgeLocalHealthStatus
{
    /// <summary>No <c>state.json</c> file exists at the bridge root.</summary>
    Offline,
    /// <summary>The state heartbeat is stale or the recorded game process is no longer running.</summary>
    Stale,
    /// <summary>The mod is loaded and waiting for the main menu to initialize.</summary>
    ModLoadedWaitingForMenu,
    /// <summary>The game main menu is currently initializing.</summary>
    MainMenuInitializing,
    /// <summary>The game main menu is ready.</summary>
    MainMenuReady,
    /// <summary>A save session is currently loading.</summary>
    SessionLoading,
    /// <summary>A non-target save session is loaded and ready.</summary>
    SessionReady,
    /// <summary>The configured fixed test-save session is loaded and ready.</summary>
    TargetSessionReady,
    /// <summary>The bridge reported an unrecognized phase string.</summary>
    Unknown,
}

/// <summary>Structured local bridge liveness and heartbeat evaluation produced by <see cref="AutomationBridgeClient.EvaluateLocalHealth"/>.</summary>
public sealed record BridgeLocalHealthSnapshot(
    BridgeLocalHealthStatus Status,
    string StatusCode,
    bool StateFilePresent,
    bool? ProcessRunning,
    bool Fresh,
    TimeSpan? HeartbeatAge,
    bool RestartRequiredAfterBuild,
    string InstalledBridgeDllPath,
    BridgeStateSnapshot? State);
