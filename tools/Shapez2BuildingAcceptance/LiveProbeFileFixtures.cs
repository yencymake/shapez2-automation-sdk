using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class LiveProbeFileFixtures
{
    internal static int Verify(DirectoryInfo root)
    {
        string run = Path.Combine(root.FullName, "artifacts", "live-probe-file-fixtures", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(run);
        int assertions = 0;
        bool passed = false;
        void Require(bool condition, string message)
        {
            assertions++;
            if (!condition) throw new InvalidOperationException(message);
        }

        try
        {

        string script = Path.Combine(run, "regression-script.json");
        string plannedLog = SuggestionLiveChecks.CliLogPath(run, "regression-matrix", new[] { "session-run", "--run-dir", Path.Combine(run, "regression-session"), "--file", script });
        Require(!string.Equals(Path.GetFullPath(script), plannedLog, StringComparison.OrdinalIgnoreCase), "script input and planned CLI log paths must be distinct");

        bool collisionRejected = false;
        try
        {
            _ = SuggestionLiveChecks.CliLogPath(run, "regression-matrix", new[] { "--file", plannedLog.ToUpperInvariant() });
        }
        catch (InvalidOperationException error) when (error.Message.Contains("collides", StringComparison.OrdinalIgnoreCase))
        {
            collisionRejected = true;
        }
        Require(collisionRejected, "case-insensitive absolute input/log collision must be rejected");

        string session = Path.Combine(run, "regression-session");
        string acceptedLog = SuggestionLiveChecks.CliLogPath(run, "regression-matrix", new[] { "session-run", "--run-dir", session, "--file", script });
        Require(acceptedLog == plannedLog, "ordinary session and script paths should preserve the planned log path");
        SuggestionLiveChecks.Preflight(run);

        var payload = new JObject { ["fixture"] = "bounded-file-transport", ["count"] = 3 };
        byte[] inputBytes = Encoding.UTF8.GetBytes(payload.ToString(Formatting.None));
        File.WriteAllBytes(script, inputBytes);
        string beforeHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(script))).ToLowerInvariant();
        string executable = Assembly.GetEntryAssembly()!.Location;
        int exit = LoggedProcess.Run(root.FullName, plannedLog, 20, "dotnet", new[] { executable, "live-probe-file-child", script });
        Require(exit == 0, "bounded child should read the input and emit JSON through the planned log");

        JObject emitted = JObject.Parse(File.ReadAllText(plannedLog));
        string afterHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(script))).ToLowerInvariant();
        Require((string)emitted["inputSha256"] == beforeHash && beforeHash == afterHash && JToken.DeepEquals(emitted["input"], payload),
            "child JSON should identify unchanged input bytes while remaining independently readable from the stdout log");

        Console.WriteLine($"PASS offline live-probe file boundary: {assertions} assertions; evidence={run}");
        passed = true;
        return 0;
        }
        finally
        {
            if (passed && Directory.Exists(run))
                Directory.Delete(run, recursive: true);
        }
    }

    internal static int ReadInputChild(string[] args)
    {
        if (args.Length != 1 || !Path.IsPathFullyQualified(args[0])) throw new ArgumentException("live-probe-file-child ABSOLUTE_INPUT_JSON");
        byte[] bytes = File.ReadAllBytes(args[0]);
        JObject input = JObject.Parse(Encoding.UTF8.GetString(bytes));
        Console.WriteLine(new JObject
        {
            ["inputSha256"] = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
            ["input"] = input
        }.ToString(Formatting.None));
        return 0;
    }
}
