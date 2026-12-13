using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace Shapez2Automation.Sdk.Tests;

internal static class AtomicFilePublicationFixtures
{
    internal static void Verify(string? artifactRoot = null)
    {
        string staging = Path.Combine(
            artifactRoot ?? Path.GetTempPath(),
            $"atomic-state-publication-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        string manifest = Path.Combine(staging, "manifest.json");
        File.WriteAllText(manifest, JsonSerializer.Serialize(new
        {
            purpose = "atomic state publication fixture",
            staging,
            resources = new[] { "state.json", "held-reader.json", "concurrent.json" },
            windowsRenameEx = new
            {
                informationClass = AtomicFilePublication.RenameInformationClass,
                flags = AtomicFilePublication.RenameFlags,
                rootDirectoryOffset = IntPtr.Size == 8 ? 8 : 4,
                fileNameLengthOffset = (IntPtr.Size == 8 ? 8 : 4) + IntPtr.Size,
                fileNameOffset = AtomicFilePublication.RenameFileNameOffset,
                terminatorBytesIncludedInBuffer = true,
                terminatorBytesIncludedInFileNameLength = false,
            },
        }), new UTF8Encoding(false));

        try
        {
            VerifyPreviousGap(staging);
            VerifyHeldReaderReplacement(staging);
            (int publications, int reads) = VerifyConcurrentPublication(staging);
            if (OperatingSystem.IsWindows())
                VerifyFailurePreservesTarget(staging);
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                ok = true,
                oldDeleteMoveGapObserved = true,
                heldOldReaderPreserved = true,
                replacementVisibleToNewReader = true,
                concurrentPublications = publications,
                concurrentReadsDuringPublication = reads,
                missingOrPartialReads = 0,
                forcedFailurePreservedTarget = OperatingSystem.IsWindows(),
                renameInformationClass = AtomicFilePublication.RenameInformationClass,
                renameFlags = AtomicFilePublication.RenameFlags,
                renameFileNameOffset = AtomicFilePublication.RenameFileNameOffset,
                fileNameLengthExcludesNul = true,
                bufferIncludesNul = true,
                staging,
            }));
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    private static void VerifyPreviousGap(string staging)
    {
        string path = Path.Combine(staging, "state.json");
        string temp = path + ".tmp";
        File.WriteAllText(path, "old-state", Encoding.UTF8);
        File.WriteAllText(temp, "new-state", Encoding.UTF8);
        File.Delete(path);
        if (File.Exists(path))
            throw new InvalidOperationException("The old delete/move gap fixture did not observe the missing destination.");
        File.Move(temp, path);
        if (File.ReadAllText(path, Encoding.UTF8) != "new-state")
            throw new InvalidOperationException("The old delete/move gap fixture failed to complete its publication.");
    }

    private static void VerifyHeldReaderReplacement(string staging)
    {
        string path = Path.Combine(staging, "held-reader.json");
        const string oldPayload = "{\"generation\":1,\"payload\":\"old-complete\"}";
        const string newPayload = "{\"generation\":2,\"payload\":\"new-complete\"}";
        AtomicFilePublication.WriteTextAtomic(path, oldPayload);

        using FileStream oldHandle = AtomicFilePublication.OpenReadShared(path);
        AtomicFilePublication.WriteTextAtomic(path, newPayload);

        using var oldReader = new StreamReader(oldHandle, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        string heldSnapshot = oldReader.ReadToEnd();
        using FileStream newHandle = AtomicFilePublication.OpenReadShared(path);
        using JsonDocument newSnapshot = JsonDocument.Parse(newHandle);
        int currentGeneration = newSnapshot.RootElement.GetProperty("generation").GetInt32();
        string currentPayload = newSnapshot.RootElement.GetProperty("payload").GetString()!;
        if (heldSnapshot != oldPayload || currentGeneration != 2 || currentPayload != "new-complete")
            throw new InvalidOperationException("Atomic replacement did not preserve the held old snapshot and publish the new snapshot.");
    }

    private static void VerifyFailurePreservesTarget(string staging)
    {
        string path = Path.Combine(staging, "held-target.json");
        const string oldPayload = "old-target-remains";
        AtomicFilePublication.WriteTextAtomic(path, oldPayload);
        bool failed = false;
        using (var denyDelete = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            try
            {
                AtomicFilePublication.WriteTextAtomic(path, "replacement-must-fail");
            }
            catch (IOException)
            {
                failed = true;
            }
        }

        if (!failed || File.ReadAllText(path, Encoding.UTF8) != oldPayload)
            throw new InvalidOperationException("A forced rename failure did not preserve the original target.");
    }

    private static (int Publications, int Reads) VerifyConcurrentPublication(string staging)
    {
        string path = Path.Combine(staging, "concurrent.json");
        const int publicationCount = 500;
        const int readerCount = 4;
        string[] payloads = Enumerable.Range(0, publicationCount + 1)
            .Select(generation => MakePayload(generation))
            .ToArray();
        AtomicFilePublication.WriteTextAtomic(path, payloads[0]);

        using var ready = new CountdownEvent(readerCount + 1);
        using var start = new ManualResetEventSlim(false);
        var errors = new ConcurrentQueue<Exception>();
        int writerFinished = 0;
        int publicationCounter = 0;
        int readerCounter = 0;
        int concurrentReadCounter = 0;

        Task[] readers = Enumerable.Range(0, readerCount).Select(_ => Task.Factory.StartNew(() =>
        {
            ready.Signal();
            start.Wait();
            do
            {
                try
                {
                    using FileStream readHandle = AtomicFilePublication.OpenReadShared(path);
                    using JsonDocument document = JsonDocument.Parse(readHandle);
                    int generation = document.RootElement.GetProperty("generation").GetInt32();
                    string padding = document.RootElement.GetProperty("padding").GetString()!;
                    if ((uint)generation >= (uint)payloads.Length || padding != new string((char)('A' + (generation % 26)), 8192))
                        throw new InvalidDataException("Reader observed a partial or unrecognized published payload.");
                    Interlocked.Increment(ref readerCounter);
                    if (Volatile.Read(ref writerFinished) == 0)
                        Interlocked.Increment(ref concurrentReadCounter);
                }
                catch (Exception exception)
                {
                    errors.Enqueue(exception);
                    break;
                }
            } while (Volatile.Read(ref writerFinished) == 0);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();

        Task publisher = Task.Factory.StartNew(() =>
        {
            ready.Signal();
            start.Wait();
            try
            {
                for (int generation = 1; generation < payloads.Length; generation++)
                {
                    AtomicFilePublication.WriteTextAtomic(path, payloads[generation]);
                    Interlocked.Increment(ref publicationCounter);
                }
            }
            catch (Exception exception)
            {
                errors.Enqueue(exception);
            }
            finally
            {
                Volatile.Write(ref writerFinished, 1);
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        if (!ready.Wait(TimeSpan.FromSeconds(10)))
            throw new TimeoutException("Atomic publication fixture workers did not reach the start barrier.");
        start.Set();
        Task.WaitAll(readers.Append(publisher).ToArray());

        if (errors.TryDequeue(out Exception? error))
            throw new InvalidOperationException($"Concurrent atomic publication/read failed: {error}", error);
        if (publicationCounter != publicationCount || readerCounter == 0 || concurrentReadCounter == 0)
            throw new InvalidOperationException("Concurrent publication fixture did not exercise both publisher and readers.");

        return (publicationCounter, concurrentReadCounter);
    }

    private static string MakePayload(int generation)
    {
        string padding = new((char)('A' + (generation % 26)), 8192);
        return JsonSerializer.Serialize(new { generation, padding });
    }
}
