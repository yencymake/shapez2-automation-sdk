using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            if(args.FirstOrDefault()=="collect") return LoggedProcess.Collect(args.Skip(1).ToArray());
            if(args.FirstOrDefault()=="process-child") return LoggedProcess.ProcessChild(args.Skip(1).ToArray());
            DirectoryInfo root = FindRoot();
            string command = args.FirstOrDefault() ?? "help";
            return command switch
            {
                "check" => Check(root),
                "verify" => Verify(root),
                "validate" => Validate(root),
                "mcp-smoke" => McpSmoke(root),
                "pack-nuget" => PackNuGet(root, args.Skip(1).ToArray()),
                "build-release" => BuildRelease(root, args.Skip(1).ToArray()),
                "start" => Start(root),
                "exec" => LoggedProcess.Command(args.Skip(1).ToArray()),
                "bridge-artifact-audit" when args.Length == 3 => BridgeArtifactProfile.WriteAudit(args[1], args[2]),
                "toolchain-check" => CSharpToolchainPolicy.Check(root.FullName),
                "restore-bridge" => BridgeInstallation.Restore(args.Skip(1).ToArray()),
                "verify-release-cli" when args.Length == 2 => PackagedCliFixtures.Verify(root.FullName, args[1]),
                "verify-release" when args.Length == 2 => RuntimePackageFixtures.Verify(root.FullName, args[1]),
                "verify-release-cleanup" when args.Length == 2 => RuntimePackageFixtures.CleanupProof(args[1]),
                "install-bridge" => BridgeInstallation.Install(root.FullName, args.Skip(1).ToArray()),
                "verify-skill" when args.Length == 2 => AutomationSkillValidator.Verify(args[1]),
                "backup-skill" when args.Length == 3 => AutomationSkillValidator.Backup(args[1], args[2]),
                "help" or "--help" or "-h" => Help(),
                _ => Fail($"Unknown tooling command: {command}"),
            };
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"[tooling] {exception.GetType().Name}: {exception.Message}");
            return 1;
        }
    }

    private static int Check(DirectoryInfo root)
    {
        CSharpToolchainPolicy.Check(root.FullName);
        Step(root, "diff check", "git", "diff", "--check");
        ConfigureBuildEnvironment();
        Validate(root);
        Step(root, "build production bridge", "dotnet", "build", Path.Combine(root.FullName, "src", "Shapez2AutomationBridge", "Shapez2AutomationBridge.csproj"), "-p:EnableFixtureExtensions=false", "--nologo");
        BuildProject(root, "src/Shapez2AutomationModGate/Shapez2AutomationModGate.csproj");
        BuildProject(root, "src/Shapez2Automation.Sdk/Shapez2Automation.Sdk.csproj");
        BuildProject(root, "src/Shapez2Automation.Session/Shapez2Automation.Session.csproj");
        BuildProject(root, "src/Shapez2Automation.Cli/Shapez2Automation.Cli.csproj");
        BuildProject(root, "tools/Shapez2AutomationRunner/Shapez2AutomationRunner.csproj");
        BuildProject(root, "tools/Shapez2AutomationMcp/Shapez2AutomationMcp.csproj");
        BuildProject(root, "tools/Shapez2InternalBlueprintProbe/Shapez2InternalBlueprintProbe.csproj");
        Step(
            root,
            "offline xUnit SDK and contract tests",
            "dotnet",
            "test",
            Path.Combine(root.FullName, "tests", "Shapez2Automation.Sdk.Tests", "Shapez2Automation.Sdk.Tests.csproj"),
            "--filter",
            "Category!=GameDependent",
            "--nologo");
        Step(
            root,
            "offline scenario validation",
            "dotnet",
            "run",
            "--project",
            Path.Combine(root.FullName, "tools", "Shapez2AutomationRunner", "Shapez2AutomationRunner.csproj"),
            "--",
            "dry-run",
            Path.Combine(root.FullName, "tools", "Shapez2AutomationRunner", "scenarios", "fixture-smoke.json"));
        BuildProject(root, "tools/Shapez2NativeSdkReference/Shapez2NativeSdkReference.csproj");
        BuildProject(root, "tools/Shapez2BuildingAcceptance/Shapez2BuildingAcceptance.csproj");
        BuildProject(root, "src/Shapez2Automation.Contracts/Shapez2Automation.Contracts.Sources.csproj");
        BuildProject(root, "samples/csharp/DirectClientSample/DirectClientSample.csproj");
        BuildProject(root, "samples/csharp/SessionProbeSample/SessionProbeSample.csproj");
        BuildProject(root, "samples/csharp/FeatureProviderSample/FeatureProviderSample.csproj");
        Console.WriteLine("[tooling] check passed");
        return 0;
    }

    private static int Start(DirectoryInfo root)
    {
        Step(root, "git status", "git", "status", "--short", "--branch");
        Step(
            root,
            "automation next-step",
            "dotnet",
            "run",
            "--project",
            Path.Combine(root.FullName, "src", "Shapez2Automation.Cli", "Shapez2Automation.Cli.csproj"),
            "--",
            "next-step");
        Console.WriteLine("[tooling] current handoff: docs/current.md");
        return 0;
    }

    private static int Verify(DirectoryInfo root)
    {
        Check(root);
        RunWithTemporaryArtifacts(root, "building-acceptance-offline", tempDir =>
            Step(root, "real bridge native map and quota hook verification", "dotnet", "run", "--no-build", "--project",
                Path.Combine(root.FullName, "tools", "Shapez2BuildingAcceptance"), "--", "offline",
                tempDir,
                BridgeBuildPaths.CandidateDll(root.FullName)));
        RunWithTemporaryArtifacts(root, "feature-service-contract", tempDir =>
            Step(root, "optional feature service cross-assembly contract", "dotnet", "run", "--no-build", "--project",
                Path.Combine(root.FullName, "tools", "Shapez2BuildingAcceptance"), "--", "feature-service-fixtures",
                tempDir, BridgeBuildPaths.CandidateDll(root.FullName)));
        Step(root, "live probe input and log file boundaries", "dotnet", "run", "--no-build", "--project",
            Path.Combine(root.FullName, "tools", "Shapez2BuildingAcceptance"), "--", "live-probe-file-fixtures");
        string fixtureDll = Path.Combine(root.FullName, "artifacts", "build-fixture", "Shapez2AutomationBridge", "Shapez2AutomationBridge.dll");
        Step(root, "build isolated fixture extensions", "dotnet", "build", Path.Combine(root.FullName, "src", "Shapez2AutomationBridge", "Shapez2AutomationBridge.csproj"), "-p:EnableFixtureExtensions=true", "--nologo");
        Step(
            root,
            "game-dependent bridge installation tests",
            "dotnet",
            "test",
            Path.Combine(root.FullName, "tests", "Shapez2Automation.Sdk.Tests", "Shapez2Automation.Sdk.Tests.csproj"),
            "--filter",
            "Category=GameDependent",
            "--nologo");
        RunWithTemporaryArtifacts(root, "fixture-boundary", tempDir =>
            Step(root, "production and fixture assembly boundary", "dotnet", "run", "--no-build", "--project",
                Path.Combine(root.FullName, "tools", "Shapez2BuildingAcceptance"), "--", "fixture-boundary",
                tempDir, BridgeBuildPaths.CandidateDll(root.FullName), fixtureDll));
        RunWithTemporaryArtifacts(root, "fixture-extensions-offline", tempDir =>
            Step(root, "isolated test quota regression", "dotnet", "run", "--no-build", "--project",
                Path.Combine(root.FullName, "tools", "Shapez2BuildingAcceptance"), "--", "offline",
                tempDir, fixtureDll));
        RunWithTemporaryArtifacts(root, "native-sdk-verify", tempDir =>
            Step(root, "native SDK standalone verification", "dotnet", "run", "--no-build", "--project",
                Path.Combine(root.FullName, "tools", "Shapez2NativeSdkReference", "Shapez2NativeSdkReference.csproj"),
                "--", "verify", tempDir));
        RunWithTemporaryArtifacts(root, "building-edit-native-audit", tempDir =>
            Step(root, "native generator contract audit", "dotnet", "run", "--project",
                Path.Combine(root.FullName, "tools", "Shapez2BuildingConfigurationAudit", "Shapez2BuildingConfigurationAudit.csproj"),
                "--", Environment.GetEnvironmentVariable("SPZ2_PATH")!, tempDir, "--verify"));
        RunWithTemporaryArtifacts(root, "quota-call-site-audit", tempDir =>
            Step(root, "native fluid provider consumer audit", "dotnet", "run", "--no-build", "--project",
                Path.Combine(root.FullName, "tools", "Shapez2BuildingConfigurationAudit", "Shapez2BuildingConfigurationAudit.csproj"),
                "--", Environment.GetEnvironmentVariable("SPZ2_PATH")!, tempDir, "--quota-call-sites"));
        Step(
            root,
            "CLI version",
            "dotnet",
            "run",
            "--project",
            Path.Combine(root.FullName, "src", "Shapez2Automation.Cli", "Shapez2Automation.Cli.csproj"),
            "--",
            "version");
        Step(
            root,
            "Runner scenario list",
            "dotnet",
            "run",
            "--project",
            Path.Combine(root.FullName, "tools", "Shapez2AutomationRunner", "Shapez2AutomationRunner.csproj"),
            "--",
            "list-scenarios");
        McpSmoke(root);
        Console.WriteLine(JsonSerializer.Serialize(new { ok = true, toolchain = "csharp", pythonRequired = false }));
        return 0;
    }

    private static void RunWithTemporaryArtifacts(DirectoryInfo root, string category, Action<string> action)
    {
        string tempDir = Path.Combine(root.FullName, "artifacts", category, Guid.NewGuid().ToString("N"));
        bool passed = false;
        try
        {
            action(tempDir);
            passed = true;
        }
        finally
        {
            if (passed && Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    private static int Validate(DirectoryInfo root)
    {
        AutomationSchemaValidator.ValidationResult result = AutomationSchemaValidator.Validate(root);
        Console.WriteLine(JsonSerializer.Serialize(result));
        return 0;
    }

    private static int BuildRelease(DirectoryInfo root, string[] args)
    {
        bool skipVerify = args.Contains("--skip-verify", StringComparer.OrdinalIgnoreCase);
        string outputArgument = ValueAfter(args, "--output") ?? Path.Combine(root.FullName, "artifacts", "releases");
        if (!skipVerify)
            Verify(root);

        ConfigureBuildEnvironment();
        string manifestPath = Path.Combine(root.FullName, "src", "Shapez2AutomationBridge", "manifest.json");
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
        string version = manifest.RootElement.GetProperty("Version").GetString() ?? "0.0.0";
        string packageName = $"Shapez2AutomationBridge-{version}";
        string outputPath = outputArgument.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFullPath(outputArgument)
            : Path.Combine(Path.GetFullPath(outputArgument), packageName + ".zip");
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

        string modDirectory = BridgeBuildPaths.CandidateDirectory(root.FullName);
        string dllPath = BridgeBuildPaths.CandidateDll(root.FullName);
        if (!File.Exists(dllPath))
            throw new FileNotFoundException("Built bridge DLL not found", dllPath);
        BridgeArtifactProfile.RequireProduction(dllPath);
        string modGateDirectory = BridgeBuildPaths.ModGateCandidateDirectory(root.FullName);
        string modGateDllPath = BridgeBuildPaths.ModGateCandidateDll(root.FullName);
        if (!File.Exists(modGateDllPath))
            throw new FileNotFoundException("Built ModGate DLL not found", modGateDllPath);

        string temporaryPath = outputPath + ".tmp";
        if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        string nugetStaging = Path.Combine(Path.GetTempPath(), "spz2-release-nuget-" + Guid.NewGuid().ToString("N"));
        try
        {
            string[] nugetPackages = PackNuGetToDirectory(root, nugetStaging);
            using (ZipArchive archive = ZipFile.Open(temporaryPath, ZipArchiveMode.Create))
            {
                AddFile(archive, Path.Combine(root.FullName, "LICENSE"), $"{packageName}/LICENSE");
                AddFile(archive, dllPath, $"{packageName}/mod/Shapez2AutomationBridge.dll");
                AddFile(archive, Path.Combine(modDirectory, "manifest.json"), $"{packageName}/mod/manifest.json");
                AddFile(archive, modGateDllPath, $"{packageName}/mod-gate/Shapez2AutomationModGate.dll");
                AddFile(archive, Path.Combine(modGateDirectory, "manifest.json"), $"{packageName}/mod-gate/manifest.json");
                AddFile(archive, Path.Combine(root.FullName, "src", "Shapez2Automation.Contracts", "FeatureServiceRegistry.cs"), $"{packageName}/contracts/FeatureServiceRegistry.cs");
                AddFile(archive, Path.Combine(root.FullName, "src", "Shapez2Automation.Contracts", "FeatureServiceSdk.cs"), $"{packageName}/contracts/FeatureServiceSdk.cs");
                foreach (string nupkg in nugetPackages)
                    AddFile(archive, nupkg, $"{packageName}/nuget/{Path.GetFileName(nupkg)}");
                string sdkDirectory = Path.Combine(root.FullName, "src", "Shapez2Automation.Sdk");
                foreach (string source in Directory.GetFiles(sdkDirectory, "*.cs", SearchOption.AllDirectories)
                    .Where(path => !Path.GetRelativePath(sdkDirectory, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part is "bin" or "obj"))
                    .OrderBy(path => path, StringComparer.Ordinal))
                    AddFile(archive, source, $"{packageName}/sdk/{Path.GetRelativePath(sdkDirectory, source).Replace('\\', '/')}");
                AddFile(archive, Path.Combine(root.FullName, "src", "Shapez2AutomationBridge", "Transport", "AtomicFilePublication.cs"), $"{packageName}/sdk/AtomicFilePublication.cs");
                string sdkProject = File.ReadAllText(Path.Combine(sdkDirectory, "Shapez2Automation.Sdk.csproj"));
                const string sdkLinkedAtomicSource = "<Compile Include=\"../Shapez2AutomationBridge/Transport/AtomicFilePublication.cs\" Link=\"Transport/AtomicFilePublication.cs\" />";
                if (!sdkProject.Contains(sdkLinkedAtomicSource, StringComparison.Ordinal)) throw new InvalidOperationException("SDK package shared-source layout changed");
                using (var writer = new StreamWriter(archive.CreateEntry($"{packageName}/sdk/Shapez2Automation.Sdk.csproj").Open()))
                    writer.Write(sdkProject.Replace(sdkLinkedAtomicSource, "", StringComparison.Ordinal));
                string sessionDirectory = Path.Combine(root.FullName, "src", "Shapez2Automation.Session");
                foreach (string source in Directory.GetFiles(sessionDirectory, "*.cs", SearchOption.AllDirectories)
                    .Where(path => !Path.GetRelativePath(sessionDirectory, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part is "bin" or "obj"))
                    .OrderBy(path => path, StringComparer.Ordinal))
                    AddFile(archive, source, $"{packageName}/session/{Path.GetRelativePath(sessionDirectory, source).Replace('\\', '/')}");
                string sessionProject = File.ReadAllText(Path.Combine(sessionDirectory, "Shapez2Automation.Session.csproj"));
                const string sessionSdkReference = "<ProjectReference Include=\"../Shapez2Automation.Sdk/Shapez2Automation.Sdk.csproj\" />";
                if (!sessionProject.Contains(sessionSdkReference, StringComparison.Ordinal)) throw new InvalidOperationException("Session package SDK project reference layout changed");
                using (var writer = new StreamWriter(archive.CreateEntry($"{packageName}/session/Shapez2Automation.Session.csproj").Open()))
                    writer.Write(sessionProject.Replace(sessionSdkReference, "<ProjectReference Include=\"../sdk/Shapez2Automation.Sdk.csproj\" />", StringComparison.Ordinal));
                string cliDirectory = Path.Combine(root.FullName, "src", "Shapez2Automation.Cli");
                // Match the CLI project's default top-level source inclusion so new
                // shared responsibilities cannot disappear from the runtime package.
                foreach (string source in Directory.GetFiles(cliDirectory, "*.cs").OrderBy(path => path, StringComparer.Ordinal))
                    AddFile(archive, source, $"{packageName}/cli/{Path.GetFileName(source)}");
                Step(root, "build Release CLI for runtime package", "dotnet", "build", Path.Combine(cliDirectory, "Shapez2Automation.Cli.csproj"), "-c", "Release", "--nologo");
                string cliOutput = Path.Combine(cliDirectory, "bin", "Release", "net9.0");
                if (!File.Exists(Path.Combine(cliOutput, "shapez2-automation.dll")) || !File.Exists(Path.Combine(cliOutput, "shapez2-automation.runtimeconfig.json")))
                    throw new FileNotFoundException("Prebuilt Release CLI runtime is required for the MCP package", cliOutput);
                foreach (string runtimeFile in Directory.GetFiles(cliOutput).OrderBy(path => path, StringComparer.Ordinal))
                    AddFile(archive, runtimeFile, $"{packageName}/cli/bin/Release/net9.0/{Path.GetFileName(runtimeFile)}");
                string cliProject = File.ReadAllText(Path.Combine(root.FullName, "src", "Shapez2Automation.Cli", "Shapez2Automation.Cli.csproj"));
                const string cliSdkReference = "<ProjectReference Include=\"../Shapez2Automation.Sdk/Shapez2Automation.Sdk.csproj\" />";
                const string cliSessionReference = "<ProjectReference Include=\"../Shapez2Automation.Session/Shapez2Automation.Session.csproj\" />";
                if (!cliProject.Contains(cliSdkReference, StringComparison.Ordinal) || !cliProject.Contains(cliSessionReference, StringComparison.Ordinal))
                    throw new InvalidOperationException("CLI package SDK/Session project reference layout changed");
                using (var writer = new StreamWriter(archive.CreateEntry($"{packageName}/cli/Shapez2Automation.Cli.csproj").Open()))
                    writer.Write(cliProject
                        .Replace(cliSdkReference, "<ProjectReference Include=\"../sdk/Shapez2Automation.Sdk.csproj\" />", StringComparison.Ordinal)
                        .Replace(cliSessionReference, "<ProjectReference Include=\"../session/Shapez2Automation.Session.csproj\" />", StringComparison.Ordinal));
                // Development gates require a complete checkout and the native SDK;
                // do not ship an unbuildable partial tooling project as a runtime tool.
                AddFile(archive, Path.Combine(root.FullName, "README.md"), $"{packageName}/README.md");
                AddFile(archive, Path.Combine(root.FullName, "README.zh-CN.md"), $"{packageName}/README.zh-CN.md");
                // Generate the release-package docs README copy from the single source root README.md.
                AddFile(archive, Path.Combine(root.FullName, "README.md"), $"{packageName}/docs/automation-bridge-readme.md");
                foreach (string source in Directory.GetFiles(Path.Combine(root.FullName, "tools", "Shapez2AutomationMcp"), "*.cs").OrderBy(path => path, StringComparer.Ordinal))
                    AddFile(archive, source, $"{packageName}/mcp/{Path.GetFileName(source)}");
                string mcpProject = File.ReadAllText(Path.Combine(root.FullName, "tools", "Shapez2AutomationMcp", "Shapez2AutomationMcp.csproj"));
                const string mcpSdkReference = "<ProjectReference Include=\"../../src/Shapez2Automation.Sdk/Shapez2Automation.Sdk.csproj\" />";
                const string mcpSessionReference = "<ProjectReference Include=\"../../src/Shapez2Automation.Session/Shapez2Automation.Session.csproj\" />";
                if (!mcpProject.Contains(mcpSdkReference, StringComparison.Ordinal) || !mcpProject.Contains(mcpSessionReference, StringComparison.Ordinal))
                    throw new InvalidOperationException("MCP package SDK/Session project reference layout changed");
                using (var writer = new StreamWriter(archive.CreateEntry($"{packageName}/mcp/Shapez2AutomationMcp.csproj").Open()))
                    writer.Write(mcpProject
                        .Replace(mcpSdkReference, "<ProjectReference Include=\"../sdk/Shapez2Automation.Sdk.csproj\" />", StringComparison.Ordinal)
                        .Replace(mcpSessionReference, "<ProjectReference Include=\"../session/Shapez2Automation.Session.csproj\" />", StringComparison.Ordinal));
                foreach (string relative in AutomationSchemaValidator.ReleaseDocs)
                    AddFile(archive, Path.Combine(root.FullName, relative.Replace('/', Path.DirectorySeparatorChar)), $"{packageName}/{relative}");
                foreach (string schema in Directory.GetFiles(Path.Combine(root.FullName, "schemas", "shapez2-automation"), "*.schema.json"))
                    AddFile(archive, schema, $"{packageName}/schemas/shapez2-automation/{Path.GetFileName(schema)}");
                AddSamplesDirectory(archive, root, packageName);
            }
        }
        finally
        {
            if (Directory.Exists(nugetStaging)) Directory.Delete(nugetStaging, true);
        }

        File.Move(temporaryPath, outputPath, true);
        if (!skipVerify) RuntimePackageFixtures.Verify(root.FullName, outputPath);
        Console.WriteLine(JsonSerializer.Serialize(new { ok = true, zip = outputPath, pythonRequired = false, packageVerified = !skipVerify }));
        return 0;
    }

    private static int PackNuGet(DirectoryInfo root, string[] args)
    {
        string outputDirectory = Path.GetFullPath(ValueAfter(args, "--output") ?? Path.Combine(root.FullName, "artifacts", "nuget"));
        string[] packages = PackNuGetToDirectory(root, outputDirectory);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            ok = true,
            outputDirectory,
            packages = packages.Select(Path.GetFileName).ToArray(),
        }));
        return 0;
    }

    private static string[] PackNuGetToDirectory(DirectoryInfo root, string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);
        string sdkProj = Path.Combine(root.FullName, "src", "Shapez2Automation.Sdk", "Shapez2Automation.Sdk.csproj");
        string sessionProj = Path.Combine(root.FullName, "src", "Shapez2Automation.Session", "Shapez2Automation.Session.csproj");
        string contractsProj = Path.Combine(root.FullName, "src", "Shapez2Automation.Contracts", "Shapez2Automation.Contracts.Sources.csproj");
        Step(root, "pack Shapez2Automation.Sdk (net8.0;net9.0)", "dotnet", "pack", sdkProj, "-c", "Release", "-p:MultiTargetSdk=true", "-o", outputDirectory, "--nologo");
        Step(root, "pack Shapez2Automation.Session (net8.0;net9.0)", "dotnet", "pack", sessionProj, "-c", "Release", "-p:MultiTargetSdk=true", "-o", outputDirectory, "--nologo");
        Step(root, "pack Shapez2Automation.Contracts.Sources", "dotnet", "pack", contractsProj, "-c", "Release", "-o", outputDirectory, "--nologo");
        string sdkPkg = Path.Combine(outputDirectory, "Shapez2Automation.Sdk.0.1.0.nupkg");
        string sessionPkg = Path.Combine(outputDirectory, "Shapez2Automation.Session.0.1.0.nupkg");
        string contractsPkg = Path.Combine(outputDirectory, "Shapez2Automation.Contracts.Sources.0.1.0.nupkg");
        if (!File.Exists(sdkPkg) || !File.Exists(sessionPkg) || !File.Exists(contractsPkg))
            throw new FileNotFoundException("Expected NuGet packages were not produced in " + outputDirectory);
        return [sdkPkg, sessionPkg, contractsPkg];
    }

    private static void AddSamplesDirectory(ZipArchive archive, DirectoryInfo root, string packageName)
    {
        string directory = Path.Combine(root.FullName, "samples");
        if (!Directory.Exists(directory)) return;
        foreach (string path in Directory.GetFiles(directory, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(directory, path).Replace('\\', '/');
            if (relative.Split('/').Any(part => part.Equals("bin", StringComparison.OrdinalIgnoreCase) || part.Equals("obj", StringComparison.OrdinalIgnoreCase)))
                continue;
            string entryName = $"{packageName}/samples/{relative}";
            if (relative.StartsWith("csharp/", StringComparison.OrdinalIgnoreCase) && relative.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                string content = File.ReadAllText(path)
                    .Replace("../../../src/Shapez2Automation.Sdk/Shapez2Automation.Sdk.csproj", "../../../sdk/Shapez2Automation.Sdk.csproj", StringComparison.Ordinal)
                    .Replace("../../../src/Shapez2Automation.Session/Shapez2Automation.Session.csproj", "../../../session/Shapez2Automation.Session.csproj", StringComparison.Ordinal)
                    .Replace("../../../src/Shapez2Automation.Contracts/", "../../../contracts/", StringComparison.Ordinal);
                using var writer = new StreamWriter(archive.CreateEntry(entryName).Open());
                writer.Write(content);
            }
            else
            {
                AddFile(archive, path, entryName);
            }
        }
    }

    private static void AddFile(ZipArchive archive, string source, string entryName)
    {
        if (!File.Exists(source)) throw new FileNotFoundException("Release input not found", source);
        archive.CreateEntryFromFile(source, entryName, CompressionLevel.Optimal);
    }

    private static void BuildProject(DirectoryInfo root, string relativeProject)
    {
        Step(root, $"build {relativeProject}", "dotnet", "build", Path.Combine(root.FullName, relativeProject.Replace('/', Path.DirectorySeparatorChar)), "--nologo");
    }

    private static void ConfigureBuildEnvironment()
    {
        Shapez2Automation.GameInstallationPaths.ResolveAndApplyBuildEnvironment();
    }

    private static int McpSmoke(DirectoryInfo root)
    {
        ProcessStartInfo startInfo = new("dotnet")
        {
            WorkingDirectory = root.FullName,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("--no-build");
        startInfo.ArgumentList.Add("--project");
        startInfo.ArgumentList.Add(Path.Combine(root.FullName, "tools", "Shapez2AutomationMcp", "Shapez2AutomationMcp.csproj"));
        using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start C# MCP server");
        using Stream input = process.StandardInput.BaseStream;
        using Stream output = process.StandardOutput.BaseStream;
        JsonObject request = new() { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "initialize", ["params"] = new JsonObject() };
        WriteFrame(input, request);
        Task<JsonObject?> responseTask = Task.Run(() => ReadFrame(output));
        if (!responseTask.Wait(TimeSpan.FromSeconds(30)))
        {
            process.Kill(true);
            if (!process.WaitForExit(5000)) throw new InvalidOperationException("C# MCP smoke owner not released after timeout");
            throw new TimeoutException("C# MCP initialize response timed out");
        }
        JsonObject? response = responseTask.Result;
        WriteFrame(input, new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 3, ["method"] = "tools/list", ["params"] = new JsonObject() });
        JsonObject? definitions = ReadMcpResponse(process, output, "tool schema list");
        JsonObject? runTool = (definitions?["result"]?["tools"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(tool => tool["name"]?.GetValue<string>() == "shapez2_automation_run_command");
        bool argsRequired = (runTool?["inputSchema"]?["required"] as JsonArray)?.Any(value => value?.GetValue<string>() == "args") ?? false;
        if (runTool?["inputSchema"]?["properties"]?["args"]?["items"]?["type"]?.GetValue<string>() != "string" || !argsRequired)
            throw new InvalidOperationException("C# MCP run-command input schema is incomplete");
        JsonObject? cleanupTool = (definitions?["result"]?["tools"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(tool => tool["name"]?.GetValue<string>() == "shapez2_automation_cleanup_bridge_files");
        bool cleanupRequired = (cleanupTool?["inputSchema"]?["required"] as JsonArray)?.Any(value => value?.GetValue<string>() == "confirmCleanup") ?? false;
        if (!cleanupRequired || cleanupTool?["inputSchema"]?["properties"]?["confirmCleanup"]?["const"]?.GetValue<bool>() != true)
            throw new InvalidOperationException("C# MCP cleanup confirmation schema is incomplete");
        JsonObject? graphicsTool = (definitions?["result"]?["tools"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(tool => tool["name"]?.GetValue<string>() == "shapez2_automation_graphics_settings");
        if ((graphicsTool?["inputSchema"]?["properties"]?["action"]?["enum"] as JsonArray)?.Count != 4)
            throw new InvalidOperationException("C# MCP graphics-settings enum schema is incomplete");
        var toolNames = (definitions?["result"]?["tools"] as JsonArray)?.OfType<JsonObject>()
            .Select(tool => tool["name"]?.GetValue<string>() ?? string.Empty)
            .ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>(StringComparer.Ordinal);
        foreach (string requiredTool in new[]
        {
            "shapez2_automation_list_islands",
            "shapez2_automation_island_batch_snapshot",
            "shapez2_automation_blueprint_inspect",
            "shapez2_automation_blueprint_export",
            "shapez2_automation_building_io_snapshot",
            "shapez2_automation_session_status",
            "shapez2_automation_session_audit",
        })
        {
            if (!toolNames.Contains(requiredTool))
                throw new InvalidOperationException("C# MCP missing first-class tool: " + requiredTool);
        }
        WriteFrame(input, new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 4, ["method"] = "tools/call", ["params"] = new JsonObject {
            ["name"] = "shapez2_automation_graphics_settings", ["arguments"] = new JsonObject { ["action"] = 42 }
        } });
        JsonObject? badArguments = ReadMcpResponse(process, output, "malformed tool argument");
        if ((bool?)badArguments?["result"]?["isError"] != true) throw new InvalidOperationException("C# MCP malformed tool arguments were not returned as a tool error");
        WriteFrame(input, new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 2, ["method"] = "tools/call", ["params"] = new JsonObject {
            ["name"] = "shapez2_automation_run_command", ["arguments"] = new JsonObject { ["args"] = new JsonArray("version") }
        } });
        Task<JsonObject?> toolResponseTask = Task.Run(() => ReadFrame(output));
        if (!toolResponseTask.Wait(TimeSpan.FromSeconds(30))) {
            process.Kill(true);
            if (!process.WaitForExit(5000)) throw new InvalidOperationException("C# MCP smoke owner not released after tool timeout");
            throw new TimeoutException("C# MCP version tool response timed out");
        }
        JsonObject? toolResponse = toolResponseTask.Result;
        process.Kill(true);
        if (!process.WaitForExit(5000)) throw new InvalidOperationException("C# MCP smoke owner not released");
        if (response?["result"]?["protocolVersion"]?.GetValue<string>() != "2024-11-05")
            throw new InvalidOperationException("C# MCP initialize response is invalid");
        if ((bool?)toolResponse?["result"]?["isError"] != false) throw new InvalidOperationException("C# MCP cannot call the source-checkout CLI");

        McpNdjsonAndSdkSmoke(root);
        Console.WriteLine("[tooling] C# MCP initialize, NDJSON framing, in-process SDK tools and CLI version smoke passed; owner released");
        return 0;
    }

    private static void McpNdjsonAndSdkSmoke(DirectoryInfo root)
    {
        string mockBridge = Path.Combine(Path.GetTempPath(), "shapez2-mcp-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(mockBridge, "inbox"));
        Directory.CreateDirectory(Path.Combine(mockBridge, "outbox"));
        Directory.CreateDirectory(Path.Combine(mockBridge, "processed"));
        using var bridgeCts = new CancellationTokenSource();
        Task bridgePump = Task.Run(() =>
        {
            while (!bridgeCts.IsCancellationRequested)
            {
                foreach (string cmdPath in Directory.GetFiles(Path.Combine(mockBridge, "inbox"), "*.cmd"))
                {
                    var fields = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (string line in File.ReadAllLines(cmdPath))
                    {
                        int sep = line.IndexOf('=');
                        if (sep > 0) fields[line[..sep]] = line[(sep + 1)..];
                    }
                    string id = fields.GetValueOrDefault("id", Path.GetFileNameWithoutExtension(cmdPath));
                    string op = fields.GetValueOrDefault("op", "");
                    JsonObject data = op switch
                    {
                        "list_islands" => new JsonObject { ["total"] = 1, ["limit"] = 80, ["items"] = new JsonArray(new JsonObject { ["id"] = 42, ["definition"] = "Foundation_1x1", ["x"] = 1, ["y"] = 2, ["z"] = 0, ["rotation"] = 0, ["buildings"] = 0 }) },
                        "doctor" => new JsonObject { ["phase"] = "target-session-ready", ["targetTestSaveLoaded"] = true, ["writeCommandsAllowed"] = true, ["recommendations"] = new JsonArray("ok") },
                        _ => new JsonObject(),
                    };
                    var envelope = new JsonObject
                    {
                        ["protocolVersion"] = 1,
                        ["id"] = id,
                        ["op"] = op,
                        ["ok"] = true,
                        ["errorCode"] = string.Empty,
                        ["message"] = "ok",
                        ["data"] = data,
                    };
                    AtomicFilePublication.WriteTextAtomic(Path.Combine(mockBridge, "outbox", id + ".json"), envelope.ToJsonString());
                    File.Move(cmdPath, Path.Combine(mockBridge, "processed", id + ".cmd"), overwrite: true);
                }
                Thread.Sleep(15);
            }
        });

        ProcessStartInfo startInfo = new("dotnet")
        {
            WorkingDirectory = root.FullName,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("--no-build");
        startInfo.ArgumentList.Add("--project");
        startInfo.ArgumentList.Add(Path.Combine(root.FullName, "tools", "Shapez2AutomationMcp", "Shapez2AutomationMcp.csproj"));
        using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start C# MCP server for NDJSON smoke");
        try
        {
            using Stream input = process.StandardInput.BaseStream;
            using Stream output = process.StandardOutput.BaseStream;
            void SendNdjson(JsonObject msg)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(msg.ToJsonString(new JsonSerializerOptions { WriteIndented = false }) + "\n");
                input.Write(bytes);
                input.Flush();
            }
            JsonObject ReadNdjson(string label)
            {
                Task<JsonObject?> readTask = Task.Run(() =>
                {
                    using var buffer = new MemoryStream();
                    while (true)
                    {
                        int b = output.ReadByte();
                        if (b < 0) break;
                        if (b == '\n')
                        {
                            if (buffer.Length == 0) continue;
                            break;
                        }
                        if (b != '\r') buffer.WriteByte((byte)b);
                    }
                    if (buffer.Length == 0) return null;
                    return JsonNode.Parse(Encoding.UTF8.GetString(buffer.ToArray())) as JsonObject;
                });
                if (!readTask.Wait(TimeSpan.FromSeconds(15)) || readTask.Result == null)
                    throw new InvalidOperationException($"NDJSON MCP {label} timed out or closed unexpectedly");
                return readTask.Result;
            }

            SendNdjson(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "initialize", ["params"] = new JsonObject() });
            JsonObject initResp = ReadNdjson("initialize");
            if (initResp["result"]?["protocolVersion"]?.GetValue<string>() != "2024-11-05")
                throw new InvalidOperationException("NDJSON MCP initialize failed");

            SendNdjson(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 2, ["method"] = "resources/list", ["params"] = new JsonObject() });
            JsonObject resResp = ReadNdjson("resources/list");
            bool hasStateRes = (resResp["result"]?["resources"] as JsonArray)?.OfType<JsonObject>().Any(r => r["uri"]?.GetValue<string>() == "shapez2://automation/state") ?? false;
            if (!hasStateRes)
                throw new InvalidOperationException("MCP resources/list missing shapez2://automation/state");

            SendNdjson(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 3,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "shapez2_automation_list_islands",
                    ["arguments"] = new JsonObject { ["root"] = mockBridge, ["limit"] = 10 },
                },
            });
            JsonObject islandsResp = ReadNdjson("list_islands");
            JsonObject islandsPayload = JsonNode.Parse(islandsResp["result"]!["content"]![0]!["text"]!.GetValue<string>())!.AsObject();
            if ((bool?)islandsResp["result"]?["isError"] != false || (bool?)islandsPayload["ok"] != true || islandsPayload["data"]?["items"]?[0]?["id"]?.GetValue<int>() != 42)
                throw new InvalidOperationException("NDJSON MCP in-process list_islands failed: " + islandsResp.ToJsonString());

            SendNdjson(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 4,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "shapez2_automation_doctor",
                    ["arguments"] = new JsonObject { ["root"] = mockBridge },
                },
            });
            JsonObject doctorResp = ReadNdjson("doctor");
            JsonObject doctorPayload = JsonNode.Parse(doctorResp["result"]!["content"]![0]!["text"]!.GetValue<string>())!.AsObject();
            if ((bool?)doctorResp["result"]?["isError"] != false || (bool?)doctorPayload["ok"] != true || doctorPayload["data"]?["phase"]?.GetValue<string>() != "target-session-ready")
                throw new InvalidOperationException("NDJSON MCP in-process doctor failed: " + doctorResp.ToJsonString());

            input.Close();
            if (!process.WaitForExit(5000))
            {
                process.Kill(true);
                if (!process.WaitForExit(5000)) throw new InvalidOperationException("NDJSON MCP owner not released");
            }
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(true); process.WaitForExit(5000); } catch { }
            }
            bridgeCts.Cancel();
            try { bridgePump.GetAwaiter().GetResult(); } catch (OperationCanceledException) { }
            if (Directory.Exists(mockBridge)) Directory.Delete(mockBridge, true);
        }
    }

    private static JsonObject? ReadMcpResponse(Process process, Stream output, string label)
    {
        Task<JsonObject?> response = Task.Run(() => ReadFrame(output));
        if (response.Wait(TimeSpan.FromSeconds(30))) return response.Result;
        process.Kill(true);
        if (!process.WaitForExit(5000)) throw new InvalidOperationException($"C# MCP owner not released after {label} timeout");
        throw new TimeoutException($"C# MCP {label} response timed out");
    }

    internal static void WriteFrame(Stream output, JsonObject value)
    {
        byte[] body = System.Text.Encoding.UTF8.GetBytes(value.ToJsonString(new JsonSerializerOptions { WriteIndented = false }));
        byte[] header = System.Text.Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
        output.Write(header);
        output.Write(body);
        output.Flush();
    }

    internal static JsonObject? ReadFrame(Stream input)
    {
        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);
        StringBuilder line = new();
        while (true)
        {
            int value = input.ReadByte();
            if (value < 0) return null;
            if (value == '\n')
            {
                string header = line.ToString().TrimEnd('\r');
                line.Clear();
                if (header.Length == 0) break;
                int separator = header.IndexOf(':');
                if (separator > 0) headers[header[..separator].Trim()] = header[(separator + 1)..].Trim();
            }
            else line.Append((char)value);
        }
        if (!headers.TryGetValue("Content-Length", out string? lengthText) || !int.TryParse(lengthText, out int length)) return null;
        byte[] body = new byte[length];
        for (int offset = 0; offset < length;)
        {
            int read = input.Read(body, offset, length - offset);
            if (read <= 0) return null;
            offset += read;
        }
        return JsonNode.Parse(body) as JsonObject;
    }

    private static void Step(DirectoryInfo root, string label, string fileName, params string[] arguments)
    {
        Console.WriteLine($"[tooling] {label}");
        ProcessStartInfo startInfo = new(fileName)
        {
            WorkingDirectory = root.FullName,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments) startInfo.ArgumentList.Add(argument);
        using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException($"Could not start {fileName}");
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException($"{label} failed with exit code {process.ExitCode}");
    }

    private static DirectoryInfo FindRoot()
    {
        DirectoryInfo? current = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (current != null)
        {
            if (File.Exists(Path.Combine(current.FullName, "src", "Shapez2AutomationBridge", "Shapez2AutomationBridge.csproj"))) return current;
            current = current.Parent;
        }
        throw new InvalidOperationException("Could not find the automation bridge repository root");
    }

    private static string? ValueAfter(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static int Help()
    {
        Console.WriteLine("Usage: dotnet run --project tools/Shapez2AutomationTooling -- <start|check|verify|validate|mcp-smoke|pack-nuget|build-release>");
        Console.WriteLine("  install-bridge --candidate ABS_DLL --artifacts ABS_FRESH_DIR --confirm-install");
        Console.WriteLine("  restore-bridge --installation-run ABS_RUN_DIR --confirm-restore");
        Console.WriteLine("  verify-release ABS_ZIP | verify-release-cli ABS_ZIP | verify-skill ABS_SKILL_DIR | backup-skill ABS_SKILL_DIR ABS_FRESH_BACKUP_DIR");
        return 0;
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 2;
    }
}
