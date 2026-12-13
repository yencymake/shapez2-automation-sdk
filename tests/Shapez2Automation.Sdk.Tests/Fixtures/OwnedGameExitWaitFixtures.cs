using System.Diagnostics;

namespace Shapez2Automation.Sdk.Tests;

internal static class OwnedGameExitWaitFixtures
{
    internal static int Verify(string toolingAssembly, string runDirectory)
    {
        Directory.CreateDirectory(runDirectory);
        int assertions = 0;
        void Require(bool value, string reason) { assertions++; if (!value) throw new InvalidOperationException(reason); }
        Process Start(string name, int milliseconds)
        {
            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string arg in new[] { toolingAssembly, "process-child", Path.Combine(runDirectory, name + ".done"), milliseconds.ToString(), "0" }) start.ArgumentList.Add(arg);
            return Process.Start(start) ?? throw new InvalidOperationException("controlled child failed to start");
        }

        using (Process late = Start("late-exit", 6200)) {
            Task<string> stdout = late.StandardOutput.ReadToEndAsync(); Task<string> stderr = late.StandardError.ReadToEndAsync();
            var watch = Stopwatch.StartNew();
            Require(OwnedGameExitWaiter.WaitForExit(late, TimeSpan.FromSeconds(10)), "owned process exit after the legacy five-second boundary was treated as failure");
            Require(watch.Elapsed >= TimeSpan.FromSeconds(5) && late.HasExited, "late-exit regression did not cross the old fixed wait boundary");
            Task.WaitAll(stdout, stderr);
            Require(File.Exists(Path.Combine(runDirectory, "late-exit.done")), "late process completed its controlled exit marker");
        }

        using (Process bounded = Start("deadline", 1700)) {
            _ = bounded.StandardOutput.ReadToEndAsync(); _ = bounded.StandardError.ReadToEndAsync();
            Require(!OwnedGameExitWaiter.WaitForExit(bounded, TimeSpan.FromMilliseconds(250)), "process exceeding remaining close deadline was reported exited");
            Require(!bounded.HasExited, "deadline path killed or otherwise terminated the owned process");
            if (!bounded.WaitForExit(10000)) { bounded.Kill(true); throw new TimeoutException("controlled deadline child did not finish during fixture cleanup"); }
            Require(File.Exists(Path.Combine(runDirectory, "deadline.done")), "deadline child completed normally after the waiter returned without killing it");
        }
        return assertions;
    }
}
