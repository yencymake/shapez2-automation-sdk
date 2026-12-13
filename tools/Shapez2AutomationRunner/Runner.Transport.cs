using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;

namespace Shapez2AutomationRunner
{
    partial class Program
    {
        private static DateTime? s_liveDeadlineUtc;
        private const int LiveRunTimeoutMinutes = 5;
        private const int GameProcessStartTimeoutSeconds = 90;

        static void CaptureAutomaticFailureBundle(string bridgeRoot, string label)
        {
            try
            {
                string cliProject = Path.Combine(
                    FindRepositoryRoot(),
                    "src",
                    "Shapez2Automation.Cli",
                    "Shapez2Automation.Cli.csproj");
                var startInfo = new ProcessStartInfo("dotnet")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = FindRepositoryRoot()
                };
                startInfo.ArgumentList.Add("run");
                startInfo.ArgumentList.Add("--project");
                startInfo.ArgumentList.Add(cliProject);
                startInfo.ArgumentList.Add("--");
                startInfo.ArgumentList.Add("--root");
                startInfo.ArgumentList.Add(bridgeRoot);
                startInfo.ArgumentList.Add("--timeout");
                startInfo.ArgumentList.Add("2");
                startInfo.ArgumentList.Add("failure-bundle");
                startInfo.ArgumentList.Add("--label");
                startInfo.ArgumentList.Add($"runner-{label}");
                startInfo.ArgumentList.Add("--limit");
                startInfo.ArgumentList.Add("30");

                using Process? process = Process.Start(startInfo);
                if (process == null || !process.WaitForExit(30000) || process.ExitCode != 0)
                {
                    if (process != null && !process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                    throw new Exception("C# CLI failure-bundle did not complete successfully");
                }
            }
            catch (Exception bundleError)
            {
                Console.WriteLine($"[Diagnostics] Standard failure bundle failed: {bundleError.Message}");
                CaptureScenarioFailureDiagnostics(bridgeRoot, label);
            }
        }

        static void TryCaptureBridgeDiagnostic(
            string bridgeRoot,
            string op,
            Dictionary<string, string> values,
            string outputPath)
        {
            try
            {
                string commandId = WriteCommand(bridgeRoot, op, values);
                using JsonDocument response = WaitResponse(bridgeRoot, commandId, 10.0);
                File.WriteAllText(outputPath, response.RootElement.GetRawText(), Encoding.UTF8);
                Console.WriteLine($"[Scenario] Wrote {op} diagnostic: {outputPath}");
            }
            catch (Exception ex)
            {
                File.WriteAllText(outputPath, $"diagnostic failed: {ex}", Encoding.UTF8);
                Console.WriteLine($"[Scenario] Warning: failed to capture {op}: {ex.Message}");
            }
        }

        static JsonDocument RunBridgeCommand(
            string bridgeRoot,
            string label,
            string op,
            Dictionary<string, string> values,
            double timeoutSeconds)
        {
            Console.WriteLine($"[Alignment] Sending command: {op} ({label})...");
            string cmdId = WriteCommand(bridgeRoot, op, values);
            JsonDocument response = WaitResponse(bridgeRoot, cmdId, timeoutSeconds);
            if (!response.RootElement.GetProperty("ok").GetBoolean())
            {
                string message = response.RootElement.TryGetProperty("message", out JsonElement msg)
                    ? msg.GetString() ?? string.Empty
                    : "unknown";
                throw new Exception($"[Alignment] {label} failed: {message}");
            }

            return response;
        }

        static double ScaleTimeout(double timeoutSeconds)
        {
            return Math.Max(0.1, timeoutSeconds * s_timeoutScale);
        }

        static DateTime CreateDeadline(double timeoutSeconds)
        {
            DateTime localDeadline = DateTime.UtcNow.AddSeconds(ScaleTimeout(timeoutSeconds));
            return s_liveDeadlineUtc.HasValue && s_liveDeadlineUtc.Value < localDeadline
                ? s_liveDeadlineUtc.Value
                : localDeadline;
        }

        static string FindRepositoryRoot()
        {
            string? configured=Environment.GetEnvironmentVariable("SPZ2_AUTOMATION_BRIDGE_ROOT");
            if(!string.IsNullOrWhiteSpace(configured)) {
                if(!Path.IsPathFullyQualified(configured) || !File.Exists(Path.Combine(configured,"tools","Shapez2AutomationRunner","Shapez2AutomationRunner.csproj")))
                    throw new InvalidOperationException("SPZ2_AUTOMATION_BRIDGE_ROOT must identify an existing bridge checkout");
                return Path.GetFullPath(configured);
            }
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir,"tools","Shapez2AutomationRunner","Shapez2AutomationRunner.csproj")))
                {
                    return dir;
                }

                string? parent = Path.GetDirectoryName(dir);
                if (parent == null || parent == dir)
                {
                    break;
                }

                dir = parent;
            }

            return Directory.GetCurrentDirectory();
        }

        static string GetStringOrEmpty(JsonElement element, string propertyName)
        {
            return element.TryGetProperty(propertyName, out JsonElement value) &&
                   value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : string.Empty;
        }

        static bool GetBoolOrFalse(JsonElement element, string propertyName)
        {
            return element.TryGetProperty(propertyName, out JsonElement value) &&
                   (value.ValueKind == JsonValueKind.True ||
                    value.ValueKind == JsonValueKind.False) &&
                   value.GetBoolean();
        }

        static string WriteCommand(string root, string op, Dictionary<string, string> values)
        {
            string commandId = Guid.NewGuid().ToString();
            string inboxDir = Path.Combine(root, "inbox");
            Directory.CreateDirectory(inboxDir);

            var lines = new List<string>
            {
                $"id={commandId}",
                $"op={op}",
                $"issuedUnixMs={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}"
            };
            foreach (var kv in values)
            {
                if (kv.Value != null)
                {
                    lines.Add($"{kv.Key}={kv.Value}");
                }
            }

            string tempPath = Path.Combine(inboxDir, $"{commandId}.cmd.tmp");
            string finalPath = Path.Combine(inboxDir, $"{commandId}.cmd");

            File.WriteAllText(tempPath, string.Join("\n", lines) + "\n", Encoding.UTF8);
            File.Move(tempPath, finalPath, overwrite: true);
            return commandId;
        }

        static JsonDocument WaitResponse(string root, string commandId, double timeoutSeconds)
        {
            string responsePath = Path.Combine(root, "outbox", $"{commandId}.json");
            DateTime deadline = CreateDeadline(timeoutSeconds);
            Exception? lastError = null;

            while (DateTime.UtcNow < deadline)
            {
                if (File.Exists(responsePath))
                {
                    try
                    {
                        string jsonText = File.ReadAllText(responsePath, Encoding.UTF8);
                        return JsonDocument.Parse(jsonText);
                    }
                    catch (Exception ex)
                    {
                        lastError = ex;
                    }
                }
                Thread.Sleep(150);
            }

            if (lastError != null)
            {
                throw new Exception($"Timed out reading response {responsePath}: {lastError.Message}");
            }
            throw new Exception($"Timed out waiting for response {responsePath}");
        }

        static void ScanPlayerLogForErrors(string logPath, ref long lastBytePosition)
        {
            _ = ReadPlayerLogDeltaAndScanFatal(logPath, ref lastBytePosition);
        }

        static string ReadPlayerLogDeltaAndScanFatal(string logPath, ref long lastBytePosition)
        {
            if (!File.Exists(logPath)) return string.Empty;
            try
            {
                var fileInfo = new FileInfo(logPath);
                if (fileInfo.Length < lastBytePosition)
                {
                    lastBytePosition = 0;
                }
                if (fileInfo.Length > lastBytePosition)
                {
                    using (var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        fs.Seek(lastBytePosition, SeekOrigin.Begin);
                        using (var reader = new StreamReader(fs, Encoding.UTF8))
                        {
                            string newContent = reader.ReadToEnd();
                            lastBytePosition = fs.Position;
                            var lines = newContent.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
                            foreach (var line in lines)
                            {
                                if (IsFatalLogLine(line))
                                {
                                    PrintRecentLogs(logPath, 30);
                                    throw new Exception($"Fatal exception/error detected in Player.log during startup: {line}");
                                }
                            }
                            return newContent;
                        }
                    }
                }
            }
            catch (Exception ex) when (!(ex is Exception && ex.Message.StartsWith("Fatal exception/error")))
            {
                // Ignore transient read errors
            }

            return string.Empty;
        }

        static bool IsFatalLogLine(string line)
        {
            if (line.Contains("GameAnalytics", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Could not add error event", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Curl error", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("DOTWEEN", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (line.Contains("Shapez2AutomationBridge", StringComparison.OrdinalIgnoreCase) &&
                (line.Contains("Exception", StringComparison.OrdinalIgnoreCase) ||
                 line.Contains("Error=", StringComparison.OrdinalIgnoreCase) ||
                 line.Contains("failed", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            if (line.Contains("Unhandled Exception", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Fatal exception", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Compilation error", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Failed to load", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Crash", StringComparison.OrdinalIgnoreCase) ||
                (line.Contains("Error", StringComparison.OrdinalIgnoreCase) &&
                 line.Contains("ShapezShifter", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            return false;
        }

        static void PrintRecentLogs(string logPath, int count)
        {
            if (!File.Exists(logPath)) return;
            try
            {
                var lines = File.ReadLines(logPath).TakeLast(count).ToList();
                Console.WriteLine("--- Recent Player.log lines ---");
                foreach (var l in lines)
                {
                    Console.WriteLine(l);
                }
                Console.WriteLine("-------------------------------");
            }
            catch
            {
                // ignore
            }
        }
    }
}
