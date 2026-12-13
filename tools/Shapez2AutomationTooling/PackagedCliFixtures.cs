using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;

internal static class PackagedCliFixtures
{
    internal static int Verify(string root, string archivePath)
    {
        archivePath = Path.GetFullPath(archivePath);
        string staging = Path.Combine(root, "artifacts", "packaged-cli", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        bool passed = false;
        try
        {
        using var input = File.OpenRead(archivePath);
        string sha256 = Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
        string manifest = Path.Combine(staging, "resources.json");
        void Record(string state) => File.WriteAllText(manifest, JsonSerializer.Serialize(new {
            owner_pid = Environment.ProcessId, archive = archivePath, sha256, staging, state,
            disposition = "extracted package and build logs retained as evidence; no game or background service"
        }));
        Record("running");
        using (var archive = ZipFile.OpenRead(archivePath)) {
            string rootPrefix = archive.Entries.First().FullName.Split('/')[0] + "/";
            string sdkPrefix = rootPrefix + "sdk/";
            string sessionPrefix = rootPrefix + "session/";
            string cliPrefix = rootPrefix + "cli/";
            foreach (var entry in archive.Entries.Where(entry =>
                entry.FullName.StartsWith(sdkPrefix, StringComparison.Ordinal) ||
                entry.FullName.StartsWith(sessionPrefix, StringComparison.Ordinal) ||
                entry.FullName.StartsWith(cliPrefix, StringComparison.Ordinal))) {
                string relative = entry.FullName[rootPrefix.Length..];
                if (relative.StartsWith("cli/bin/", StringComparison.Ordinal)) continue;
                string target = Path.Combine(staging, relative.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target);
            }
            foreach (string required in new[] { "sdk/Shapez2Automation.Sdk.csproj", "sdk/AutomationBridgeClient.cs", "sdk/Shapez2AutomationSdk.cs", "sdk/AtomicFilePublication.cs", "session/Shapez2Automation.Session.csproj", "session/AutomationSessionClient.cs", "session/AutomationSessionManager.cs", "cli/Shapez2Automation.Cli.csproj", "cli/Program.cs" })
                if (!File.Exists(Path.Combine(staging, required.Replace('/', Path.DirectorySeparatorChar))))
                    throw new InvalidDataException("missing packaged SDK/Session/CLI entry: " + required);
        }
        if (LoggedProcess.Run(staging, Path.Combine(staging, "build.log"), 90, "dotnet", new[] { "build", Path.Combine("cli", "Shapez2Automation.Cli.csproj"), "-c", "Release", "--nologo" }) != 0)
            throw new InvalidOperationException("packaged CLI failed standalone build: " + staging);
        string cliBin = Path.Combine(staging, "cli", "bin", "Release", "net9.0");
        string dll = Path.Combine(cliBin, "shapez2-automation.dll");
        if (LoggedProcess.Run(staging, Path.Combine(staging, "version.log"), 15, "dotnet", new[] { dll, "version" }) != 0)
            throw new InvalidOperationException("packaged CLI version failed: " + staging);
        WeakReference contextRef = VerifyPackagedSdkApi(cliBin);
        for (int attempt = 0; contextRef.IsAlive && attempt < 10; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Record("passed");
        Console.WriteLine("PASS standalone packaged CLI build/version/public client API");
        passed = true;
        return 0;
        }
        finally
        {
            if (passed && Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference VerifyPackagedSdkApi(string cliBin)
    {
        var context = new AssemblyLoadContext("packaged-sdk-" + Guid.NewGuid().ToString("N"), isCollectible: true);
        try
        {
            Assembly sdkAssembly = context.LoadFromAssemblyPath(Path.Combine(cliBin, "Shapez2Automation.Sdk.dll"));
            Assembly sessionAssembly = context.LoadFromAssemblyPath(Path.Combine(cliBin, "Shapez2Automation.Session.dll"));
            Type client = sdkAssembly.GetType("Shapez2Automation.AutomationBridgeClient", throwOnError: true)!;
            Type sdk = sdkAssembly.GetType("Shapez2Automation.Shapez2AutomationSdk", throwOnError: true)!;
            Type sessionClient = sessionAssembly.GetType("Shapez2Automation.AutomationSessionClient", throwOnError: true)!;
            Type sessionManager = sessionAssembly.GetType("Shapez2Automation.AutomationSessionManager", throwOnError: true)!;
            if (!client.IsPublic || client.GetMethod("SendAsync") == null || client.GetMethod("SendBatchAsync") == null || client.GetMethod("SendAndWaitAsync") == null || !sdk.IsPublic || !sessionClient.IsPublic || !sessionManager.IsPublic)
                throw new InvalidDataException("packaged public SDK/Session API is incomplete");
            return new WeakReference(context, trackResurrection: true);
        }
        finally
        {
            context.Unload();
        }
    }
}
