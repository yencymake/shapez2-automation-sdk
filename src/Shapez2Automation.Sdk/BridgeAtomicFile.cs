namespace Shapez2Automation;

/// <summary>
/// Public atomic file publication and shared-delete read helpers backed by the bridge's exact transport implementation.
/// </summary>
public static class BridgeAtomicFile
{
    /// <summary>Open <paramref name="path"/> for reading with <see cref="FileShare.ReadWrite"/> and <see cref="FileShare.Delete"/>.</summary>
    public static FileStream OpenReadShared(string path)
        => AtomicFilePublication.OpenReadShared(path);

    /// <summary>Write <paramref name="content"/> as UTF-8 to <paramref name="path"/> atomically via a temporary file rename.</summary>
    public static void WriteTextAtomic(string path, string content)
        => AtomicFilePublication.WriteTextAtomic(path, content);
}
