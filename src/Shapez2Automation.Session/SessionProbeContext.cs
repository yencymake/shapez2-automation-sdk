using System.Globalization;

namespace Shapez2Automation;

/// <summary>
/// Standardized bootstrapper for external .NET session probes invoked via <c>AutomationSessionManager.RunProbe*</c> or CLI <c>session-run</c>.
/// Parses standard probe arguments, validates session PID and write authorization, computes the remaining deadline budget,
/// and opens a bound <see cref="AutomationSessionClient"/> + <see cref="Shapez2AutomationSdk"/>.
/// </summary>
public sealed class SessionProbeContext : IDisposable
{
    private readonly CancellationTokenSource budgetCts;
    private int disposed;

    private SessionProbeContext(
        string sessionRunDirectory,
        string bridgeRoot,
        string artifactsDirectory,
        int gameProcessId,
        bool allowWrite,
        DateTimeOffset observationDeadlineUtc,
        TimeSpan initialBudget,
        CancellationTokenSource budgetCts,
        SessionSnapshot snapshot,
        AutomationSessionClient client,
        Shapez2AutomationSdk sdk,
        IReadOnlyList<string> unrecognizedArgs)
    {
        SessionRunDirectory = sessionRunDirectory;
        BridgeRoot = bridgeRoot;
        ArtifactsDirectory = artifactsDirectory;
        GameProcessId = gameProcessId;
        AllowWrite = allowWrite;
        ObservationDeadlineUtc = observationDeadlineUtc;
        InitialBudget = initialBudget;
        this.budgetCts = budgetCts;
        Snapshot = snapshot;
        Client = client;
        Sdk = sdk;
        UnrecognizedArgs = unrecognizedArgs;
    }

    /// <summary>Full path to the prepared session run directory.</summary>
    public string SessionRunDirectory { get; }
    /// <summary>Full path to the bridge transport root directory.</summary>
    public string BridgeRoot { get; }
    /// <summary>Full path to the probe's designated artifacts output directory.</summary>
    public string ArtifactsDirectory { get; }
    /// <summary>Verified OS process ID of the running game instance bound to this session.</summary>
    public int GameProcessId { get; }
    /// <summary>Whether explicit write authorization (<c>--allow-write</c>) was granted to this probe.</summary>
    public bool AllowWrite { get; }
    /// <summary>UTC deadline at which the session's total observation budget expires.</summary>
    public DateTimeOffset ObservationDeadlineUtc { get; }
    /// <summary>Observation budget available at the moment the probe context was initialized.</summary>
    public TimeSpan InitialBudget { get; }
    /// <summary>Remaining observation time before <see cref="ObservationDeadlineUtc"/>.</summary>
    public TimeSpan RemainingBudget
    {
        get
        {
            TimeSpan left = ObservationDeadlineUtc - DateTimeOffset.UtcNow;
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }

    /// <summary>Cancellation token triggered when the observation budget expires.</summary>
    public CancellationToken CancellationToken => budgetCts.Token;
    /// <summary>Session manifest snapshot read from <c>session.json</c> during initialization.</summary>
    public SessionSnapshot Snapshot { get; }
    /// <summary>Journaled session client bound to <see cref="SessionRunDirectory"/>.</summary>
    public AutomationSessionClient Client { get; }
    /// <summary>High-level typed SDK facade backed by <see cref="Client"/>.</summary>
    public Shapez2AutomationSdk Sdk { get; }
    /// <summary>Command-line tokens ignored when <c>ignoreUnknownArgs</c> is enabled.</summary>
    public IReadOnlyList<string> UnrecognizedArgs { get; }

    /// <summary>
    /// Parse standard session probe CLI arguments (<c>--session-run-dir</c>, <c>--bridge-root</c>, <c>--game-pid</c>, <c>--artifacts-dir</c>, <c>--allow-write</c>),
    /// validate session ownership and observation budget, and open the probe client and typed SDK.
    /// </summary>
    public static SessionProbeContext FromArgs(
        string[] args,
        TimeSpan? fallbackBudget = null,
        bool requireAllowWrite = false,
        bool ignoreUnknownArgs = false)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (fallbackBudget is TimeSpan fb && fb <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(fallbackBudget), "Fallback budget must be positive.");

        string? runDir = null;
        string? bridgeRoot = null;
        string? artifactsDir = null;
        string? rawGamePid = null;
        bool allowWrite = false;
        var unknown = new List<string>();

        for (int i = 0; i < args.Length; i++)
        {
            string token = args[i];
            if (string.Equals(token, "--allow-write", StringComparison.Ordinal))
            {
                allowWrite = true;
                continue;
            }

            if (token is "--session-run-dir" or "--bridge-root" or "--game-pid" or "--artifacts-dir")
            {
                if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]))
                    throw new ArgumentException($"Probe option '{token}' requires a non-empty value.", nameof(args));
                string value = args[++i];
                switch (token)
                {
                    case "--session-run-dir": runDir = value; break;
                    case "--bridge-root": bridgeRoot = value; break;
                    case "--game-pid": rawGamePid = value; break;
                    case "--artifacts-dir": artifactsDir = value; break;
                }
                continue;
            }

            if (!ignoreUnknownArgs)
                throw new ArgumentException($"Unknown probe argument '{token}'.", nameof(args));
            unknown.Add(token);
        }

        if (string.IsNullOrWhiteSpace(runDir))
            throw new ArgumentException("Missing required probe option '--session-run-dir'.", nameof(args));
        if (string.IsNullOrWhiteSpace(bridgeRoot))
            throw new ArgumentException("Missing required probe option '--bridge-root'.", nameof(args));
        if (string.IsNullOrWhiteSpace(artifactsDir))
            throw new ArgumentException("Missing required probe option '--artifacts-dir'.", nameof(args));
        if (string.IsNullOrWhiteSpace(rawGamePid) ||
            !int.TryParse(rawGamePid, NumberStyles.None, CultureInfo.InvariantCulture, out int gamePid) ||
            gamePid <= 0)
        {
            throw new ArgumentException("Probe option '--game-pid' must be a positive integer.", nameof(args));
        }

        if (requireAllowWrite && !allowWrite)
            throw new InvalidOperationException("Session probe requires explicit --allow-write authority.");

        string fullRunDir = Path.GetFullPath(runDir);
        string fullBridgeRoot = Path.GetFullPath(bridgeRoot);
        string fullArtifactsDir = Path.GetFullPath(artifactsDir);

        SessionSnapshot snapshot = AutomationSessionManager.TryReadSnapshot(fullRunDir)
            ?? throw new FileNotFoundException("Prepared session manifest was not found.", Path.Combine(fullRunDir, "session.json"));

        if (snapshot.ProbeGamePid is int probeGamePid)
        {
            if (probeGamePid != gamePid)
                throw new InvalidOperationException($"Probe PID {gamePid} does not match recorded session probeGamePid {probeGamePid}.");
        }
        else if (snapshot.GameOwnerPid is int ownerPid && ownerPid != gamePid)
        {
            throw new InvalidOperationException($"Probe PID {gamePid} does not match recorded session gameOwnerPid {ownerPid}.");
        }

        DateTimeOffset deadlineUtc;
        TimeSpan initialBudget;
        if (snapshot.ProbeObservationDeadlineUtc is DateTimeOffset recordedDeadline)
        {
            deadlineUtc = recordedDeadline;
            initialBudget = deadlineUtc - DateTimeOffset.UtcNow;
            if (initialBudget <= TimeSpan.Zero)
                throw new TimeoutException("Session probe's original total observation budget has expired.");
        }
        else if (fallbackBudget is TimeSpan fallback)
        {
            initialBudget = fallback;
            deadlineUtc = DateTimeOffset.UtcNow + fallback;
        }
        else
        {
            throw new InvalidDataException("Session probe deadline 'probeObservationDeadlineUtc' is missing from session.json and no fallbackBudget was specified.");
        }

        var cts = new CancellationTokenSource(initialBudget);
        try
        {
            AutomationSessionClient client = AutomationSessionClient.Open(fullRunDir, fullBridgeRoot, initialBudget, allowWrite);
            Shapez2AutomationSdk sdk = client.AsSdk(initialBudget);
            return new SessionProbeContext(
                fullRunDir,
                fullBridgeRoot,
                fullArtifactsDir,
                gamePid,
                allowWrite,
                deadlineUtc,
                initialBudget,
                cts,
                snapshot,
                client,
                sdk,
                unknown);
        }
        catch
        {
            cts.Dispose();
            throw;
        }
    }

    /// <summary>Dispose the underlying observation budget cancellation source.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0)
            budgetCts.Dispose();
    }
}
