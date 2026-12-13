using System.Diagnostics;
using System.Xml.Linq;
using Newtonsoft.Json.Linq;

// Small adapter around the supported public session workflow. The outer live
// scope still owns DLL/profile/save preservation; this does not launch Unity itself.
internal static class FollowupSessionAcceptance
{
    private const int ActionBudgetSeconds = 5; // Handshake only, deliberately below measured cold launch time.
    private const int LaunchBudgetSeconds = 420; // Public session default; never extended by repeated status reads.
    private const int ProbeBudgetSeconds = 180; // Two bounded functional probes; no performance matrix.

    internal static void Preflight(string repo, string output, string candidate, string externalProbeProject)
    {
        repo = Path.GetFullPath(repo); output = Path.GetFullPath(output); candidate = Path.GetFullPath(candidate);
        string cli = Shapez2Automation.Shapez2AutomationPaths.ResolveBuiltAssembly(Path.Combine(repo, "src", "Shapez2Automation.Cli"), "shapez2-automation.dll");
        string acceptance = Shapez2Automation.Shapez2AutomationPaths.ResolveBuiltAssembly(Path.Combine(repo, "tools", "Shapez2BuildingAcceptance"), "Shapez2BuildingAcceptance.dll");
        if (!File.Exists(candidate)) throw new FileNotFoundException("production bridge candidate is required", candidate);
        BridgeArtifactProfile.RequireProduction(candidate);
        if (!File.Exists(cli) || !File.Exists(acceptance) || !File.Exists(Path.ChangeExtension(cli, ".runtimeconfig.json")) || !File.Exists(Path.ChangeExtension(acceptance, ".runtimeconfig.json")))
            throw new FileNotFoundException("prebuilt public CLI and SDK acceptance probe DLL/runtimeconfig are required before launch");
        string tooling = Shapez2Automation.Shapez2AutomationPaths.ResolveBuiltAssembly(Path.Combine(repo, "tools", "Shapez2AutomationTooling"), "shapez2-automation-tooling.dll");
        if (!File.Exists(tooling)) throw new FileNotFoundException("canonical prebuilt Tooling collector is required before launch", tooling);
        SuggestionLiveChecks.Preflight(output);
        _ = SuggestionLiveChecks.CliLogPath(output, "session-prepare", new[] { "session-prepare", "--run-dir", Path.Combine(output, "public-session") });
        _ = SuggestionLiveChecks.CliLogPath(output, "session-close", new[] { "session-close", "--run-dir", Path.Combine(output, "public-session") });
        if (externalProbeProject == null) return;
        string project = Path.GetFullPath(externalProbeProject);
        if (!File.Exists(project) || !string.Equals(Path.GetExtension(project), ".csproj", StringComparison.OrdinalIgnoreCase))
            throw new FileNotFoundException("exact external feature probe project is required", project);
        XDocument document = XDocument.Load(project);
        string targetFramework = document.Descendants().FirstOrDefault(element => element.Name.LocalName == "TargetFramework")?.Value;
        string assemblyName = document.Descendants().FirstOrDefault(element => element.Name.LocalName == "AssemblyName")?.Value;
        if (string.IsNullOrWhiteSpace(assemblyName)) assemblyName = Path.GetFileNameWithoutExtension(project);
        string binDir = Path.Combine(Path.GetDirectoryName(project)!, "bin");
        string[] outputs = !string.IsNullOrWhiteSpace(targetFramework)
            ? new[]
            {
                Path.Combine(binDir, "Release", targetFramework, assemblyName + ".dll"),
                Path.Combine(binDir, "Debug", targetFramework, assemblyName + ".dll"),
            }
            : Directory.Exists(binDir) ? Directory.GetFiles(binDir, assemblyName + ".dll", SearchOption.AllDirectories).Where(path => !path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)).ToArray()
            : Array.Empty<string>();
        if (!outputs.Any(path => File.Exists(path) && File.Exists(Path.ChangeExtension(path, ".runtimeconfig.json"))))
            throw new FileNotFoundException("external probe assembly and runtime config must be built before launch", project);
    }

    internal static int Run(string repo, string output, string externalProbeProject)
    {
        JObject outerManifest = JObject.Parse(File.ReadAllText(Path.Combine(output, "run-manifest.json")));
        string candidate = outerManifest["candidate"]?.Value<string>() ?? throw new InvalidDataException("outer live scope did not record the exact bridge candidate");
        Preflight(repo, output, candidate, externalProbeProject);
        string cli = Shapez2Automation.Shapez2AutomationPaths.ResolveBuiltAssembly(Path.Combine(repo, "src", "Shapez2Automation.Cli"), "shapez2-automation.dll");
        string session = Path.Combine(output, "public-session");
        string root = Path.Combine(Environment.GetEnvironmentVariable("SPZ2_PERSISTENT") ?? throw new InvalidOperationException("persistent root required"), "Shapez2AutomationBridge");
        string proofPath = Path.Combine(output, "session-launch-proof.json");
        var proof = new JObject { ["passed"] = false, ["launchBudgetRegressionPassed"] = false, ["actionBudgetSeconds"] = ActionBudgetSeconds,
            ["launchBudgetSeconds"] = LaunchBudgetSeconds, ["saveRequested"] = false, ["entry"] = "public CLI session-prepare --launch" };
        void Save() => File.WriteAllText(proofPath, proof.ToString());
        bool preserveOwners = false;
        int result = 1;
        Save();
        try {
            var watch = Stopwatch.StartNew();
            string prepareLog = Path.Combine(output, "session-prepare.stdout.json");
            var prepareArgs = new List<string> { cli, "--root", root, "--timeout", ActionBudgetSeconds.ToString(),
                "--strict-exit-code", "session-prepare", "--run-dir", session, "--launch", "--launch-timeout", LaunchBudgetSeconds.ToString(), "--allow-write" };
            string requestedLaunchMode = Environment.GetEnvironmentVariable("SPZ2_LAUNCH_MODE");
            if (!string.IsNullOrWhiteSpace(requestedLaunchMode)) { prepareArgs.Add("--launch-mode"); prepareArgs.Add(requestedLaunchMode.Trim()); }
            result = LoggedProcess.Run(repo, prepareLog, LaunchBudgetSeconds + 20, "dotnet", prepareArgs, preserveOnTimeout: true);
            proof["prepareExit"] = result; proof["prepareElapsedSeconds"] = watch.Elapsed.TotalSeconds; Save();
            if (result == 124 || HasUnfinishedLaunchOwner(session)) { preserveOwners = true; throw new InvalidOperationException("public prepare deadline or launch-pending manifest retains its tracked owners; inspect session and process manifests"); }
            if (result != 0) throw new InvalidOperationException("public prepare rejected; inspect " + prepareLog);
            JObject prepared = JObject.Parse(File.ReadAllText(prepareLog));
            if ((bool?)prepared["ok"] != true || (string)prepared["data"]?["state"] != "ready") throw new InvalidOperationException("public prepare did not return ready");
            if (watch.Elapsed.TotalSeconds <= ActionBudgetSeconds) throw new InvalidOperationException("launch did not exceed the action budget; regression is inconclusive");
            proof["launchBudgetRegressionPassed"] = true;
            JObject manifest = JObject.Parse(File.ReadAllText(Path.Combine(session, "session.json")));
            int gamePid = (int)manifest["gameOwnerPid"];
            proof["gameOwnerPid"] = gamePid; proof["startupExceededActionBudget"] = true; Save();
            string acceptance = Shapez2Automation.Shapez2AutomationPaths.ResolveBuiltAssembly(Path.Combine(repo, "tools", "Shapez2BuildingAcceptance"), "Shapez2BuildingAcceptance.dll");
            var probeWatch = Stopwatch.StartNew();
            result = LoggedProcess.Run(repo, Path.Combine(output, "followup-probe.log"), ProbeBudgetSeconds, "dotnet", new[] {
                acceptance, "followup-probe", "--game-pid", gamePid.ToString(), "--bridge-root", root, "--artifacts-dir", output }, preserveOnTimeout: true);
            if (result == 124) { preserveOwners = true; throw new InvalidOperationException("followup probe deadline retains its owner; inspect process manifest"); }
            if (result != 0) throw new InvalidOperationException("followup live probe failed");
            if (externalProbeProject != null) {
                externalProbeProject = Path.GetFullPath(externalProbeProject);
                result = LoggedProcess.Run(Path.GetDirectoryName(externalProbeProject), Path.Combine(output, "external-feature-probe.log"), ProbeBudgetSeconds,
                    "dotnet", new[] { "run", "--no-build", "--project", externalProbeProject, "--", "--game-pid", gamePid.ToString(), "--bridge-root", root, "--artifacts-dir", output }, preserveOnTimeout: true);
                if (result == 124) { preserveOwners = true; throw new InvalidOperationException("external feature probe deadline retains its owner; inspect process manifest"); }
                if (result != 0) throw new InvalidOperationException("external feature-owned service probe failed");
            }
            int remainingProbeSeconds = ProbeBudgetSeconds - (int)Math.Ceiling(probeWatch.Elapsed.TotalSeconds);
            if (remainingProbeSeconds <= 0) { preserveOwners = true; throw new TimeoutException("combined generic live probes exhausted the declared probe phase; session owner retained"); }
            string sdkLog = Path.Combine(output, "session-client-live-cli.stdout.json");
            result = LoggedProcess.Run(repo, sdkLog, remainingProbeSeconds + 20, "dotnet", new[] { cli, "--root", root, "--timeout", remainingProbeSeconds.ToString(),
                "--strict-exit-code", "session-run", "--run-dir", session, "--probe", acceptance, "--allow-write" }, preserveOnTimeout: true);
            proof["sessionClientRunExit"] = result; proof["sessionClientProbeBudgetSeconds"] = remainingProbeSeconds;
            if (result == 124) { preserveOwners = true; throw new TimeoutException("public SDK probe deadline retained its owner; inspect session and process manifests"); }
            if (result != 0) throw new InvalidOperationException("public session-run --probe failed; inspect " + sdkLog);
            JObject sdkEnvelope = JObject.Parse(File.ReadAllText(sdkLog));
            if ((bool?)sdkEnvelope["ok"] != true || (string)sdkEnvelope["data"]?["state"] != "succeeded") throw new InvalidOperationException("public SDK probe envelope was not successful");
            string sdkProofPath = Path.Combine(session, "session-client-live-proof.json");
            JObject sdkProof = JObject.Parse(File.ReadAllText(sdkProofPath));
            if ((bool?)sdkProof["passed"] != true) throw new InvalidOperationException("generic public session client live proof failed");
            proof["generic65Passed"] = true; proof["sessionClientLivePassed"] = true; proof["sessionClientLiveProof"] = sdkProofPath;
            result = 0;
            return 0;
        }
        finally {
            if (!preserveOwners && File.Exists(Path.Combine(session, "session.json"))) {
                int close = LoggedProcess.Run(repo, Path.Combine(output, "session-close.stdout.json"), 75, "dotnet", new[] {
                    cli, "--root", root, "--timeout", "60", "--strict-exit-code", "session-close", "--run-dir", session, "--allow-write" }, preserveOnTimeout: true);
                proof["closeExit"] = close;
                if (close != 0) { Save(); throw new InvalidOperationException("public session close incomplete; retain owner and installation evidence"); }
                int audit = LoggedProcess.Run(repo, Path.Combine(output, "session-audit.stdout.json"), 20, "dotnet", new[] {
                    cli, "--root", root, "--timeout", "5", "--strict-exit-code", "session-audit", "--run-dir", session }, preserveOnTimeout: true);
                proof["auditExit"] = audit;
                if (audit != 0) throw new InvalidOperationException("public session audit failed after close");
                JObject auditEnvelope = JObject.Parse(File.ReadAllText(Path.Combine(output, "session-audit.stdout.json")));
                JObject auditData = (JObject)(auditEnvelope["data"] ?? throw new InvalidDataException("session audit returned no data"));
                bool auditClean = (int?)auditData["unknownCommandCount"] == 0 && (int?)auditData["unreleasedResourceCount"] == 0 && (int?)auditData["unreleasedRestorationCount"] == 0 &&
                    (int?)auditData["untrackedResourceCaptureCount"] == 0 && (bool?)auditData["saveFilesUnchangedNow"] == true && (bool?)auditEnvelope["ok"] == true;
                proof["sessionAuditClean"] = auditClean;
                for (int wait = 0; wait < 30 && Process.GetProcessesByName("shapez 2").Any(); wait++) Thread.Sleep(100);
                proof["passed"] = result == 0 && (bool?)proof["startupExceededActionBudget"] == true && (bool?)proof["generic65Passed"] == true &&
                    (bool?)proof["sessionClientLivePassed"] == true && auditClean && !Process.GetProcessesByName("shapez 2").Any();
            }
            proof["ownersPreservedAfterDeadline"] = preserveOwners; Save();
        }
    }

    private static bool HasUnfinishedLaunchOwner(string session)
    {
        string path = Path.Combine(session, "session.json");
        if (!File.Exists(path)) return false;
        JObject manifest;
        try { manifest = JObject.Parse(File.ReadAllText(path)); }
        catch { return true; }
        if ((string)manifest["state"] == "launch-pending") return true;
        if (manifest["collectorPid"] is not JValue value || value.Type != JTokenType.Integer) return false;
        try { return !Process.GetProcessById((int)value).HasExited; }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }
}
