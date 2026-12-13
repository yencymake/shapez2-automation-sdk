using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static class RuntimePackageFixtures
{
    internal static int CleanupProof(string proofPath)
    {
        proofPath = Path.GetFullPath(proofPath);
        var proof = JsonNode.Parse(File.ReadAllText(proofPath))!.AsObject();
        string id = Path.GetFileName(Path.GetDirectoryName(proofPath))!;
        if (!Guid.TryParseExact(id, "N", out _) || (bool?)proof["gameStarted"] != false ||
            proof["mcp_owner_pid"] != null && (bool?)proof["mcpOwnerReleased"] != true)
            throw new InvalidOperationException("package owner release not established");
        string expected = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "shapez2-runtime-package-" + id));
        string staging = Path.GetFullPath(proof["staging"]!.GetValue<string>());
        if (!string.Equals(staging, expected, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("package cleanup target mismatch");
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(proofPath)!, "cleanup.json"), new JsonObject {
            ["staging"] = staging, ["removed"] = !Directory.Exists(staging), ["owner_pid"] = Environment.ProcessId,
            ["originalProofPreserved"] = true
        }.ToJsonString());
        Console.WriteLine("Package staging released: " + id); return 0;
    }

    internal static int Verify(string repository, string archivePath)
    {
        string id = Guid.NewGuid().ToString("N");
        string staging = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "shapez2-runtime-package-" + id));
        string evidence = Path.Combine(repository, "artifacts", "runtime-package", id);
        Directory.CreateDirectory(evidence); Directory.CreateDirectory(staging);
        var proof = new JsonObject { ["owner_pid"] = Environment.ProcessId, ["archive"] = Path.GetFullPath(archivePath),
            ["staging"] = staging, ["state"] = "running", ["gameStarted"] = false };
        void Record() => File.WriteAllText(Path.Combine(evidence, "proof.json"), proof.ToJsonString());
        Record();
        try {
            using var archive = ZipFile.OpenRead(archivePath);
            string prefix = archive.Entries.First().FullName.Split('/')[0] + "/";
            foreach (var entry in archive.Entries) {
                if (!entry.FullName.StartsWith(prefix, StringComparison.Ordinal)) throw new InvalidDataException("mixed package roots");
                string relative = entry.FullName[prefix.Length..];
                if (relative.StartsWith("tools/", StringComparison.Ordinal)) throw new InvalidDataException("runtime package contains partial source-only development tooling");
                string target = Path.GetFullPath(Path.Combine(staging, relative.Replace('/', Path.DirectorySeparatorChar)));
                if (!target.StartsWith(staging + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("package path escapes staging");
                if (entry.FullName.EndsWith('/')) { Directory.CreateDirectory(target); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!); entry.ExtractToFile(target);
            }
            foreach (string required in new[] { "LICENSE", "README.md", "mod/Shapez2AutomationBridge.dll", "mod-gate/Shapez2AutomationModGate.dll", "mod-gate/manifest.json", "docs/guides/mod-toggle.md", "contracts/FeatureServiceRegistry.cs", "contracts/FeatureServiceSdk.cs", "nuget/Shapez2Automation.Sdk.0.1.0.nupkg", "nuget/Shapez2Automation.Session.0.1.0.nupkg", "nuget/Shapez2Automation.Contracts.Sources.0.1.0.nupkg", "sdk/Shapez2Automation.Sdk.csproj", "sdk/Shapez2AutomationSdk.cs", "sdk/AutomationBridgeClient.cs", "sdk/AtomicFilePublication.cs", "session/Shapez2Automation.Session.csproj", "session/AutomationSessionClient.cs", "session/AutomationSessionManager.cs", "session/AutomationWorkflowFailure.cs", "cli/Shapez2Automation.Cli.csproj", "cli/bin/Release/net9.0/shapez2-automation.dll", "cli/bin/Release/net9.0/Shapez2Automation.Sdk.dll", "cli/bin/Release/net9.0/Shapez2Automation.Session.dll", "cli/bin/Release/net9.0/shapez2-automation.runtimeconfig.json", "mcp/Shapez2AutomationMcp.csproj", "samples/csharp/DirectClientSample/DirectClientSample.csproj", "samples/csharp/SessionProbeSample/SessionProbeSample.csproj", "samples/csharp/FeatureProviderSample/FeatureProviderSample.csproj" })
                if (!File.Exists(Path.Combine(staging, required))) throw new FileNotFoundException("runtime package entry missing", required);
            BridgeArtifactProfile.RequireProduction(Path.Combine(staging, "mod", "Shapez2AutomationBridge.dll"));
            // Compile in a temp directory outside the source checkout, without reusable build owners.
            foreach (string project in new[] { "sdk/Shapez2Automation.Sdk.csproj", "session/Shapez2Automation.Session.csproj", "cli/Shapez2Automation.Cli.csproj", "mcp/Shapez2AutomationMcp.csproj", "samples/csharp/DirectClientSample/DirectClientSample.csproj", "samples/csharp/SessionProbeSample/SessionProbeSample.csproj", "samples/csharp/FeatureProviderSample/FeatureProviderSample.csproj" }) {
                string label = project.Replace('/', '_');
                if (LoggedProcess.Run(staging, Path.Combine(evidence, label + ".build.log"), 90, "dotnet",
                    new[] { "build", Path.Combine(staging, project), "--nologo", "-nodeReuse:false", "-p:UseSharedCompilation=false" }) != 0)
                    throw new InvalidOperationException("isolated package project failed: " + project);
            }
            CheckMcp(staging, evidence, proof);
            proof["state"] = "passed";
        }
        catch (Exception error) { proof["state"] = "failed"; proof["error"] = error.ToString(); throw; }
        finally {
            if ((string?)proof["state"] == "passed") {
                string expected = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "shapez2-runtime-package-" + id));
                if (!string.Equals(staging, expected, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("unexpected package cleanup target");
                Directory.Delete(staging, true); proof["stagingRemoved"] = !Directory.Exists(staging);
                Record();
                if (Directory.Exists(evidence)) Directory.Delete(evidence, true);
            } else {
                proof["stagingRetainedForDiagnosis"] = true;
                Record();
            }
        }
        Console.WriteLine("PASS isolated runtime package CLI/MCP, direct-state envelope and malformed-output rejection");
        return 0;
    }

    private static void CheckMcp(string staging, string evidence, JsonObject proof)
    {
        string caller = Path.Combine(staging, "unrelated-working-directory"), emptyBridge = Path.Combine(staging, "empty-bridge");
        Directory.CreateDirectory(caller); Directory.CreateDirectory(emptyBridge);
        // A missing state file is a real CLI error. Exercise the distinct,
        // readable-but-not-ready direct-state contract with an explicit fixture.
        File.WriteAllText(Path.Combine(emptyBridge, "state.json"), new JsonObject {
            ["fixture"] = true, ["phase"] = "fixture-no-session", ["bridgeProcessId"] = 0,
            ["heartbeatUnixMs"] = 0, ["targetTestSaveLoaded"] = false, ["writeCommandsAllowed"] = false
        }.ToJsonString());
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = caller, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(Shapez2Automation.Shapez2AutomationPaths.ResolveBuiltAssembly(Path.Combine(staging, "mcp"), "shapez2-automation-mcp.dll"));
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1"; start.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        start.Environment["UseSharedCompilation"] = "false";
        using var process = Process.Start(start) ?? throw new InvalidOperationException("packaged MCP did not start");
        proof["mcp_owner_pid"] = process.Id;
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        Exception? failure = null;
        int sequence = 0;
        JsonObject Rpc(string method, JsonObject parameters) {
            int requestId = ++sequence;
            var request = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = requestId, ["method"] = method, ["params"] = parameters };
            File.WriteAllText(Path.Combine(evidence, requestId + ".request.json"), request.ToJsonString());
            Program.WriteFrame(process.StandardInput.BaseStream, request);
            var response = Task.Run(() => Program.ReadFrame(process.StandardOutput.BaseStream)).WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult()
                ?? throw new InvalidDataException("packaged MCP closed without a response");
            File.WriteAllText(Path.Combine(evidence, requestId + ".response.json"), response.ToJsonString());
            if (response["id"]?.GetValue<int>() != requestId || response["error"] != null) throw new InvalidDataException("packaged MCP RPC failed: " + response);
            return response["result"]!.AsObject();
        }
        JsonObject Tool(string name, JsonObject arguments) => Rpc("tools/call", new() { ["name"] = name, ["arguments"] = arguments });
        JsonObject Content(JsonObject result) => JsonNode.Parse(result["content"]![0]!["text"]!.GetValue<string>())!.AsObject();
        try {
            if (Rpc("initialize", new())["protocolVersion"]?.GetValue<string>() != "2024-11-05") throw new InvalidDataException("packaged MCP protocol mismatch");
            var version = Tool("shapez2_automation_run_command", new() { ["args"] = new JsonArray("version") });
            if ((bool?)version["isError"] != false || (bool?)Content(version)["ok"] != true) throw new InvalidDataException("packaged MCP cannot invoke its adjacent CLI");
            var state = Tool("shapez2_automation_launch_status", new() { ["root"] = emptyBridge });
            if ((bool?)state["isError"] != false || Content(state)["data"]?["launchStatus"] == null || (bool?)Content(state)["data"]?["fixture"] != true)
                throw new InvalidDataException("local state query was confused with command rejection or the requested fixture root");
            var text = Tool("shapez2_automation_run_command", new() { ["args"] = new JsonArray("--help") });
            if ((bool?)text["isError"] != true || (string?)Content(text)["error"] != "invalid_cli_json") throw new InvalidDataException("non-JSON stdout was silently accepted");
            proof["checks"] = new JsonArray("isolated CLI/MCP builds", "framing", "adjacent CLI from unrelated cwd", "direct local-state envelope", "large non-JSON stdout rejection");
        }
        catch (Exception error) { failure = error; }
        finally {
            try {
                process.StandardInput.Close();
                if (!process.WaitForExit(5000)) { process.Kill(true); if (!process.WaitForExit(5000)) throw new InvalidOperationException("packaged MCP owner not released"); }
                proof["mcpOwnerReleased"] = process.HasExited;
                File.WriteAllText(Path.Combine(evidence, "mcp.stderr.log"), stderr.GetAwaiter().GetResult());
            }
            catch (Exception cleanup) { failure = failure == null ? cleanup : new AggregateException(failure, cleanup); }
        }
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
