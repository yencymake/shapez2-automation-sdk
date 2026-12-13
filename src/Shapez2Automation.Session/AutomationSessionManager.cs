using System.Text.Json.Nodes;

namespace Shapez2Automation;

/// <summary>
/// Options for preparing an automation session (attach to a ready game or launch via canonical Runner).
/// <c>GameArgs</c> are forwarded verbatim to the launched game (launch only) and recorded in <c>session.json</c>; the SDK does not interpret them.
/// </summary>
public sealed record SessionPrepareOptions(
    bool Launch = false,
    bool AllowWrite = false,
    string? LaunchMode = null,
    int LaunchTimeoutSeconds = 420,
    IReadOnlyList<string>? GameArgs = null,
    bool SkipMainMenu = false);

/// <summary>Options for executing a declarative workflow script inside a prepared session.</summary>
public sealed record SessionScriptOptions(
    string ScriptPath,
    bool AllowWrite = false);

/// <summary>Options for executing a prebuilt .NET probe assembly inside a prepared session.</summary>
public sealed record SessionProbeOptions(
    string ProbeDllPath,
    bool AllowWrite = false);

/// <summary>Options for closing or handing off a prepared session.</summary>
public sealed record SessionCloseOptions(
    bool AllowWrite = false,
    bool Handoff = false);

/// <summary>
/// First-class .NET SDK facade for managing Shapez 2 automation session lifecycles
/// (prepare, status, audit, script/probe execution, close, managed scopes, and opening a typed <see cref="AutomationSessionClient"/>).
/// </summary>
public static class AutomationSessionManager
{
    /// <summary>Prepare an automation session by attaching to a ready game or launching via the canonical Runner.</summary>
    public static BridgeResponse Prepare(
        string runDirectory,
        string bridgeRoot,
        SessionPrepareOptions? options = null,
        TimeSpan? timeout = null,
        string? repoRoot = null)
    {
        var transport = new WorkflowTransport(bridgeRoot, timeout ?? TimeSpan.FromSeconds(60));
        return BridgeResponse.FromJson(AutomationSession.PrepareSession(
            runDirectory,
            options ?? new SessionPrepareOptions(),
            transport,
            Shapez2AutomationPaths.ResolveSdkRepoRoot(repoRoot)));
    }

    /// <summary>Asynchronously prepare an automation session using explicit or default bridge paths.</summary>
    public static Task<BridgeResponse> PrepareAsync(
        string runDirectory,
        string? bridgeRoot = null,
        SessionPrepareOptions? options = null,
        TimeSpan? timeout = null,
        string? repoRoot = null,
        CancellationToken cancellationToken = default)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            string resolvedRoot = Shapez2AutomationPaths.ResolveDefaultBridgeRoot(bridgeRoot);
            return Prepare(runDirectory, resolvedRoot, options, timeout, repoRoot);
        }, cancellationToken);

    /// <summary>Prepare an automation session wrapped in an <see cref="IAsyncDisposable"/> <see cref="AutomationSessionScope"/>.</summary>
    public static async Task<AutomationSessionScope> PrepareScopeAsync(
        string runDirectory,
        string? bridgeRoot = null,
        SessionPrepareOptions? options = null,
        SessionCloseOptions? closeOptions = null,
        TimeSpan? timeout = null,
        TimeSpan? closeTimeout = null,
        string? repoRoot = null,
        CancellationToken cancellationToken = default)
    {
        string resolvedRoot = Shapez2AutomationPaths.ResolveDefaultBridgeRoot(bridgeRoot);
        SessionPrepareOptions prepareOpts = options ?? new SessionPrepareOptions();
        BridgeResponse prepared = (await PrepareAsync(runDirectory, resolvedRoot, prepareOpts, timeout, repoRoot, cancellationToken).ConfigureAwait(false)).EnsureSuccess();
        SessionCloseOptions effectiveClose = closeOptions ?? new SessionCloseOptions(AllowWrite: true, Handoff: !prepareOpts.Launch);
        return new AutomationSessionScope(runDirectory, resolvedRoot, prepared, effectiveClose, closeTimeout ?? TimeSpan.FromSeconds(60));
    }

    /// <summary>Query the current status and bridge health of a prepared session.</summary>
    public static BridgeResponse GetStatus(string runDirectory, string bridgeRoot, TimeSpan? timeout = null)
    {
        var transport = new WorkflowTransport(bridgeRoot, timeout ?? TimeSpan.FromSeconds(30));
        return BridgeResponse.FromJson(AutomationSession.StatusSession(runDirectory, transport));
    }

    /// <summary>Query the current status of a prepared session and parse <c>session.json</c> into a <see cref="SessionSnapshot"/>.</summary>
    public static BridgeResponse<SessionSnapshot> GetStatusTyped(string runDirectory, string bridgeRoot, TimeSpan? timeout = null)
        => GetStatus(runDirectory, bridgeRoot, timeout).Map(SessionSnapshot.FromJson);

    /// <summary>Asynchronously query the current status of a prepared session.</summary>
    public static Task<BridgeResponse> GetStatusAsync(
        string runDirectory,
        string? bridgeRoot = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return GetStatus(runDirectory, Shapez2AutomationPaths.ResolveDefaultBridgeRoot(bridgeRoot), timeout);
        }, cancellationToken);

    /// <summary>Asynchronously query the current status of a prepared session as a typed <see cref="SessionSnapshot"/>.</summary>
    public static async Task<BridgeResponse<SessionSnapshot>> GetStatusTypedAsync(
        string runDirectory,
        string? bridgeRoot = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
        => (await GetStatusAsync(runDirectory, bridgeRoot, timeout, cancellationToken).ConfigureAwait(false))
            .Map(SessionSnapshot.FromJson);

    /// <summary>Read the local <c>session.json</c> manifest without sending a bridge command, or return null when absent.</summary>
    public static SessionSnapshot? TryReadSnapshot(string runDirectory)
    {
        if (string.IsNullOrWhiteSpace(runDirectory))
            throw new ArgumentException("Session run directory is required.", nameof(runDirectory));

        string manifestPath = Path.Combine(Path.GetFullPath(runDirectory), "session.json");
        if (!File.Exists(manifestPath)) return null;

        using FileStream stream = AtomicFilePublication.OpenReadShared(manifestPath);
        JsonObject? parsed = JsonNode.Parse(stream)?.AsObject();
        return parsed == null ? null : SessionSnapshot.FromJson(parsed);
    }

    /// <summary>Audit a prepared session's recorded resources, restorations, and game owner cleanliness.</summary>
    public static BridgeResponse Audit(string runDirectory, string bridgeRoot)
    {
        var transport = new WorkflowTransport(bridgeRoot, TimeSpan.FromSeconds(10));
        return BridgeResponse.FromJson(AutomationSession.AuditSession(runDirectory, transport));
    }

    /// <summary>Asynchronously audit a prepared session's recorded resources, restorations, and game owner cleanliness.</summary>
    public static Task<BridgeResponse> AuditAsync(
        string runDirectory,
        string? bridgeRoot = null,
        CancellationToken cancellationToken = default)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Audit(runDirectory, Shapez2AutomationPaths.ResolveDefaultBridgeRoot(bridgeRoot));
        }, cancellationToken);

    /// <summary>Execute a declarative workflow script inside a prepared session.</summary>
    public static BridgeResponse RunScript(
        string runDirectory,
        string bridgeRoot,
        SessionScriptOptions options,
        TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        var transport = new WorkflowTransport(bridgeRoot, timeout ?? TimeSpan.FromSeconds(120));
        return BridgeResponse.FromJson(AutomationSession.RunScriptSession(runDirectory, options, transport));
    }

    /// <summary>Asynchronously execute a declarative workflow script inside a prepared session.</summary>
    public static Task<BridgeResponse> RunScriptAsync(
        string runDirectory,
        SessionScriptOptions options,
        string? bridgeRoot = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return RunScript(runDirectory, Shapez2AutomationPaths.ResolveDefaultBridgeRoot(bridgeRoot), options, timeout);
        }, cancellationToken);

    /// <summary>Execute an external prebuilt .NET probe assembly inside a prepared session.</summary>
    public static BridgeResponse RunProbe(
        string runDirectory,
        string bridgeRoot,
        SessionProbeOptions options,
        TimeSpan? timeout = null,
        string? repoRoot = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        var transport = new WorkflowTransport(bridgeRoot, timeout ?? TimeSpan.FromSeconds(120));
        return BridgeResponse.FromJson(AutomationSession.RunProbeSession(
            runDirectory,
            options,
            transport,
            Shapez2AutomationPaths.ResolveSdkRepoRoot(repoRoot)));
    }

    /// <summary>Asynchronously execute an external prebuilt .NET probe assembly inside a prepared session.</summary>
    public static Task<BridgeResponse> RunProbeAsync(
        string runDirectory,
        SessionProbeOptions options,
        string? bridgeRoot = null,
        TimeSpan? timeout = null,
        string? repoRoot = null,
        CancellationToken cancellationToken = default)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return RunProbe(runDirectory, Shapez2AutomationPaths.ResolveDefaultBridgeRoot(bridgeRoot), options, timeout, repoRoot);
        }, cancellationToken);

    /// <summary>Close or hand off a prepared session, cleaning up journaled resources and owned processes.</summary>
    public static BridgeResponse Close(
        string runDirectory,
        string bridgeRoot,
        SessionCloseOptions? options = null,
        TimeSpan? timeout = null)
    {
        var transport = new WorkflowTransport(bridgeRoot, timeout ?? TimeSpan.FromSeconds(60));
        return BridgeResponse.FromJson(AutomationSession.CloseSession(
            runDirectory,
            options ?? new SessionCloseOptions(),
            transport));
    }

    /// <summary>Asynchronously close or hand off a prepared session.</summary>
    public static Task<BridgeResponse> CloseAsync(
        string runDirectory,
        string? bridgeRoot = null,
        SessionCloseOptions? options = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Close(runDirectory, Shapez2AutomationPaths.ResolveDefaultBridgeRoot(bridgeRoot), options, timeout);
        }, cancellationToken);

    /// <summary>Open a journaled <see cref="AutomationSessionClient"/> bound to an explicit <paramref name="bridgeRoot"/>.</summary>
    public static AutomationSessionClient OpenClient(
        string runDirectory,
        string bridgeRoot,
        TimeSpan observationBudget,
        bool allowWrite = false)
        => AutomationSessionClient.Open(runDirectory, bridgeRoot, observationBudget, allowWrite);

    /// <summary>Open a journaled <see cref="AutomationSessionClient"/> using the resolved default or explicit <paramref name="bridgeRoot"/>.</summary>
    public static AutomationSessionClient OpenClient(
        string runDirectory,
        TimeSpan observationBudget,
        bool allowWrite = false,
        string? bridgeRoot = null)
        => AutomationSessionClient.Open(runDirectory, Shapez2AutomationPaths.ResolveDefaultBridgeRoot(bridgeRoot), observationBudget, allowWrite);
}
