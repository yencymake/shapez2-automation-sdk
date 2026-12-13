using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Shapez2AutomationRunner
{
    internal sealed class RunnerExecutionStatus
    {
        private const int SchemaVersion = 1;
        private readonly string path;
        private readonly DateTime startedUtc;
        private readonly string plan;
        private readonly string mode;
        private readonly string[] gameArgs;
        private readonly List<(string Code, string Message)> warnings = new();
        private int? gameProcessId;

        private RunnerExecutionStatus(string path, string plan, string mode, IReadOnlyList<string> gameArgs)
        {
            this.path = path;
            this.plan = plan;
            this.mode = mode;
            this.gameArgs = gameArgs.ToArray();
            startedUtc = DateTime.UtcNow;
            Write("startup", "running", null);
        }

        public static RunnerExecutionStatus? Create(string? requestedPath, string plan, string mode, IReadOnlyList<string> gameArgs)
        {
            return string.IsNullOrWhiteSpace(requestedPath)
                ? null
                : new RunnerExecutionStatus(requestedPath, plan, mode, gameArgs);
        }

        public void SetPhase(string phase) => Write(phase, "running", null);

        public void AddWarning(string code, string message) => warnings.Add((code, message));

        public void SetTrackedGameProcess(Process? process)
        {
            if (process != null && !process.HasExited)
            {
                gameProcessId = process.Id;
            }
        }

        public void Succeed(string phase) => Write(phase, "succeeded", null);

        public void Fail(string phase, Exception error) => Write(phase, "failed", error.ToString());

        private void Write(string phase, string terminalState, string? terminalError)
        {
            string? directory = Path.GetDirectoryName(path);
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new InvalidOperationException($"Runner status path has no directory: {path}");
            }

            Directory.CreateDirectory(directory);
            var document = new
            {
                schemaVersion = SchemaVersion,
                runnerPid = Process.GetCurrentProcess().Id,
                startedUtc = startedUtc.ToString("O"),
                updatedUtc = DateTime.UtcNow.ToString("O"),
                plan,
                mode,
                phase,
                terminalState,
                gameProcessId,
                gameArgs,
                terminalError,
                warnings = warnings.Select(warning => new { code = warning.Code, message = warning.Message }).ToArray()
            };
            AtomicFilePublication.WriteTextAtomic(path, JsonSerializer.Serialize(document));
        }
    }
}
