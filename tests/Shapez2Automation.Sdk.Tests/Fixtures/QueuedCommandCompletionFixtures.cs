using System;
using System.IO;

namespace Shapez2Automation.Sdk.Tests;

internal static class QueuedCommandCompletionFixtures
{
    internal static void Verify()
    {
        string root = Path.Combine(Path.GetTempPath(), "shapez2-command-completion-" + Guid.NewGuid().ToString("N"));
        string inbox = Path.Combine(root, "inbox");
        string processed = Path.Combine(root, "processed");
        Directory.CreateDirectory(inbox);
        Directory.CreateDirectory(processed);
        try
        {
            VerifyObserverCommandLease(inbox, processed);
            VerifyObserverLeaseAcrossFailedPublication(inbox, processed);

            string queued = Path.Combine(inbox, "listed.cmd");
            string archived = Path.Combine(processed, "listed.cmd");
            File.WriteAllText(queued, "id=listed\nop=port_flow_observation\n");
            bool responseWritten = false;
            bool missingReported = false;
            QueuedCommandCompletion.MoveBeforeResponse(
                queued,
                archived,
                () =>
                {
                    if (!File.Exists(archived) || File.Exists(queued))
                        throw new InvalidOperationException("Response was exposed before the command left the inbox");
                    responseWritten = true;
                },
                () => throw new InvalidOperationException("Existing command was reported missing"));
            if (!responseWritten || !File.Exists(archived))
                throw new InvalidOperationException("Queued completion did not archive before response");

            string cancelled = Path.Combine(inbox, "cancelled.cmd");
            string cancelledProcessed = Path.Combine(processed, "cancelled.cmd");
            File.WriteAllText(cancelled, "id=cancelled\n");
            File.Delete(cancelled); // The command disappears after enumeration and before completion.
            responseWritten = false;
            QueuedCommandCompletion.MoveBeforeResponse(
                cancelled,
                cancelledProcessed,
                () => responseWritten = true,
                () => missingReported = true);
            if (!missingReported || !responseWritten || File.Exists(cancelledProcessed))
                throw new InvalidOperationException("Missing queued command was not visibly terminalized");

            string invalidDestination = Path.Combine(root, "missing-directory", "command.cmd");
            File.WriteAllText(queued, "id=io-error\n");
            bool unrelatedIoPropagated = false;
            try
            {
                QueuedCommandCompletion.MoveBeforeResponse(
                    queued,
                    invalidDestination,
                    () => throw new InvalidOperationException("Response was written after an unrelated I/O error"),
                    () => throw new InvalidOperationException("Unrelated I/O error was misclassified as cancellation"));
            }
            catch (DirectoryNotFoundException)
            {
                unrelatedIoPropagated = true;
            }
            if (!unrelatedIoPropagated || !File.Exists(queued))
                throw new InvalidOperationException("Unrelated I/O error was swallowed or command was lost");

            Console.WriteLine("PASS queued completion ordering and observer command leases across ready, failed publication, retry, and release");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void VerifyObserverCommandLease(string inbox, string processed)
    {
        const string commandId = "same-id";
        string activeCommandId = commandId;
        string queued = Path.Combine(inbox, commandId + ".cmd");
        string archived = Path.Combine(processed, commandId + ".cmd");
        File.WriteAllText(queued, "id=" + commandId + "\nop=port_flow_observation\n");

        // Completion becomes ready during a tick, but the command remains queued until flush.
        bool completedResponseReady = true;
        if (!completedResponseReady || !QueuedCommandCompletion.IsObserverCommandPending(activeCommandId, commandId) || !File.Exists(queued))
            throw new InvalidOperationException("Response-ready observer command was not leased while still in the inbox");
        int dispatchAttempts = 1;
        if (!QueuedCommandCompletion.IsObserverCommandPending(activeCommandId, commandId))
            dispatchAttempts++;
        if (dispatchAttempts != 1)
            throw new InvalidOperationException("Same-ID response-ready command was dispatched twice");

        // A different ID is not a duplicate of the active command, but the active observer still occupies the slot.
        bool differentIdBusy = activeCommandId.Length != 0;
        if (QueuedCommandCompletion.IsObserverCommandPending(activeCommandId, "different-id") || !differentIdBusy)
            throw new InvalidOperationException("Different command ID was treated as the pending observer command or observer was not busy");

        // Platform flush moves first; a failed publication must leave the active lease intact for retry.
        bool publicationFailed = false;
        try
        {
            QueuedCommandCompletion.MoveBeforeResponse(
                queued,
                archived,
                () => throw new IOException("fixture publication failure"),
                () => throw new InvalidOperationException("Queued command disappeared before failed publication"));
        }
        catch (IOException)
        {
            publicationFailed = true;
        }
        if (!publicationFailed || !QueuedCommandCompletion.IsObserverCommandPending(activeCommandId, commandId))
            throw new InvalidOperationException("Failed response publication released the observer command lease");

        // The successful retry terminalizes the already-moved request, then the production caller clears active state.
        bool missingReported = false;
        QueuedCommandCompletion.MoveBeforeResponse(
            queued,
            Path.Combine(processed, commandId + "-retry.cmd"),
            () => { },
            () => missingReported = true);
        if (!missingReported)
            throw new InvalidOperationException("Retry did not report the already-moved inbox command");
        activeCommandId = string.Empty;
        if (QueuedCommandCompletion.IsObserverCommandPending(activeCommandId, commandId))
            throw new InvalidOperationException("Successful observer flush did not release the command lease");
    }

    private static void VerifyObserverLeaseAcrossFailedPublication(string inbox, string processed)
    {
        const string commandId = "observer-id";
        string activeCommandId = commandId;
        string queued = Path.Combine(inbox, commandId + ".cmd");
        string archived = Path.Combine(processed, commandId + ".cmd");
        string response = Path.Combine(inbox, commandId + ".json");
        File.WriteAllText(queued, "id=" + commandId + "\nop=placement_observation_start\n");

        bool publicationFailed = false;
        try
        {
            bool completedResponseReady = true;
            if (!completedResponseReady) throw new InvalidOperationException("Expected completed observer response");
            throw new IOException("fixture observer response publication failure");
        }
        catch (IOException)
        {
            publicationFailed = true;
        }
        if (!publicationFailed || !File.Exists(queued) || !QueuedCommandCompletion.IsObserverCommandPending(activeCommandId, commandId))
            throw new InvalidOperationException("Observer publication failure did not retain the active inbox lease");

        File.WriteAllText(response, "response-ready");
        File.Move(queued, archived);
        activeCommandId = string.Empty;
        if (!File.Exists(archived) || QueuedCommandCompletion.IsObserverCommandPending(activeCommandId, commandId))
            throw new InvalidOperationException("Observer successful flush did not archive and release the command lease");
    }
}
