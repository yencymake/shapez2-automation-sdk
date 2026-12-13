namespace Shapez2Automation;

/// <summary>Managed automation session scope that closes or hands off the prepared session automatically on disposal.</summary>
public sealed class AutomationSessionScope : IAsyncDisposable
{
    private readonly TimeSpan closeTimeout;
    private int closed;
    private BridgeResponse? closeResponse;

    internal AutomationSessionScope(
        string runDirectory,
        string bridgeRoot,
        BridgeResponse prepareResponse,
        SessionCloseOptions closeOptions,
        TimeSpan closeTimeout)
    {
        RunDirectory = Path.GetFullPath(runDirectory);
        BridgeRoot = Path.GetFullPath(bridgeRoot);
        PrepareResponse = prepareResponse;
        CloseOptions = closeOptions;
        this.closeTimeout = closeTimeout > TimeSpan.Zero ? closeTimeout : TimeSpan.FromSeconds(60);
    }

    /// <summary>Full path to the prepared session run directory.</summary>
    public string RunDirectory { get; }
    /// <summary>Full path to the bridge transport root directory.</summary>
    public string BridgeRoot { get; }
    /// <summary>Initial <c>session-prepare</c> response envelope.</summary>
    public BridgeResponse PrepareResponse { get; }
    /// <summary>Default close options applied when disposing or closing without overrides.</summary>
    public SessionCloseOptions CloseOptions { get; }
    /// <summary>Whether the session has already been closed.</summary>
    public bool IsClosed => Volatile.Read(ref closed) != 0;

    /// <summary>Open a journaled <see cref="AutomationSessionClient"/> bound to this prepared session.</summary>
    public AutomationSessionClient OpenClient(TimeSpan observationBudget, bool allowWrite = false)
        => AutomationSessionManager.OpenClient(RunDirectory, BridgeRoot, observationBudget, allowWrite);

    /// <summary>Read the current <c>session.json</c> manifest without sending a bridge command.</summary>
    public SessionSnapshot? TryReadSnapshot()
        => AutomationSessionManager.TryReadSnapshot(RunDirectory);

    /// <summary>Query live session status and bridge readiness.</summary>
    public Task<BridgeResponse> GetStatusAsync(TimeSpan? timeout = null, CancellationToken ct = default)
        => AutomationSessionManager.GetStatusAsync(RunDirectory, BridgeRoot, timeout, ct);

    /// <summary>Query live session status and map <c>session.json</c> into a typed <see cref="SessionSnapshot"/>.</summary>
    public Task<BridgeResponse<SessionSnapshot>> GetStatusTypedAsync(TimeSpan? timeout = null, CancellationToken ct = default)
        => AutomationSessionManager.GetStatusTypedAsync(RunDirectory, BridgeRoot, timeout, ct);

    /// <summary>Run a read-only resource and process cleanliness audit on this session.</summary>
    public Task<BridgeResponse> AuditAsync(CancellationToken ct = default)
        => AutomationSessionManager.AuditAsync(RunDirectory, BridgeRoot, ct);

    /// <summary>Explicitly close or hand off the session before scope disposal.</summary>
    public async Task<BridgeResponse> CloseAsync(SessionCloseOptions? overrideOptions = null, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref closed, 1) != 0)
        {
            if (closeResponse != null) return closeResponse;
            throw new ObjectDisposedException(nameof(AutomationSessionScope));
        }

        try
        {
            BridgeResponse response = await AutomationSessionManager.CloseAsync(
                RunDirectory,
                BridgeRoot,
                overrideOptions ?? CloseOptions,
                timeout ?? closeTimeout,
                ct).ConfigureAwait(false);
            closeResponse = response;
            return response;
        }
        catch
        {
            Volatile.Write(ref closed, 0);
            throw;
        }
    }

    /// <summary>Close or hand off the session according to <see cref="CloseOptions"/> if not already closed.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref closed, 1) != 0) return;
        closeResponse = await AutomationSessionManager.CloseAsync(
            RunDirectory,
            BridgeRoot,
            CloseOptions,
            closeTimeout,
            CancellationToken.None).ConfigureAwait(false);
    }
}
