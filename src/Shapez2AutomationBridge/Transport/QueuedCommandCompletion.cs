using System;
using System.IO;

namespace Shapez2AutomationBridge;

internal static class QueuedCommandCompletion
{
    internal static bool IsObserverCommandPending(string activeCommandId, string candidateCommandId)
    {
        return !string.IsNullOrEmpty(activeCommandId) &&
               string.Equals(activeCommandId, candidateCommandId, StringComparison.Ordinal);
    }

    internal static void MoveBeforeResponse(
        string commandPath,
        string processedPath,
        Action writeResponse,
        Action missingCommand)
    {
        try
        {
            File.Move(commandPath, processedPath);
        }
        catch (FileNotFoundException)
        {
            // A waiter can observe the outbox as soon as it appears and clear its
            // transient inbox. Treat only that exact missing command as cancellation.
            missingCommand();
        }

        writeResponse();
    }
}
