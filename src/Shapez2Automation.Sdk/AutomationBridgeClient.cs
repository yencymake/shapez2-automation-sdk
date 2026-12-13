using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace Shapez2Automation;

/// <summary>Reusable in-process file-bridge transport. Transport success is separate from response.ok and native completion.</summary>
public sealed class AutomationBridgeClient : IBridgeCommandSender
{
    // Bridge inbox dispatch cadence is 50 ms. Poll pending native operations promptly without busy-spinning.
    private static readonly TimeSpan OperationObservationCadence = TimeSpan.FromMilliseconds(80);
    private static readonly TimeSpan ResponseFallbackPollCadence = TimeSpan.FromMilliseconds(250);
    /// <summary>Maximum single-command wait timeout enforced by <see cref="AutomationBridgeClient"/>.</summary>
    public static readonly TimeSpan MaximumCommandTimeout = TimeSpan.FromMinutes(10);

    /// <summary>Resolved full path to the bridge transport root directory.</summary>
    public string Root { get; }

    /// <summary>Initialize a bridge client targeting the specified <paramref name="root"/> directory.</summary>
    public AutomationBridgeClient(string root) => Root = Path.GetFullPath(root);

    /// <summary>Create a bridge client bound to the resolved default (or explicit) bridge root.</summary>
    public static AutomationBridgeClient CreateDefault(string? bridgeRoot = null)
        => new(Shapez2AutomationPaths.ResolveDefaultBridgeRoot(bridgeRoot));

    /// <summary>Create a typed domain-oriented SDK facade bound to this client.</summary>
    public Shapez2AutomationSdk AsSdk(
        TimeSpan? defaultTimeout = null,
        BridgeSessionBinding? sessionBinding = null,
        bool allowWrite = false)
        => new(this, defaultTimeout, sessionBinding, allowWrite);

    /// <summary>Read the local <c>state.json</c> snapshot using shared-delete semantics, or return null when absent.</summary>
    public BridgeStateSnapshot? TryReadState()
    {
        string statePath = Path.Combine(Root, "state.json");
        if (!File.Exists(statePath)) return null;
        using FileStream stream = AtomicFilePublication.OpenReadShared(statePath);
        JsonObject? parsed = JsonNode.Parse(stream)?.AsObject();
        return parsed == null ? null : BridgeStateSnapshot.FromJson(parsed);
    }

    /// <summary>
    /// Evaluate local bridge liveness and readiness from <c>state.json</c>, OS process liveness, heartbeat freshness,
    /// and installed DLL timestamp without dispatching a blocking bridge command.
    /// </summary>
    public BridgeLocalHealthSnapshot EvaluateLocalHealth(TimeSpan? staleThreshold = null, DateTimeOffset? nowUtc = null)
    {
        TimeSpan threshold = staleThreshold ?? TimeSpan.FromSeconds(5);
        if (threshold <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(staleThreshold), "Stale threshold must be positive.");

        string installedBridgeDllPath = Path.Combine(
            Directory.GetParent(Root)?.FullName ?? Root,
            "mods",
            Shapez2AutomationPaths.BridgeDirectoryName,
            "Shapez2AutomationBridge.dll");

        BridgeStateSnapshot? state = TryReadState();
        if (state == null)
        {
            return new BridgeLocalHealthSnapshot(
                BridgeLocalHealthStatus.Offline,
                "offline",
                StateFilePresent: false,
                ProcessRunning: null,
                Fresh: false,
                HeartbeatAge: null,
                RestartRequiredAfterBuild: false,
                installedBridgeDllPath,
                State: null);
        }

        long observedUnixMs = (nowUtc ?? DateTimeOffset.UtcNow).ToUnixTimeMilliseconds();
        long heartbeatUnixMs = state.HeartbeatUnixMs;
        TimeSpan? heartbeatAge = heartbeatUnixMs > 0
            ? TimeSpan.FromMilliseconds(Math.Max(0L, observedUnixMs - heartbeatUnixMs))
            : null;
        bool fresh = heartbeatAge.HasValue && heartbeatAge.Value <= threshold;
        bool? processRunning = TryCheckProcessRunning(state.BridgeProcessId);

        long installedDllLastWriteUnixMs = File.Exists(installedBridgeDllPath)
            ? new DateTimeOffset(File.GetLastWriteTimeUtc(installedBridgeDllPath)).ToUnixTimeMilliseconds()
            : 0L;
        bool restartRequiredAfterBuild =
            state.BridgeStartedUnixMs > 0 &&
            installedDllLastWriteUnixMs > state.BridgeStartedUnixMs + 1000L;

        string phase = string.IsNullOrWhiteSpace(state.Phase) ? "unknown" : state.Phase;
        BridgeLocalHealthStatus status;
        string statusCode;
        if (string.Equals(phase, "mod-loaded", StringComparison.Ordinal) && processRunning == true)
        {
            status = BridgeLocalHealthStatus.ModLoadedWaitingForMenu;
            statusCode = "mod-loaded-waiting-for-menu";
        }
        else if (fresh && processRunning != false)
        {
            statusCode = phase;
            status = phase switch
            {
                "main-menu-initializing" => BridgeLocalHealthStatus.MainMenuInitializing,
                "main-menu-ready" => BridgeLocalHealthStatus.MainMenuReady,
                "game-session-loading" => BridgeLocalHealthStatus.SessionLoading,
                "game-session-ready" => BridgeLocalHealthStatus.SessionReady,
                "target-session-ready" => BridgeLocalHealthStatus.TargetSessionReady,
                _ => BridgeLocalHealthStatus.Unknown,
            };
        }
        else
        {
            status = BridgeLocalHealthStatus.Stale;
            statusCode = "stale";
        }

        return new BridgeLocalHealthSnapshot(
            status,
            statusCode,
            StateFilePresent: true,
            processRunning,
            fresh,
            heartbeatAge,
            restartRequiredAfterBuild,
            installedBridgeDllPath,
            state);
    }

    private static bool? TryCheckProcessRunning(int pid)
    {
        if (pid <= 0) return null;
        try
        {
            using Process process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Send a single catalogued command and parse the standard response envelope.</summary>
    public async Task<BridgeResponse> SendEnvelopeAsync(
        string operation,
        IReadOnlyDictionary<string, string>? values = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
        => BridgeResponse.FromJson(await SendAsync(operation, values, timeout, cancellationToken));

    /// <summary>Dispatch a single command file into <c>inbox/</c> and await its matching JSON response from <c>outbox/</c>.</summary>
    public async Task<JsonObject> SendAsync(string operation, IReadOnlyDictionary<string, string>? values = null,
        TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        TimeSpan bound = timeout ?? TimeSpan.FromSeconds(10);
        if (bound <= TimeSpan.Zero || bound > MaximumCommandTimeout) throw new ArgumentOutOfRangeException(nameof(timeout));
        var fields = PrepareCommandFields(operation, values);
        string id = fields["id"];
        string inbox = Path.Combine(Root, "inbox"), outbox = Path.Combine(Root, "outbox");
        Directory.CreateDirectory(inbox); Directory.CreateDirectory(outbox);
        string responsePath = Path.Combine(outbox, id + ".json");
        if (File.Exists(responsePath)) throw new InvalidOperationException("command id already has a response");
        string temporary = Path.Combine(inbox, id + ".cmd.tmp"), final = Path.Combine(inbox, id + ".cmd");
        if (File.Exists(final) || File.Exists(Path.Combine(Root, "processed", id + ".cmd"))) throw new InvalidOperationException("command id was already submitted");
        var wake = Channel.CreateUnbounded<bool>(new UnboundedChannelOptions { SingleReader = true });
        using var watcher = new FileSystemWatcher(outbox, id + ".json") { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite };
        FileSystemEventHandler changed = (_, _) => wake.Writer.TryWrite(true);
        RenamedEventHandler renamed = (_, _) => wake.Writer.TryWrite(true);
        ErrorEventHandler failed = (_, _) => wake.Writer.TryWrite(true); // Reinspect the expected path after a watcher overflow.
        watcher.Created += changed; watcher.Changed += changed; watcher.Renamed += renamed; watcher.Error += failed;
        watcher.EnableRaisingEvents = true;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(bound);
        cancellationToken.ThrowIfCancellationRequested();
        bool ownsTemporary = false;
        try {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous)) {
                ownsTemporary = true;
                byte[] bytes = new UTF8Encoding(false).GetBytes(string.Join("\n", fields.Select(pair => pair.Key + "=" + pair.Value)) + "\n");
                await output.WriteAsync(bytes, deadline.Token);
            }
            File.Move(temporary, final);
            ownsTemporary = false;
        }
        catch { if (ownsTemporary) File.Delete(temporary); throw; }
        try {
            while (true) {
                if (File.Exists(responsePath)) {
                    using var stream = new FileStream(responsePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    JsonObject response = (await JsonNode.ParseAsync(stream, cancellationToken: deadline.Token))?.AsObject()
                        ?? throw new InvalidDataException("empty bridge response");
                    if (response["id"]?.GetValue<string>() != id || response["ok"] is not JsonValue flag || !flag.TryGetValue<bool>(out _))
                        throw new InvalidDataException("bridge response identity or ok field is invalid");
                    return response;
                }
                using var pollWake = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
                pollWake.CancelAfter(ResponseFallbackPollCadence);
                try
                {
                    await wake.Reader.ReadAsync(pollWake.Token);
                }
                catch (OperationCanceledException) when (!deadline.Token.IsCancellationRequested)
                {
                    // Fallback periodic re-check in case FileSystemWatcher missed or coalesced an event.
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
            throw new TimeoutException($"Timed out waiting for bridge command {id} ({operation}). Acceptance is unknown; inspect its response before retrying.");
        }
        catch (OperationCanceledException error) {
            throw new OperationCanceledException($"Stopped waiting for command {id}; native acceptance is unknown and has not been rolled back.", error, cancellationToken);
        }
    }

    internal static void ValidateCommandFields(string operation, IReadOnlyDictionary<string, string>? values)
        => _ = PrepareCommandFields(operation, values);

    private static Dictionary<string, string> PrepareCommandFields(string operation, IReadOnlyDictionary<string, string>? values)
    {
        var fields = values == null ? new Dictionary<string, string>() : new Dictionary<string, string>(values);
        string id = fields.Remove("id", out string? supplied) ? supplied : Guid.NewGuid().ToString("N");
        if (string.IsNullOrWhiteSpace(id) || id.Contains("..") || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_' && c != '.'))
            throw new ArgumentException("command id must be a safe file name");
        if (fields.ContainsKey("op") || fields.ContainsKey("issuedUnixMs")) throw new ArgumentException("reserved transport field");
        fields.Add("id", id); fields.Add("op", operation ?? throw new ArgumentNullException(nameof(operation)));
        fields.Add("issuedUnixMs", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture));
        foreach (var pair in fields)
            if (string.IsNullOrWhiteSpace(pair.Key) || pair.Key.Contains('=') || pair.Key.IndexOfAny(['\r', '\n']) >= 0 || pair.Value == null || pair.Value.IndexOfAny(['\r', '\n']) >= 0)
                throw new ArgumentException("command fields must be single line; encode structured values as compact JSON");
        return fields;
    }

    /// <summary>Explicit ordered commands, one deadline, fail fast with all responses retained. This is not an atomic game action.</summary>
    public async Task<BridgeBatchResult> SendBatchAsync(IReadOnlyList<BridgeCommand> commands, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        if (commands.Count == 0) throw new ArgumentException("batch must be nonempty");
        if (timeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(timeout));
        var clock = Stopwatch.StartNew();
        var responses = new List<JsonObject>();
        foreach (var command in commands) {
            TimeSpan left = timeout - clock.Elapsed;
            if (left <= TimeSpan.Zero) return new(responses, false, "deadline-exceeded");
            try {
                JsonObject response = await SendAsync(command.Operation, command.Values, left, cancellationToken);
                responses.Add(response);
                if (response["ok"]!.GetValue<bool>() == false) return new(responses, false, "command-rejected");
            }
            catch (Exception error) when (error is TimeoutException || error is OperationCanceledException) {
                return new(responses, false, error.Message);
            }
        }
        return new(responses, true, null);
    }

    /// <summary>One deadline for dispatch and native completion. Cancellation never implies native action rollback.</summary>
    public async Task<JsonObject> SendAndWaitAsync(BridgeCommand command, string statusOperation, string tokenField,
        TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        var elapsed = Stopwatch.StartNew();
        JsonObject response = await SendAsync(command.Operation, command.Values, timeout, cancellationToken);
        string? token = response["data"]?[tokenField]?.GetValue<string>();
        while (response["ok"]!.GetValue<bool>() && response["data"]?["state"]?.GetValue<string>() == "pending") {
            if (string.IsNullOrWhiteSpace(token)) throw new InvalidDataException("pending operation has no stable operation token");
            TimeSpan left = timeout - elapsed.Elapsed;
            if (left <= OperationObservationCadence) throw new TimeoutException($"Native completion not observed for {token}; query {statusOperation} before retrying.");
            await Task.Delay(OperationObservationCadence, cancellationToken);
            left = timeout - elapsed.Elapsed;
            if (left <= TimeSpan.Zero) throw new TimeoutException($"Native completion not observed for {token}; query {statusOperation} before retrying.");
            response = await SendAsync(statusOperation, new Dictionary<string, string> { [tokenField] = token }, left, cancellationToken);
        }
        return response;
    }
}

/// <summary>Immutable descriptor for a single bridge operation and its string parameter map.</summary>
/// <param name="Operation">Bridge operation name (<c>op</c>).</param>
/// <param name="Values">Single-line string key/value parameters.</param>
public sealed record BridgeCommand(string Operation, IReadOnlyDictionary<string, string> Values);
/// <summary>Result of a sequential fail-fast batch dispatched via <see cref="AutomationBridgeClient.SendBatchAsync"/>.</summary>
/// <param name="Responses">Collected JSON responses up to completion or the first failure.</param>
/// <param name="TransportSequenceSucceeded">True when every command in the batch completed transport and returned <c>ok=true</c>.</param>
/// <param name="Error">Failure reason when <paramref name="TransportSequenceSucceeded"/> is false.</param>
public sealed record BridgeBatchResult(IReadOnlyList<JsonObject> Responses, bool TransportSequenceSucceeded, string? Error);
