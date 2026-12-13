using System.Diagnostics;

namespace Shapez2Automation;

internal static class OwnedGameExitWaiter
{
    internal static bool WaitForExit(Process process, TimeSpan remaining)
    {
        ArgumentNullException.ThrowIfNull(process);
        if (remaining <= TimeSpan.Zero) return false;
        using var cancellation = new CancellationTokenSource(remaining);
        try {
            process.WaitForExitAsync(cancellation.Token).GetAwaiter().GetResult();
            return true;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return false; }
    }
}
