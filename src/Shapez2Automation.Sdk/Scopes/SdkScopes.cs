namespace Shapez2Automation;

/// <summary>Managed graphics-settings scope that restores the captured snapshot token automatically on disposal.</summary>
public sealed class GraphicsSettingsScope : IAsyncDisposable
{
    private readonly Shapez2AutomationSdk sdk;
    private readonly TimeSpan releaseTimeout;
    private int restored;
    private BridgeResponse? restoreResponse;

    internal GraphicsSettingsScope(
        Shapez2AutomationSdk sdk,
        string snapshotToken,
        GraphicsSettingsSnapshot initialSnapshot,
        BridgeResponse? initialApplyResponse,
        TimeSpan releaseTimeout)
    {
        this.sdk = sdk;
        SnapshotToken = snapshotToken;
        InitialSnapshot = initialSnapshot;
        InitialApplyResponse = initialApplyResponse;
        this.releaseTimeout = releaseTimeout > TimeSpan.Zero ? releaseTimeout : TimeSpan.FromSeconds(10);
    }

    /// <summary>Restore token captured when entering the graphics settings scope.</summary>
    public string SnapshotToken { get; }
    /// <summary>Initial native graphics settings snapshot captured when entering the scope.</summary>
    public GraphicsSettingsSnapshot InitialSnapshot { get; }
    /// <summary>Optional initial preset application response (for example, from <c>EnterMinimalScopeAsync</c>).</summary>
    public BridgeResponse? InitialApplyResponse { get; }
    /// <summary>Whether the captured graphics settings have already been restored.</summary>
    public bool IsRestored => Volatile.Read(ref restored) != 0;

    /// <summary>Set one whitelisted native quality option while inside the managed scope.</summary>
    public Task<BridgeResponse> SetOptionAsync(string optionId, string value, TimeSpan? timeout = null, CancellationToken ct = default)
        => sdk.Graphics.SetOptionAsync(SnapshotToken, optionId, value, timeout, ct);

    /// <summary>Explicitly restore the captured graphics settings snapshot before scope disposal.</summary>
    public async Task<BridgeResponse> RestoreAsync(TimeSpan? timeout = null, CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref restored, 1) != 0)
        {
            if (restoreResponse != null) return restoreResponse;
            throw new ObjectDisposedException(nameof(GraphicsSettingsScope));
        }

        try
        {
            BridgeResponse response = await sdk.Graphics.RestoreAsync(SnapshotToken, timeout ?? releaseTimeout, ct).ConfigureAwait(false);
            restoreResponse = response;
            return response;
        }
        catch
        {
            Volatile.Write(ref restored, 0);
            throw;
        }
    }

    /// <summary>Restore the captured graphics settings snapshot if not already restored.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref restored, 1) != 0) return;
        restoreResponse = await sdk.Graphics.RestoreAsync(SnapshotToken, releaseTimeout, CancellationToken.None).ConfigureAwait(false);
    }
}

/// <summary>Managed passive port-flow observer scope that stops the lease automatically on disposal.</summary>
public sealed class PortFlowObservationScope : IAsyncDisposable
{
    private readonly Shapez2AutomationSdk sdk;
    private readonly TimeSpan releaseTimeout;
    private int stopped;
    private BridgeResponse? stopResponse;

    internal PortFlowObservationScope(
        Shapez2AutomationSdk sdk,
        string token,
        BridgeResponse startResponse,
        TimeSpan releaseTimeout)
    {
        this.sdk = sdk;
        Token = token;
        StartResponse = startResponse;
        this.releaseTimeout = releaseTimeout > TimeSpan.Zero ? releaseTimeout : TimeSpan.FromSeconds(10);
    }

    /// <summary>Active observation lease token issued by <c>port_flow_observation</c>.</summary>
    public string Token { get; }
    /// <summary>Initial bridge response from starting the observer.</summary>
    public BridgeResponse StartResponse { get; }
    /// <summary>Whether the observer lease has already been stopped.</summary>
    public bool IsStopped => Volatile.Read(ref stopped) != 0;

    /// <summary>Query current status and accumulated counts for this observer lease.</summary>
    public Task<BridgeResponse> StatusAsync(TimeSpan? timeout = null, CancellationToken ct = default)
        => sdk.Diagnostics.PortFlowObservationAsync("status", Token, timeout: timeout, ct: ct);

    /// <summary>Take a boundary <c>port_flow_snapshot</c> for <paramref name="islandId"/> during observation.</summary>
    public Task<BridgeResponse> SnapshotAsync(long islandId, bool includeInternalFluidPorts = false, TimeSpan? timeout = null, CancellationToken ct = default)
        => sdk.Diagnostics.PortFlowSnapshotAsync(islandId, includeInternalFluidPorts, timeout, ct);

    /// <summary>Explicitly stop the passive port-flow observer lease before scope disposal.</summary>
    public async Task<BridgeResponse> StopAsync(TimeSpan? timeout = null, CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref stopped, 1) != 0)
        {
            if (stopResponse != null) return stopResponse;
            throw new ObjectDisposedException(nameof(PortFlowObservationScope));
        }

        try
        {
            BridgeResponse response = await sdk.Diagnostics.PortFlowObservationAsync("stop", Token, timeout: timeout ?? releaseTimeout, ct: ct).ConfigureAwait(false);
            stopResponse = response;
            return response;
        }
        catch
        {
            Volatile.Write(ref stopped, 0);
            throw;
        }
    }

    /// <summary>Stop the passive port-flow observer lease if not already stopped.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref stopped, 1) != 0) return;
        stopResponse = await sdk.Diagnostics.PortFlowObservationAsync("stop", Token, timeout: releaseTimeout, ct: CancellationToken.None).ConfigureAwait(false);
    }
}

/// <summary>Managed native placement event observer scope that detaches callbacks automatically on disposal.</summary>
public sealed class PlacementObservationScope : IAsyncDisposable
{
    private readonly Shapez2AutomationSdk sdk;
    private readonly TimeSpan releaseTimeout;
    private int stopped;
    private BridgeResponse? stopResponse;

    internal PlacementObservationScope(
        Shapez2AutomationSdk sdk,
        BridgeResponse startResponse,
        TimeSpan releaseTimeout)
    {
        this.sdk = sdk;
        StartResponse = startResponse;
        this.releaseTimeout = releaseTimeout > TimeSpan.Zero ? releaseTimeout : TimeSpan.FromSeconds(10);
    }

    /// <summary>Initial bridge response from starting placement event observation.</summary>
    public BridgeResponse StartResponse { get; }
    /// <summary>Whether placement observation has already been stopped.</summary>
    public bool IsStopped => Volatile.Read(ref stopped) != 0;

    /// <summary>Read currently buffered native placement observer events.</summary>
    public Task<BridgeResponse> ReadAsync(TimeSpan? timeout = null, CancellationToken ct = default)
        => sdk.Diagnostics.PlacementObservationReadAsync(timeout, ct);

    /// <summary>Explicitly stop placement observation and detach callbacks before disposal.</summary>
    public async Task<BridgeResponse> StopAsync(TimeSpan? timeout = null, CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref stopped, 1) != 0)
        {
            if (stopResponse != null) return stopResponse;
            throw new ObjectDisposedException(nameof(PlacementObservationScope));
        }

        try
        {
            BridgeResponse response = await sdk.Diagnostics.PlacementObservationStopAsync(timeout ?? releaseTimeout, ct).ConfigureAwait(false);
            stopResponse = response;
            return response;
        }
        catch
        {
            Volatile.Write(ref stopped, 0);
            throw;
        }
    }

    /// <summary>Detach placement event observer callbacks if not already stopped.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref stopped, 1) != 0) return;
        stopResponse = await sdk.Diagnostics.PlacementObservationStopAsync(releaseTimeout, CancellationToken.None).ConfigureAwait(false);
    }
}

/// <summary>Managed blueprint placement preview scope that calls <c>stop_blueprint</c> automatically on disposal.</summary>
public sealed class BlueprintPreviewScope : IAsyncDisposable
{
    private readonly Shapez2AutomationSdk sdk;
    private readonly TimeSpan releaseTimeout;
    private int stopped;
    private BridgeResponse? stopResponse;

    internal BlueprintPreviewScope(
        Shapez2AutomationSdk sdk,
        BridgeResponse startResponse,
        TimeSpan releaseTimeout)
    {
        this.sdk = sdk;
        StartResponse = startResponse;
        this.releaseTimeout = releaseTimeout > TimeSpan.Zero ? releaseTimeout : TimeSpan.FromSeconds(10);
    }

    /// <summary>Initial bridge response from starting the blueprint preview.</summary>
    public BridgeResponse StartResponse { get; }
    /// <summary>Whether the blueprint preview has already been stopped.</summary>
    public bool IsStopped => Volatile.Read(ref stopped) != 0;

    /// <summary>Confirm placement of the active blueprint preview at <paramref name="coordinate"/> and <paramref name="rotation"/>.</summary>
    public Task<BridgeResponse> ConfirmAtCoordinateAsync(ChunkCoordinate coordinate, int rotation = 0, TimeSpan? timeout = null, CancellationToken ct = default)
        => sdk.Blueprints.ConfirmPlacementAtCoordinateAsync(coordinate, rotation, timeout, ct);

    /// <summary>Explicitly stop the active blueprint preview before scope disposal.</summary>
    public async Task<BridgeResponse> StopAsync(TimeSpan? timeout = null, CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref stopped, 1) != 0)
        {
            if (stopResponse != null) return stopResponse;
            throw new ObjectDisposedException(nameof(BlueprintPreviewScope));
        }

        try
        {
            BridgeResponse response = await sdk.Blueprints.StopPreviewAsync(timeout ?? releaseTimeout, ct).ConfigureAwait(false);
            stopResponse = response;
            return response;
        }
        catch
        {
            Volatile.Write(ref stopped, 0);
            throw;
        }
    }

    /// <summary>Stop the active blueprint preview if not already stopped.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref stopped, 1) != 0) return;
        stopResponse = await sdk.Blueprints.StopPreviewAsync(releaseTimeout, CancellationToken.None).ConfigureAwait(false);
    }
}
