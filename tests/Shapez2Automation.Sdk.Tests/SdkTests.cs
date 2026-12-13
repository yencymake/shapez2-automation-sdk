// Fixtures mutate process-global environment variables and run blocking concurrency
// and child-process harnesses that can starve the ThreadPool on low-core CI VMs.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Shapez2Automation.Sdk.Tests;

internal static class TestRepoPaths
{
    internal static string FindRepoRoot()
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);
        while (current != null)
        {
            if (File.Exists(Path.Combine(current.FullName, "Shapez2AutomationSdk.Portable.sln")) &&
                Directory.Exists(Path.Combine(current.FullName, "src")) &&
                Directory.Exists(Path.Combine(current.FullName, "tools")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate shapez2-automation-sdk repository root from " + AppContext.BaseDirectory);
    }
}

public sealed class ClientSdkTests
{
    [Fact]
    public void ClientSdk_AllContractsAndTypedDomains_Pass()
    {
        Assert.Equal(0, ClientSdkFixtures.Verify(TestRepoPaths.FindRepoRoot()));
    }
}

public sealed class ModToggleAndBootPolicyTests
{
    [Fact]
    public void ModToggleAndModGatePolicy_Pass()
    {
        Assert.Equal(0, ModToggleFixtures.Verify(TestRepoPaths.FindRepoRoot()));
    }
}

public sealed class AtomicFilePublicationTests
{
    [Fact]
    public void AtomicFilePublication_ConcurrentReadsAndReplacement_Pass()
    {
        AtomicFilePublicationFixtures.Verify();
    }
}

public sealed class AutomationSessionTests
{
    [Fact]
    public void AutomationSession_PreparationScriptsProbesAndAudit_Pass()
    {
        Assert.Equal(0, AutomationSessionFixtures.Verify(TestRepoPaths.FindRepoRoot()));
    }

    [Fact]
    public void ProcessStartTimesMatch_EnforcesWindowsExactAndPosixTolerance()
    {
        DateTime baseline = new(2026, 12, 13, 8, 0, 0, DateTimeKind.Utc);
        string baselineText = baseline.ToString("O");

        Assert.True(AutomationSession.ProcessStartTimesMatchCore(baseline, baselineText, exactTickMatch: true));
        Assert.False(AutomationSession.ProcessStartTimesMatchCore(baseline.AddMilliseconds(1), baselineText, exactTickMatch: true));

        Assert.True(AutomationSession.ProcessStartTimesMatchCore(baseline, baselineText, exactTickMatch: false));
        Assert.True(AutomationSession.ProcessStartTimesMatchCore(baseline.AddMilliseconds(50), baselineText, exactTickMatch: false));
        Assert.True(AutomationSession.ProcessStartTimesMatchCore(baseline.AddMilliseconds(-1000), baselineText, exactTickMatch: false));
        Assert.False(AutomationSession.ProcessStartTimesMatchCore(baseline.AddMilliseconds(2000), baselineText, exactTickMatch: false));
        Assert.False(AutomationSession.ProcessStartTimesMatchCore(baseline, null, exactTickMatch: false));
        Assert.False(AutomationSession.ProcessStartTimesMatchCore(baseline, "not-a-timestamp", exactTickMatch: false));
    }
}

public sealed class CliEntrypointAndWorkflowTests
{
    [Fact]
    public void CliEntrypoint_HelpAndExitCodes_Pass()
    {
        Assert.Equal(0, EntrypointFixtures.Verify(TestRepoPaths.FindRepoRoot()));
    }

    [Fact]
    public void CliWorkflowResults_AndObserveIo_Pass()
    {
        Assert.Equal(0, WorkflowResultFixtures.Verify(TestRepoPaths.FindRepoRoot()));
    }

    [Fact]
    public void CliBuildingEditAndPortFlow_Pass()
    {
        BuildingEditCliFixtures.Verify(TestRepoPaths.FindRepoRoot());
    }

    [Fact]
    public void IslandBatchAuthorizationAndCleanup_Pass()
    {
        IslandBatchFixtures.Verify(TestRepoPaths.FindRepoRoot());
    }

    [Fact]
    public async Task CliStrictExitCode_HandlesNestedObjectStateAndStringStates()
    {
        string mockBridge = Path.Combine(Path.GetTempPath(), "spz2-cli-doctor-strict-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(mockBridge, "inbox"));
        Directory.CreateDirectory(Path.Combine(mockBridge, "outbox"));
        Directory.CreateDirectory(Path.Combine(mockBridge, "processed"));
        using CancellationTokenSource cts = new();
        Task pump = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                foreach (string cmdPath in Directory.GetFiles(Path.Combine(mockBridge, "inbox"), "*.cmd"))
                {
                    Dictionary<string, string> fields = new(StringComparer.Ordinal);
                    foreach (string line in File.ReadAllLines(cmdPath))
                    {
                        int sep = line.IndexOf('=');
                        if (sep > 0) fields[line[..sep]] = line[(sep + 1)..];
                    }

                    string id = fields.GetValueOrDefault("id", Path.GetFileNameWithoutExtension(cmdPath));
                    string op = fields.GetValueOrDefault("op", "");
                    System.Text.Json.Nodes.JsonObject data = op switch
                    {
                        "doctor" => new System.Text.Json.Nodes.JsonObject
                        {
                            ["phase"] = "target-session-ready",
                            ["state"] = new System.Text.Json.Nodes.JsonObject
                            {
                                ["bridge"] = "Shapez2AutomationBridge",
                                ["phase"] = "target-session-ready",
                            },
                        },
                        "island_operation_status" => new System.Text.Json.Nodes.JsonObject
                        {
                            ["status"] = fields.GetValueOrDefault("planToken", "") == "tok-pending" ? "pending" : "unknown",
                        },
                        _ => new System.Text.Json.Nodes.JsonObject(),
                    };
                    System.Text.Json.Nodes.JsonObject envelope = new()
                    {
                        ["protocolVersion"] = 1,
                        ["id"] = id,
                        ["op"] = op,
                        ["ok"] = true,
                        ["errorCode"] = string.Empty,
                        ["message"] = "ok",
                        ["data"] = data,
                    };
                    string tempOut = Path.Combine(mockBridge, "outbox", id + ".json.tmp");
                    string finalOut = Path.Combine(mockBridge, "outbox", id + ".json");
                    File.WriteAllText(tempOut, envelope.ToJsonString());
                    File.Move(tempOut, finalOut, overwrite: true);
                    File.Move(cmdPath, Path.Combine(mockBridge, "processed", id + ".cmd"), overwrite: true);
                }

                await Task.Delay(15, cts.Token);
            }
        });

        try
        {
            string repoRoot = TestRepoPaths.FindRepoRoot();
            int doctorExit = AutomationCliHost.Execute(["--root", mockBridge, "doctor", "--strict-exit-code"], repoRoot, out string doctorOut, out string doctorErr);
            Assert.Equal(0, doctorExit);
            Assert.Equal(string.Empty, doctorErr);
            Assert.Contains("\"ok\": true", doctorOut, StringComparison.Ordinal);

            int pendingExit = AutomationCliHost.Execute(
                ["--root", mockBridge, "island-operation-status", "--plan-token", "tok-pending", "--strict-exit-code"],
                repoRoot,
                out _,
                out _);
            Assert.Equal(4, pendingExit);

            int unknownExit = AutomationCliHost.Execute(
                ["--root", mockBridge, "island-operation-status", "--plan-token", "tok-unknown", "--strict-exit-code"],
                repoRoot,
                out _,
                out _);
            Assert.Equal(5, unknownExit);
        }
        finally
        {
            await cts.CancelAsync();
            try { await pump; } catch (OperationCanceledException) { }
            if (Directory.Exists(mockBridge)) Directory.Delete(mockBridge, recursive: true);
        }
    }
}

public sealed class BridgeContractPolicyTests
{
    [Fact]
    public void BuildingEditInputs_ValidationAndContracts_Pass()
    {
        BuildingEditInputFixtures.Verify();
    }

    [Fact]
    public void QueuedCommandCompletion_ObserverLeases_Pass()
    {
        QueuedCommandCompletionFixtures.Verify();
    }

    [Fact]
    public void RuntimeConditionComparison_AndTypedFailures_Pass()
    {
        Assert.Equal(0, RuntimeConditionFixtures.Verify());
    }

    [Fact]
    public void ViewportPositionPrecision_BoundaryChecks_Pass()
    {
        ViewportPrecisionFixtures.Verify();
    }
}

public sealed class ToolingProcessAndInstallTests
{
    [Fact]
    public void LoggedProcess_ExitStreamsAndPreservedOwner_Pass()
    {
        LoggedProcessFixtures.Verify(TestRepoPaths.FindRepoRoot());
    }

    [Fact]
    [Trait("Category", "GameDependent")]
    public void BridgeInstallation_CandidateAndFixtureRoundTrip_Pass()
    {
        Assert.Equal(0, BridgeInstallationFixtures.Verify(TestRepoPaths.FindRepoRoot()));
    }
}
